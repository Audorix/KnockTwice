using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Messaging;

/// <summary>A deleted message the caller can still restore.</summary>
public sealed record DeletedMessageView(
    HistoryEntryView Entry, string Body, IReadOnlyList<AttachmentView> Files, DateTimeOffset DeletedAtUtc, DateTimeOffset RestorableUntilUtc,
    IReadOnlyList<LinkedDocument> Documents);

/// <summary>
/// Restoring deleted messages (Phase 78, ADR-042, owner decisions of 2026-12-25): whoever deleted a
/// message can bring it back for <see cref="Administration.RetentionSettings.DeletedMessageDays"/>
/// days; nobody else sees the kept text. Then the text and the files are erased.
/// </summary>
public sealed partial class MessagingService
{
    private const int MaxDeletedListed = 100;

    public int RestoreWindowDays => retention.Value.DeletedMessageDays;

    /// <summary>What the caller deleted in the conversation and can still restore, newest first (at most 100).</summary>
    public async Task<IReadOnlyList<DeletedMessageView>> ListDeletedAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (conversation, me) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var kept = (await store.ListDeletedMessagesAsync(conversationId, userId, RestoreCutoff().UtcTicks, MaxDeletedListed, cancellationToken).ConfigureAwait(false))
            .ToDictionary(d => d.EntryId);
        if (kept.Count == 0)
        {
            return [];
        }

        var entries = (await store.FindEntriesAsync(kept.Keys.ToList(), cancellationToken).ConfigureAwait(false))
            .Where(e => MayRestore(conversation, me, e))
            .OrderByDescending(e => kept[e.Id].DeletedTicks)
            .ToList();
        var files = await attachments.ListRetainedAsync(kept.Keys, cancellationToken).ConfigureAwait(false);
        return (await ViewsAsync(entries, cancellationToken).ConfigureAwait(false))
            .Select(v => new DeletedMessageView(v, kept[v.Entry.Id].Body, files[v.Entry.Id].ToList(), kept[v.Entry.Id].DeletedAtUtc,
                kept[v.Entry.Id].DeletedAtUtc.AddDays(RestoreWindowDays), kept[v.Entry.Id].Documents))
            .ToList();
    }

    /// <summary>
    /// Brings a message back at its old position with its text, files and mentions. Reactions, pins
    /// and bookmarks went with the deletion. Nobody is notified again.
    /// </summary>
    public async Task<HistoryEntryView> RestoreAsync(Guid userId, Guid conversationId, Guid messageId, CancellationToken cancellationToken)
    {
        var (conversation, entry, kept) = await RequireRestorableAsync(userId, conversationId, messageId, cancellationToken).ConfigureAwait(false);
        ConversationService.RequireNotArchived(conversation);
        await RequireNotBlockedAsync(userId, conversation, cancellationToken).ConfigureAwait(false);

        var now = time.GetUtcNow();
        entry.Restore(kept);
        if (entry.ThreadRootId is { } rootId && await store.FindEntryAsync(conversationId, rootId, cancellationToken).ConfigureAwait(false) is { } root)
        {
            root.ThreadReplyRestored();
        }

        // People who left in the meantime are not mentioned again.
        var mentioned = kept.ReadMentions();
        if (mentioned.Count > 0)
        {
            var present = (await store.ListActiveParticipantsAsync(conversationId, cancellationToken).ConfigureAwait(false)).Select(p => p.UserId).ToHashSet();
            foreach (var (mentionedId, kind) in mentioned.Where(m => present.Contains(m.UserId)))
            {
                store.Add(MessageMention.Create(Guid.CreateVersion7(now), entry, mentionedId, kind));
            }
        }

        await attachments.RestoreForMessageAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        store.Remove(kept);
        await SaveWithOutboxAsync(entry, OutboxMessage.MessageUpdated, now, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Erases a deleted message now instead of at the end of the window.</summary>
    public async Task EraseDeletedAsync(Guid userId, Guid conversationId, Guid messageId, CancellationToken cancellationToken)
    {
        var (_, entry, kept) = await RequireRestorableAsync(userId, conversationId, messageId, cancellationToken).ConfigureAwait(false);
        var files = await attachments.ReleaseRetainedAsync([entry.Id], cancellationToken).ConfigureAwait(false);
        store.Remove(kept);
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }

        await attachments.RemoveContentAndSaveAsync(files, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Erases kept messages whose window is over; the attachment cleanup then removes the content.
    /// The window is the current setting, so shortening it (or 0) also erases what is already kept.
    /// </summary>
    public async Task<int> PurgeDeletedAsync(int limit, CancellationToken cancellationToken)
    {
        var expired = await store.ListExpiredDeletedMessagesAsync(RestoreCutoff().UtcTicks, limit, cancellationToken).ConfigureAwait(false);
        if (expired.Count == 0)
        {
            return 0;
        }

        await attachments.ReleaseRetainedAsync(expired.Select(d => d.EntryId).ToList(), cancellationToken).ConfigureAwait(false);
        foreach (var kept in expired)
        {
            store.Remove(kept);
        }

        // Another instance, or a restore at this moment, got there first: the next run continues.
        return await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false) ? expired.Count : 0;
    }

    private DateTimeOffset RestoreCutoff() => time.GetUtcNow().AddDays(-RestoreWindowDays);

    /// <summary>The person's own message, or one they may still remove from others.</summary>
    private static bool MayRestore(Conversation conversation, ConversationParticipant me, ConversationEvent entry) =>
        entry.Sequence >= me.VisibleFromSequence
        && (entry.ActorUserId == me.UserId || (conversation.Type is ConversationType.Group or ConversationType.Channel && me.Can(ConversationPermission.ManageMembers)));

    /// <summary>One answer for every reason (not deleted, by someone else, too late), so nothing is revealed.</summary>
    private async Task<(Conversation Conversation, ConversationEvent Entry, DeletedMessage Kept)> RequireRestorableAsync(
        Guid userId, Guid conversationId, Guid messageId, CancellationToken cancellationToken)
    {
        var (conversation, me) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        var kept = await store.FindDeletedMessageAsync(conversationId, messageId, cancellationToken).ConfigureAwait(false);
        var entry = await store.FindEntryAsync(conversationId, messageId, cancellationToken).ConfigureAwait(false);
        return kept is not null && entry is not null && kept.DeletedByUserId == userId && kept.DeletedTicks > RestoreCutoff().UtcTicks && MayRestore(conversation, me, entry)
            ? (conversation, entry, kept)
            : throw new ResourceNotFoundException("message_not_restorable");
    }
}
