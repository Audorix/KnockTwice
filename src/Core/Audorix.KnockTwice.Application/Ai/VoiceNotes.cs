using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Messaging;
using Audorix.KnockTwice.Application.Translation;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Domain.Attachments;

namespace Audorix.KnockTwice.Application.Ai;

/// <param name="Job">What waits, runs or went wrong; null once there is a text, and when nobody has asked.</param>
/// <param name="Text">What is said; empty when nobody speaks.</param>
/// <param name="CanCancel">The caller asked for it, and it is not finished.</param>
public sealed record TranscriptView(string? Text, AiJob? Job, bool CanCancel);

/// <summary>
/// Voice notes as text (Phase 92, ADR-056): on request, in organizations whose owners allow it. The
/// text belongs to the message, so everybody who can read that sees it, and it is paid for once.
/// </summary>
public sealed class VoiceNoteService(IAiJobStore store, AiService ai, AttachmentService attachments, ConversationService conversations, MessagingService messaging, TimeProvider time)
{
    public const int MaxSeconds = 5 * 60;

    /// <summary>What providers usually take in one request.</summary>
    public const long MaxBytes = 25L * 1024 * 1024;

    /// <summary>A text that nobody was told about is published after this time.</summary>
    private static readonly TimeSpan PublishRetry = TimeSpan.FromSeconds(10);

    /// <summary>Whether the caller can have voice notes of this conversation turned into text, and who receives them.</summary>
    public async Task<AiAvailability> FindAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        var (conversation, me) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        return me.IsVisitor || conversation.OrganizationId is not { } organizationId
            ? new AiAvailability(MessageTranslationService.NotAllowed, null)
            : await ai.FindVoiceNotesAsync(organizationId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TranscriptView> GetAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        await RequireVoiceNoteAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks for the text. When it exists, or somebody has asked already, nothing new is sent.</summary>
    public async Task<TranscriptView> StartAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var file = await RequireVoiceNoteAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        if (await ViewAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false) is { } known && (known.Text is not null || known.Job is { IsUnfinished: true }))
        {
            return known;
        }

        switch ((await FindAsync(userId, file.ConversationId, cancellationToken).ConfigureAwait(false)).Reason)
        {
            case null:
                break;
            case MessageTranslationService.NotAllowed:
                throw new ForbiddenException();
            case var reason:
                throw new ConflictException(reason);
        }

        if (file.Size > MaxBytes)
        {
            throw new RequestValidationException("file", "ai_voice_note_too_long");
        }

        var audio = await attachments.ReadSentAsync(attachmentId, cancellationToken).ConfigureAwait(false) ?? throw new ResourceNotFoundException("attachment_not_found");
        var seconds = AudioLength.SecondsOf(audio, file.ContentType);

        // A few seconds more, because recorders do not stop at once. Without a length in the file, its size decides.
        if ((AudioLength.Measure(audio, file.ContentType) ?? 0) > MaxSeconds + 5)
        {
            throw new RequestValidationException("file", "ai_voice_note_too_long");
        }

        var (conversation, _) = await conversations.RequireAccessAsync(userId, file.ConversationId, cancellationToken).ConfigureAwait(false);
        var job = AiJob.VoiceNote(Guid.CreateVersion7(), conversation.OrganizationId!.Value, userId, attachmentId, file.ContentType, seconds, time.GetUtcNow());
        await store.AddForAttachmentAsync(job, cancellationToken).ConfigureAwait(false); // Somebody else may have been faster: then theirs is shown.
        return await ViewAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Only for whoever asked; others may be waiting for the same text.</summary>
    public async Task<TranscriptView> CancelAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        await RequireVoiceNoteAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        if (await store.FindForAttachmentAsync(attachmentId, cancellationToken).ConfigureAwait(false) is { IsUnfinished: true } job)
        {
            if (job.UserId != userId)
            {
                throw new ForbiddenException();
            }

            await store.CancelAsync(job.Id, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false);
        }

        return await ViewAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
    }

    // ---- For the worker ---

    /// <summary>Null when the message is gone. <c>ai_off</c> when owners no longer allow it.</summary>
    internal async Task<byte[]?> ReadAsync(AiJob job, CancellationToken cancellationToken)
    {
        if (!await ai.AllowsVoiceNotesAsync(job.OrganizationId, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("ai_off");
        }

        try
        {
            return await attachments.ReadSentAsync(job.AttachmentId!.Value, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is StorageUnavailableException or IOException or HttpRequestException)
        {
            throw new DependencyUnavailableException(StorageUnavailable);
        }
    }

    internal const string StorageUnavailable = "attachment_storage_unavailable";

    /// <summary>Saves the text and shows it to everybody in the conversation. False when the job is no longer this worker's, or the message is gone.</summary>
    internal async Task<bool> FinishAsync(AiJob job, Guid leaseToken, string text, CancellationToken cancellationToken)
    {
        if (await store.FinishTranscriptAsync(job, leaseToken, text, time.GetUtcNow(), PublishRetry, cancellationToken).ConfigureAwait(false) is not { } update)
        {
            return false;
        }

        await messaging.DispatchAsync(update, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<Attachment> RequireVoiceNoteAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var file = await attachments.AuthorizeReadAsync(userId, attachmentId, cancellationToken).ConfigureAwait(false);
        if (!file.IsLinked)
        {
            throw new ResourceNotFoundException("attachment_not_found");
        }

        return FileTypes.KindOf(file.ContentType) == FileKind.Audio ? file : throw new RequestValidationException("file", "ai_audio_invalid");
    }

    private async Task<TranscriptView> ViewAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        // The job first: when it finishes in between, the text is there.
        var job = await store.FindForAttachmentAsync(attachmentId, cancellationToken).ConfigureAwait(false);
        return await store.FindTranscriptAsync(attachmentId, cancellationToken).ConfigureAwait(false) is { } text
            ? new TranscriptView(text, null, false)
            : new TranscriptView(null, job, job is { IsUnfinished: true } && job.UserId == userId);
    }
}
