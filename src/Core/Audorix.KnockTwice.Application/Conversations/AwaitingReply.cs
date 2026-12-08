using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Conversations;

/// <summary>Why a message waits for the caller's reply.</summary>
public enum AwaitingReplyReason
{
    /// <summary>A direct conversation: every message from the other person.</summary>
    Direct,

    /// <summary>The message mentions the caller by name.</summary>
    Mention,

    /// <summary>The message replies to one of the caller's messages.</summary>
    Reply,
}

/// <summary>A message from someone else, addressed to the person, that they have not answered.</summary>
public sealed record AwaitingReplyRecord(ConversationEvent Entry, bool Direct, bool Mentioned, bool RepliedTo);

/// <summary>One conversation in "Needs my reply": its newest unanswered message and how many there are.</summary>
public sealed record AwaitingReplyItem(Conversation Conversation, HistoryEntryView Entry, AwaitingReplyReason Reason, int Waiting);

/// <summary>
/// Activity, "Needs my reply" (Phase 65): conversations where someone addressed the caller and the
/// caller has not written since. Addressed means every message in a direct conversation, and in
/// groups and channels a mention by name or a reply to one of the caller's messages (not @everyone
/// or @here). Website conversations belong to the support page and are left out. Writing anything
/// in the conversation answers it; "Done" marks it answered without a reply. Only the last
/// <see cref="Window"/> counts.
/// </summary>
public sealed class AwaitingReplyService(IConversationStore store, ConversationService conversations, TimeProvider time)
{
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);
    public const int MaxConversations = 50;
    private const int MaxMessages = 1000;

    public async Task<IReadOnlyList<AwaitingReplyItem>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var records = await store.ListAwaitingReplyAsync(userId, time.GetUtcNow() - Window, MaxMessages, cancellationToken).ConfigureAwait(false);
        var groups = records
            .GroupBy(r => r.Entry.ConversationId)
            .Select(g => (Newest: g.MaxBy(r => r.Entry.Sequence)!, Count: g.Count()))
            .OrderByDescending(g => g.Newest.Entry.CreatedAtUtc)
            .ToList();

        var chosen = new List<(AwaitingReplyRecord Record, int Count, Conversation Conversation)>();
        foreach (var (newest, count) in groups)
        {
            if (chosen.Count == MaxConversations)
            {
                break;
            }

            try
            {
                // Access is checked again per conversation (for example organization membership).
                var (conversation, _) = await conversations.RequireAccessAsync(userId, newest.Entry.ConversationId, cancellationToken).ConfigureAwait(false);
                chosen.Add((newest, count, conversation));
            }
            catch (ResourceNotFoundException)
            {
                // No longer readable: left out.
            }
        }

        var views = await conversations.WithCallerStateAsync(userId,
            await conversations.DescribeAsync(chosen.Select(c => c.Record.Entry).ToList(), cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return chosen.Zip(views, (c, view) => new AwaitingReplyItem(c.Conversation, view, ReasonFor(c.Record), c.Count)).ToList();
    }

    private static AwaitingReplyReason ReasonFor(AwaitingReplyRecord record) =>
        record.Mentioned ? AwaitingReplyReason.Mention : record.RepliedTo ? AwaitingReplyReason.Reply : AwaitingReplyReason.Direct;
}
