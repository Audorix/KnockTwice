using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Conversations;

public sealed partial class ConversationService
{
    // ---- Exports (Phase 79, ADR-043) --------------------------------------------------------

    /// <summary>
    /// Who may export (owner decision of 2026-12-25): either person in a direct chat, owners and
    /// administrators of a group or channel, and people who take part in a website conversation and
    /// may manage it. Guests and website visitors never.
    /// </summary>
    public async Task<bool> CanExportAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (conversation, me) = await RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        return await CanExportAsync(conversation, me, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the export together with the history entry that tells everyone about it.
    /// <paramref name="request"/> gets the last position the export covers (before that entry).
    /// </summary>
    internal async Task<Conversation> RecordExportAsync(Guid userId, Guid conversationId, Action<long> request, CancellationToken cancellationToken)
    {
        Conversation exported = null!;
        await MutateAsync(async () =>
        {
            var (conversation, me) = await RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
            if (!await CanExportAsync(conversation, me, cancellationToken).ConfigureAwait(false))
            {
                throw new ForbiddenException();
            }

            var now = time.GetUtcNow();
            request(conversation.LastSequence);
            store.Add(ConversationEvent.Record(Guid.CreateVersion7(now), conversation, ConversationEventKind.Exported, userId, null, null, now));
            exported = conversation;
        }, cancellationToken).ConfigureAwait(false);
        await NotifyParticipantsAsync(exported, "updated", [], cancellationToken).ConfigureAwait(false);
        return exported;
    }

    private async Task<bool> CanExportAsync(Conversation conversation, ConversationParticipant me, CancellationToken cancellationToken)
    {
        if (me.IsGuest || me.IsVisitor)
        {
            return false;
        }

        switch (conversation.Type)
        {
            case ConversationType.Direct:
                return true;
            case ConversationType.Website:
                try
                {
                    await RequireSupportConversationAsync(me.UserId, conversation.Id, cancellationToken, requireManage: true).ConfigureAwait(false);
                    return true;
                }
                catch (Exception ex) when (ex is ForbiddenException or ResourceNotFoundException)
                {
                    return false;
                }

            default:
                return me.Can(ConversationPermission.ManageMembers);
        }
    }
}
