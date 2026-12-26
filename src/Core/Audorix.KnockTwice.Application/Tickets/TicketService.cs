using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;
using Audorix.KnockTwice.Domain.Tickets;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Tickets;

/// <param name="Available">The organization has a ticketing system, and the person may use it.</param>
/// <param name="Current">False when the ticket belongs to an earlier connection: its status is not read any more.</param>
public sealed record CaseTicketView(bool Available, bool CanManage, string? Provider, ExternalTicket? Ticket, Uri? Address, bool Current);

/// <param name="Fields">What is sent along, by name, besides subject and summary.</param>
public sealed record TicketDraft(string Subject, string Summary, IReadOnlyList<KeyValuePair<string, string>> Fields);

/// <summary>
/// Tickets in the organization's own ticketing system for support cases (Phase 86, ADR-050). Agents
/// see and edit what is sent; private notes and the conversation are never added. The ticketing
/// system owns the ticket's status: it is shown and never written, and does not change the case.
/// </summary>
public sealed class TicketService(
    ITicketStore store,
    IEnumerable<ITicketProvider> providers,
    ITicketSecretProtector secrets,
    ConversationService conversations,
    OrganizationService organizations,
    IUserDirectory directory,
    AuditService audit,
    IOptions<PublicUrlSettings> urls,
    TimeProvider time)
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    /// <summary>Longer than signing in, looking and creating take together.</summary>
    private static readonly TimeSpan AttemptTime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(1);
    private const int DraftLength = 1000;
    private const int RefreshedPerTurn = 1000;

    // ---- Connection (owners and administrators) ---

    public async Task<TicketConnection?> GetConnectionAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await store.FindConnectionAsync(organizationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checked before it is saved. Without a secret the saved one is used, for the same account and client.</summary>
    public async Task<TicketConnection> SetConnectionAsync(
        Guid userId, Guid organizationId, string? account, string? clientId, string? secret, TicketFields fields, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var provider = Provider(TicketConnection.Zendesk);
        var name = provider.ReadAccount(account) ?? throw new RequestValidationException("account", "ticket_account_invalid");
        var client = clientId?.Trim();
        if (client is not { Length: > 0 and <= TicketConnection.ClientIdMaxLength } || client.Any(char.IsControl))
        {
            throw new RequestValidationException("clientId", "ticket_client_invalid");
        }

        var connection = await store.FindConnectionAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var entered = secret?.Trim();
        if (string.IsNullOrEmpty(entered))
        {
            entered = connection is not null && connection.Account == name && connection.ClientId == client ? secrets.Unprotect(connection.ProtectedSecret) : null;
        }

        if (entered is not { Length: > 0 and <= TicketConnection.SecretMaxLength })
        {
            throw new RequestValidationException("clientSecret", "ticket_secret_required");
        }

        try
        {
            await provider.CheckAsync(new TicketAccess(name, client, entered), cancellationToken).ConfigureAwait(false);
        }
        catch (TicketException ex)
        {
            throw Refused(ex);
        }

        if (connection is null)
        {
            connection = TicketConnection.Create(organizationId, provider.Name);
            store.Add(connection);
        }

        connection.Set(name, client, secrets.Protect(entered), fields);
        await SaveAsync("conflict", cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.TicketSystemSet, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["provider"] = provider.Name, ["account"] = name, ["fields"] = fields.ToString() }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return connection;
    }

    /// <summary>Links stay, with the status that was read last.</summary>
    public async Task RemoveConnectionAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        if (await GetConnectionAsync(userId, organizationId, cancellationToken).ConfigureAwait(false) is not { } connection)
        {
            return;
        }

        store.Remove(connection);
        await SaveAsync("conflict", cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.TicketSystemRemoved, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["provider"] = connection.Provider, ["account"] = connection.Account }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // ---- The ticket of a case ---

    public async Task<CaseTicketView> GetAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (supportCase, canManage) = await conversations.RequireCaseAsync(userId, conversationId, requireManage: false, cancellationToken).ConfigureAwait(false);
        var connection = await store.FindConnectionAsync(supportCase.OrganizationId!.Value, cancellationToken).ConfigureAwait(false);
        var ticket = await store.FindTicketAsync(conversationId, cancellationToken).ConfigureAwait(false);
        return new CaseTicketView(connection is not null && canManage, canManage, ticket?.Provider ?? connection?.Provider, ticket,
            ticket?.TicketId is { } id ? Provider(ticket.Provider).UrlOf(ticket.Account, id) : null, ticket is not null && IsFor(connection, ticket));
    }

    /// <summary>What would be sent, for the agent to check and edit.</summary>
    public async Task<TicketDraft> DraftAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (supportCase, connection) = await RequireUsableAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var first = (await conversations.FirstCaseMessageAsync(supportCase, cancellationToken).ConfigureAwait(false))?.Trim() ?? string.Empty;
        var subject = supportCase.Subject ?? first.Split('\n')[0];
        var content = await ContentAsync(userId, supportCase, connection, Guid.Empty, subject, first, cancellationToken).ConfigureAwait(false);
        var fields = new List<KeyValuePair<string, string>> { new("source", Source(supportCase, await NameAsync(userId, cancellationToken).ConfigureAwait(false))) };
        Add("priority", content.Priority);
        Add("tags", content.Tags.Count > 0 ? string.Join(", ", content.Tags) : null);
        Add("customerName", content.CustomerName);
        Add("customerEmail", content.CustomerEmail);
        return new TicketDraft(Cut(subject, ExternalTicket.SubjectMaxLength), Cut(first, DraftLength), fields);

        void Add(string name, string? value)
        {
            if (value is not null)
            {
                fields.Add(new(name, value));
            }
        }
    }

    /// <summary>
    /// Creates the case's ticket. A refusal leaves nothing behind. Without an answer the request is kept
    /// and repeated in the background, and the result says it is still being created.
    /// </summary>
    public async Task<CaseTicketView> CreateAsync(Guid userId, Guid conversationId, string? subject, string? summary, CancellationToken cancellationToken)
    {
        var (supportCase, connection) = await RequireUsableAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var title = string.Join(' ', (subject ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (title.Length is 0 or > ExternalTicket.SubjectMaxLength || title.Any(char.IsControl))
        {
            throw new RequestValidationException("subject", "ticket_subject_invalid");
        }

        var text = (summary ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        if (text.Length is 0 or > ExternalTicket.SummaryMaxLength || text.Any(c => char.IsControl(c) && c is not '\n' and not '\t'))
        {
            throw new RequestValidationException("summary", "ticket_summary_invalid");
        }

        var access = Access(connection) ?? throw new ConflictException(TicketErrors.SignIn);
        var provider = Provider(connection.Provider);
        var now = time.GetUtcNow();
        var requestId = Guid.CreateVersion7(now);
        var payload = provider.Write(await ContentAsync(userId, supportCase, connection, requestId, title, text, cancellationToken).ConfigureAwait(false));
        store.Add(ExternalTicket.Request(requestId, conversationId, connection, payload, userId, now, AttemptTime));
        await SaveAsync("ticket_exists", cancellationToken).ConfigureAwait(false);

        // From here on it does not end with the browser's request: the outcome has to be recorded.
        try
        {
            var state = await provider.CreateAsync(access, requestId, payload, CancellationToken.None).ConfigureAwait(false);
            await ConfirmAsync(userId, supportCase.OrganizationId!.Value, conversationId, requestId, state).ConfigureAwait(false);
        }
        catch (TicketException ex) when (ex.Code != TicketErrors.Unavailable)
        {
            await store.RemoveTicketAsync(conversationId, requestId, CancellationToken.None).ConfigureAwait(false);
            throw Refused(ex);
        }
        catch (TicketException ex)
        {
            await store.FailAsync(conversationId, requestId, ex.Code, (time.GetUtcNow() + RetryDelay(1)).UtcTicks, CancellationToken.None).ConfigureAwait(false);
        }

        await conversations.NotifyCaseChangedAsync(conversationId, CancellationToken.None).ConfigureAwait(false);
        return await GetAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Connects a ticket that exists already, by its number or address.</summary>
    public async Task<CaseTicketView> LinkAsync(Guid userId, Guid conversationId, string? reference, CancellationToken cancellationToken)
    {
        var (supportCase, connection) = await RequireUsableAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var provider = Provider(connection.Provider);
        var ticketId = provider.ReadTicketId(connection.Account, reference) ?? throw new RequestValidationException("reference", "ticket_reference_invalid");
        var access = Access(connection) ?? throw new ConflictException(TicketErrors.SignIn);
        TicketState state;
        try
        {
            state = await provider.GetAsync(access, ticketId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("ticket_not_found");
        }
        catch (TicketException ex)
        {
            throw Refused(ex);
        }

        store.Add(ExternalTicket.Link(conversationId, connection, state.Id, state.Status, userId, time.GetUtcNow()));
        await SaveAsync("ticket_exists", cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.TicketLinked, userId, supportCase.OrganizationId!.Value, conversationId, state.Id, cancellationToken).ConfigureAwait(false);
        await conversations.NotifyCaseChangedAsync(conversationId, cancellationToken).ConfigureAwait(false);
        return await GetAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Forgets the ticket here. In the ticketing system nothing changes.</summary>
    public async Task UnlinkAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (supportCase, _) = await conversations.RequireCaseAsync(userId, conversationId, requireManage: true, cancellationToken).ConfigureAwait(false);
        if (await store.FindTicketAsync(conversationId, cancellationToken).ConfigureAwait(false) is { } ticket
            && await store.RemoveTicketAsync(conversationId, ticket.RequestId, cancellationToken).ConfigureAwait(false))
        {
            await RecordAsync(AuditActions.TicketUnlinked, userId, supportCase.OrganizationId!.Value, conversationId, ticket.TicketId, cancellationToken).ConfigureAwait(false);
            await conversations.NotifyCaseChangedAsync(conversationId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Tries at once to create a ticket whose request got no answer.</summary>
    public async Task<CaseTicketView> RetryAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        await RequireUsableAsync(userId, conversationId, cancellationToken, ticketAllowed: true).ConfigureAwait(false);
        await AttemptAsync(conversationId, byHand: true).ConfigureAwait(false);
        return await GetAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    // ---- Worker ---

    /// <summary>Repeats one unanswered request. False when none is due.</summary>
    public async Task<bool> RetryDueAsync(CancellationToken cancellationToken)
    {
        if (await store.FindDueAsync(time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false) is not { } conversationId)
        {
            return false;
        }

        await AttemptAsync(conversationId, byHand: false).ConfigureAwait(false);
        return true;
    }

    /// <summary>Reads the statuses of one organization's tickets. False when none is due.</summary>
    public async Task<bool> RefreshAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (await store.ClaimConnectionAsync(now.UtcTicks, (now + RefreshInterval).UtcTicks, cancellationToken).ConfigureAwait(false) is not { } connection)
        {
            return false;
        }

        string? error = null;
        try
        {
            var provider = Provider(connection.Provider);
            var access = Access(connection) ?? throw new TicketException(TicketErrors.SignIn);
            for (var done = 0; done < RefreshedPerTurn;)
            {
                var tickets = await store.ListOpenAsync(connection, now.UtcTicks, provider.MaxListed, cancellationToken).ConfigureAwait(false);
                if (tickets.Count == 0)
                {
                    break;
                }

                var states = (await provider.ListAsync(access, tickets.Select(t => t.TicketId!).Distinct().ToList(), cancellationToken).ConfigureAwait(false)).ToDictionary(s => s.Id, s => s.Status);
                foreach (var ticket in tickets)
                {
                    // Not in the list: asked for again by itself before it is called missing.
                    var status = states.GetValueOrDefault(ticket.TicketId!)
                        ?? (await provider.GetAsync(access, ticket.TicketId!, cancellationToken).ConfigureAwait(false))?.Status ?? ExternalTicket.Missing;
                    await store.SetStatusAsync(ticket, status, now.UtcTicks, cancellationToken).ConfigureAwait(false);
                    if (status != ticket.Status)
                    {
                        await conversations.NotifyCaseChangedAsync(ticket.ConversationId, cancellationToken).ConfigureAwait(false);
                    }
                }

                done += tickets.Count;
            }
        }
        catch (TicketException ex)
        {
            error = ex.Code;
        }

        if (error != connection.ErrorCode)
        {
            await store.SetConnectionErrorAsync(connection.OrganizationId, error, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    public static TimeSpan RetryDelay(int attempts) => TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Clamp(attempts, 1, 10) - 1)));

    // ---- Helpers ---

    private async Task AttemptAsync(Guid conversationId, bool byHand)
    {
        var now = time.GetUtcNow();
        if (!await store.ClaimAsync(conversationId, byHand, now.UtcTicks, (now + AttemptTime).UtcTicks, CancellationToken.None).ConfigureAwait(false)
            || await store.FindTicketAsync(conversationId, CancellationToken.None).ConfigureAwait(false) is not { State: ExternalTicketState.Creating } ticket)
        {
            return;
        }

        try
        {
            var connection = await store.FindConnectionAsync(ticket.OrganizationId, CancellationToken.None).ConfigureAwait(false);
            if (!IsFor(connection, ticket))
            {
                throw new TicketException(TicketErrors.Changed);
            }

            var provider = Provider(ticket.Provider);
            var access = Access(connection!) ?? throw new TicketException(TicketErrors.SignIn);
            // The provider remembers request ids for a short time only, so an earlier success is looked for first.
            var state = await provider.FindAsync(access, ticket.RequestId, CancellationToken.None).ConfigureAwait(false)
                ?? await provider.CreateAsync(access, ticket.RequestId, ticket.Payload!, CancellationToken.None).ConfigureAwait(false);
            await ConfirmAsync(ticket.CreatedByUserId, ticket.OrganizationId, conversationId, ticket.RequestId, state).ConfigureAwait(false);
        }
        catch (TicketException ex)
        {
            now = time.GetUtcNow();
            var again = ex.IsTemporary && now.UtcTicks < ticket.CreatedAtTicks + GiveUpAfter.Ticks;
            await store.FailAsync(conversationId, ticket.RequestId, ex.Code, again ? (now + RetryDelay(ticket.Attempts)).UtcTicks : long.MaxValue, CancellationToken.None).ConfigureAwait(false);
        }

        await conversations.NotifyCaseChangedAsync(conversationId, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task ConfirmAsync(Guid userId, Guid organizationId, Guid conversationId, Guid requestId, TicketState state)
    {
        await store.ConfirmAsync(conversationId, requestId, state, time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
        await RecordAsync(AuditActions.TicketCreated, userId, organizationId, conversationId, state.Id, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<(Conversation Case, TicketConnection Connection)> RequireUsableAsync(
        Guid userId, Guid conversationId, CancellationToken cancellationToken, bool ticketAllowed = false)
    {
        var (supportCase, _) = await conversations.RequireCaseAsync(userId, conversationId, requireManage: true, cancellationToken).ConfigureAwait(false);
        var connection = await store.FindConnectionAsync(supportCase.OrganizationId!.Value, cancellationToken).ConfigureAwait(false) ?? throw new ConflictException("ticket_system_missing");
        if (!ticketAllowed && await store.FindTicketAsync(conversationId, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new ConflictException("ticket_exists");
        }

        return (supportCase, connection);
    }

    private async Task<TicketContent> ContentAsync(
        Guid userId, Conversation supportCase, TicketConnection connection, Guid requestId, string subject, string summary, CancellationToken cancellationToken)
    {
        var fields = connection.Fields;
        var customer = fields.HasFlag(TicketFields.CustomerName) ? supportCase.Title : null;
        var email = fields.HasFlag(TicketFields.CustomerEmail) ? supportCase.ReplyEmail : null;
        var text = $"{summary}\n\n{(customer is null ? string.Empty : $"Customer: {customer}\n")}{Source(supportCase, await NameAsync(userId, cancellationToken).ConfigureAwait(false))}";
#pragma warning disable CA1308 // Names in the API are lower case.
        return new TicketContent(requestId, subject, text, fields.HasFlag(TicketFields.Priority) ? supportCase.SupportPriority.ToString().ToLowerInvariant() : null,
            fields.HasFlag(TicketFields.Tags) ? supportCase.Tags : [], customer, email);
#pragma warning restore CA1308
    }

    /// <summary>Who created it, for which case, and the way back.</summary>
    private string Source(Conversation supportCase, string agent) =>
        $"Knock Twice #{supportCase.CaseNumber} · {agent}\n{new Uri(urls.Value.BaseUri, $"support?org={supportCase.OrganizationId}&id={supportCase.Id}")}";

    private async Task<string> NameAsync(Guid userId, CancellationToken cancellationToken) =>
        (await directory.GetSummariesAsync([userId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(userId)?.DisplayName ?? string.Empty;

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..(length - 1)].TrimEnd() + "…";

    private static bool IsFor(TicketConnection? connection, ExternalTicket ticket) => connection is not null && connection.Provider == ticket.Provider && connection.Account == ticket.Account;

    private TicketAccess? Access(TicketConnection connection) =>
        secrets.Unprotect(connection.ProtectedSecret) is { } secret ? new TicketAccess(connection.Account, connection.ClientId, secret) : null;

    private ITicketProvider Provider(string name) => providers.First(p => p.Name == name);

    private static ApplicationRuleException Refused(TicketException ex) =>
        ex.IsTemporary ? new DependencyUnavailableException(ex.Code) : new ConflictException(ex.Code);

    private async Task RequireManagerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveAsync(string conflict, CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException(conflict);
        }
    }

    private Task RecordAsync(string action, Guid userId, Guid organizationId, Guid conversationId, string? ticketId, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, userId, "organization", organizationId.ToString(),
            new Dictionary<string, object?> { ["conversationId"] = conversationId, ["ticket"] = ticketId }, cancellationToken: cancellationToken);
}
