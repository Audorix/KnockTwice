using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>
/// What a website visitor sees of their case (Phase 56): its reference, whether it is waiting for
/// an agent (and how many are ahead), who is answering, and where they asked to be answered by email.
/// </summary>
/// <param name="QueuePosition">1 for the next conversation to be assigned; null unless waiting.</param>
/// <summary>Phase 60: one of a visitor's cases with its first message (the visitor's question).</summary>
public sealed record VisitorCaseSummary(Conversation Conversation, string? FirstMessage);

public sealed record VisitorCaseView(long? CaseNumber, SupportStatus Status, UserSummary? AssignedTo, int? QueuePosition, string? ReplyEmail);

public sealed partial class ConversationService
{
    /// <summary>The visitor's view of their own website conversation.</summary>
    public async Task<VisitorCaseView> GetVisitorCaseAsync(Guid visitorUserId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (conversation, _) = await RequireAccessAsync(visitorUserId, conversationId, cancellationToken).ConfigureAwait(false);
        conversation.RequireWebsite();
        int? position = null;
        if (conversation is { SupportStatus: SupportStatus.Open, AssignedToUserId: null, OrganizationId: { } organizationId })
        {
            var queue = await store.ListQueuedSupportConversationsAsync(organizationId, int.MaxValue, cancellationToken).ConfigureAwait(false);
            var index = queue.ToList().IndexOf(conversation.Id);
            position = index < 0 ? null : index + 1;
        }

        var assignee = conversation.AssignedToUserId is { } id
            ? (await directory.GetSummariesAsync([id], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(id)
            : null;
        return new VisitorCaseView(conversation.CaseNumber, conversation.SupportStatus ?? SupportStatus.Open, assignee, position, conversation.ReplyEmail);
    }

    /// <summary>The visitor leaves (or, with null, removes) an address to be answered at; support staff are told.</summary>
    public async Task<VisitorCaseView> SetVisitorReplyEmailAsync(Guid visitorUserId, Guid conversationId, string? email, CancellationToken cancellationToken)
    {
        Conversation? updated = null;
        var changed = false;
        await MutateAsync(async () =>
        {
            var (conversation, _) = await RequireAccessAsync(visitorUserId, conversationId, cancellationToken).ConfigureAwait(false);
            changed = conversation.SetReplyEmail(email);
            updated = conversation;
        }, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            await NotifyStaffAsync(updated!, cancellationToken).ConfigureAwait(false);
        }

        return await GetVisitorCaseAsync(visitorUserId, conversationId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether inbox search text names this case: <c>1042</c> or <c>#1042</c>.</summary>
    private static bool MatchesCaseNumber(Conversation conversation, string text) =>
        conversation.CaseNumber is { } number
        && long.TryParse(text.TrimStart('#'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var wanted)
        && wanted == number;

    /// <summary>
    /// Phase 60: the visitor's cases, most recent activity first, each with its first message. Only
    /// conversations the visitor takes part in; internal notes are never part of a conversation.
    /// </summary>
    public async Task<IReadOnlyList<VisitorCaseSummary>> ListVisitorCasesAsync(Guid visitorUserId, IReadOnlyList<Guid> conversationIds, CancellationToken cancellationToken)
    {
        var cases = new List<Conversation>();
        foreach (var id in conversationIds)
        {
            var (conversation, _) = await RequireAccessAsync(visitorUserId, id, cancellationToken).ConfigureAwait(false);
            cases.Add(conversation);
        }

        var first = await store.ListEdgeMessagesAsync(conversationIds, newest: false, cancellationToken).ConfigureAwait(false);
        return cases.OrderByDescending(c => c.LastActivityAtUtc).ThenByDescending(c => c.Id)
            .Select(c => new VisitorCaseSummary(c, first.GetValueOrDefault(c.Id)?.Body)).ToList();
    }

    /// <summary>
    /// Phase 61: notes an email from the customer on the case (thread and subject) and keeps their
    /// sender address as the reply address if the case has none.
    /// </summary>
    public async Task RecordInboundEmailAsync(Guid conversationId, string fromAddress, string? subject, string? messageId, bool startsCase, CancellationToken cancellationToken)
    {
        await MutateAsync(async () =>
        {
            var tracked = await store.FindAsync(conversationId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException(NotFound);
            tracked.RecordInboundEmail(subject, messageId, startsCase);
            if (tracked.ReplyEmail is null)
            {
                try
                {
                    tracked.SetReplyEmail(fromAddress);
                }
                catch (Domain.DomainRuleException)
                {
                    // An unusual sender address is kept on the visitor only.
                }
            }
        }, cancellationToken).ConfigureAwait(false);
    }
}
