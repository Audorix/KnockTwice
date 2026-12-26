namespace Audorix.KnockTwice.Domain.Tickets;

/// <summary>What may be sent with a ticket besides subject, summary, agent and link (Phase 86). Approved by administrators, off at first.</summary>
[Flags]
public enum TicketFields
{
    None = 0,
    Priority = 1,
    Tags = 2,
    CustomerName = 4,
    CustomerEmail = 8,
}

/// <summary>An organization's connection to its ticketing system (Phase 86, ADR-050): one for all agents.</summary>
public sealed class TicketConnection
{
    public const string Zendesk = "zendesk";
    public const int AccountMaxLength = 63;
    public const int ClientIdMaxLength = 200;
    public const int SecretMaxLength = 1024;

    private TicketConnection(Guid organizationId, string provider)
    {
        OrganizationId = organizationId;
        Provider = provider;
    }

    public Guid OrganizationId { get; private set; }

    public string Provider { get; private set; }

    /// <summary>At Zendesk the subdomain.</summary>
    public string Account { get; private set; } = string.Empty;

    public string ClientId { get; private set; } = string.Empty;

    public string ProtectedSecret { get; private set; } = string.Empty;

    public TicketFields Fields { get; private set; }

    /// <summary>Why statuses could not be read the last time. Changed only in the database by the worker.</summary>
    public string? ErrorCode { get; private set; }

    /// <summary>Statuses are not read before this time.</summary>
    public long NotBeforeTicks { get; private set; }

    public static TicketConnection Create(Guid organizationId, string provider) => new(organizationId, provider);

    public void Set(string account, string clientId, string protectedSecret, TicketFields fields)
    {
        (Account, ClientId, ProtectedSecret, Fields, ErrorCode, NotBeforeTicks) = (account, clientId, protectedSecret, fields, null, 0);
    }
}

public enum ExternalTicketState
{
    /// <summary>Requested, but the ticketing system has not confirmed it (yet).</summary>
    Creating = 1,
    Linked = 2,
}

/// <summary>
/// The ticket of a support case in another system (Phase 86): at most one per case. When a ticket is
/// created, the row is saved first, with a request id and the exact content, so that repeating an
/// unanswered request cannot create a second ticket. After that it changes only in the database.
/// </summary>
public sealed class ExternalTicket
{
    public const int SubjectMaxLength = 150;
    public const int SummaryMaxLength = 10_000;

    /// <summary>The ticket no longer exists there, or cannot be seen any more.</summary>
    public const string Missing = "missing";

    /// <summary>These do not change any more.</summary>
    public const string Closed = "closed";

    private ExternalTicket(Guid conversationId, Guid organizationId, string provider, string account, Guid createdByUserId, long createdAtTicks)
    {
        ConversationId = conversationId;
        OrganizationId = organizationId;
        Provider = provider;
        Account = account;
        CreatedByUserId = createdByUserId;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid ConversationId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Provider { get; private set; }

    /// <summary>As in the connection it was made with: the link stays right when the connection changes.</summary>
    public string Account { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public long CreatedAtTicks { get; private set; }

    /// <summary>The same for every attempt.</summary>
    public Guid RequestId { get; private set; }

    public ExternalTicketState State { get; private set; }

    /// <summary>What is sent. Forgotten once the ticket exists.</summary>
    public string? Payload { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>The next attempt, or the end of a running one.</summary>
    public long NextAttemptTicks { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? TicketId { get; private set; }

    /// <summary>As the ticketing system names it. Knock Twice never changes it.</summary>
    public string? Status { get; private set; }

    public long? CheckedAtTicks { get; private set; }

    public static ExternalTicket Request(
        Guid requestId, Guid conversationId, TicketConnection connection, string payload, Guid userId, DateTimeOffset nowUtc, TimeSpan attempt)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new ExternalTicket(conversationId, connection.OrganizationId, connection.Provider, connection.Account, userId, nowUtc.UtcTicks)
        {
            RequestId = requestId,
            State = ExternalTicketState.Creating,
            Payload = payload,
            Attempts = 1,
            NextAttemptTicks = (nowUtc + attempt).UtcTicks,
        };
    }

    public static ExternalTicket Link(Guid conversationId, TicketConnection connection, string ticketId, string status, Guid userId, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return new ExternalTicket(conversationId, connection.OrganizationId, connection.Provider, connection.Account, userId, nowUtc.UtcTicks)
        {
            RequestId = Guid.CreateVersion7(nowUtc),
            State = ExternalTicketState.Linked,
            TicketId = ticketId,
            Status = status,
            CheckedAtTicks = nowUtc.UtcTicks,
        };
    }
}
