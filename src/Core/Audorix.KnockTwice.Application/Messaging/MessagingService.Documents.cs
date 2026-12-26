using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Messaging;

/// <summary>
/// Saving a linked document as a file of the conversation (Phase 84, ADR-048). Only the person who
/// linked it can, with their own access at the provider: from then on everyone in the conversation
/// can open the copy. The original and the link stay, and later changes there do not reach the copy.
/// </summary>
public sealed partial class MessagingService
{
    /// <summary>Repeating it does nothing.</summary>
    public async Task<HistoryEntryView> SaveDocumentCopyAsync(Guid userId, Guid conversationId, Guid messageId, int index, CancellationToken cancellationToken)
    {
        var (conversation, _) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        ConversationService.RequireNotArchived(conversation);
        var entry = await RequireMessageAsync(userId, conversationId, messageId, cancellationToken).ConfigureAwait(false);
        if (entry.ActorUserId != userId)
        {
            throw new ForbiddenException();
        }

        if (index < 0 || index >= entry.Documents.Count || conversation.OrganizationId is not { } organizationId)
        {
            throw new ResourceNotFoundException("document_not_found");
        }

        var document = entry.Documents[index];
        if (document.CopyId is not null)
        {
            return await ViewAsync(entry, cancellationToken).ConfigureAwait(false);
        }

        await attachments.RequireRoomAsync(messageId, cancellationToken).ConfigureAwait(false);
        var (name, content) = await drives.OpenAsync(userId, organizationId, document, cancellationToken).ConfigureAwait(false);
        Domain.Attachments.Attachment file;
        await using (content.ConfigureAwait(false))
        {
            try
            {
                file = await attachments.UploadAsync(userId, conversationId, name, null, null, content, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                throw new DependencyUnavailableException("drive_unavailable"); // It stopped in the middle.
            }
        }

        if (!file.IsReady)
        {
            throw new ConflictException("attachment_not_ready"); // The malware scanner does not answer.
        }

        // When this fails (saved twice at once, message deleted), the unsent upload goes with the clean-up.
        file.Link(conversationId, userId, entry.Id);
        entry.DocumentCopied(index, file.Id);
        await SaveWithOutboxAsync(entry, OutboxMessage.MessageUpdated, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);

        return await ViewAsync(entry, cancellationToken).ConfigureAwait(false);
    }
}
