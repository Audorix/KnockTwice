using System.Security.Cryptography;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Contacts;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Attachments;

/// <summary>An attachment as shown with its message.</summary>
/// <param name="Transcript">Phase 92: what is said in a voice note, once somebody has asked for it.</param>
public sealed record AttachmentView(Guid Id, string FileName, string ContentType, FileKind Kind, long Size, string? Transcript = null);

/// <summary>An attachment with its stored content, for download.</summary>
public sealed record AttachmentContent(Attachment Attachment, Stream Content);

/// <summary>
/// Attachment use cases (Phase 7, owner decisions of 2026-11-22): allow-listed types whose content
/// signature must match, 25 MB per file, 10 per message and 1 GB per person by default (all
/// configurable); optional malware scanning (off by default) keeps files quarantined until clean
/// and while the scanner is unavailable; uploads never sent are removed after 24 hours; deleting a
/// message deletes its files; access always follows the conversation (people who leave lose it).
/// <para>
/// Lifecycle (Architecture §17.5): the record is committed as <c>PendingUpload</c> before the bytes
/// go to storage, so a crash in between leaves a record the cleanup job finds; storage and database
/// share no transaction, so removals of content are tracked and retried.
/// </para>
/// </summary>
public sealed class AttachmentService(
    IAttachmentStore attachments,
    IAttachmentStorageProviderRegistry storageProviders,
    IMalwareScanner scanner,
    IConversationStore conversationStore,
    ConversationService conversations,
    IContactStore contacts,
    TimeProvider time,
    IOptionsSnapshot<AttachmentSettings> settings,
    IStorageMigrationGate? migrationGate = null,
    Drives.IFileStoreStore? fileStores = null)
{
    private const string NotFound = "attachment_not_found";

    /// <summary>What a company drive takes in one request (Microsoft's limit for a simple upload).</summary>
    public const long CompanyStorageMaxFileSize = 250L * 1000 * 1000;

    private async Task RequireStorageWritesOpenAsync(CancellationToken cancellationToken)
    {
        if (migrationGate is not null && await migrationGate.IsClosedAsync(cancellationToken).ConfigureAwait(false))
            throw new ConflictException("storage_migration_cutover_in_progress");
    }

    /// <summary>A random key with no relation to the user's file name: <c>yyyy/MM/{32 hex}</c>.</summary>
    public static string NewStorageKey(DateTimeOffset nowUtc) =>
        $"{nowUtc:yyyy}/{nowUtc:MM}/{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";

    /// <summary>
    /// Uploads a file into a conversation the caller takes part in. Returns the attachment, which is
    /// ready unless scanning is enabled and the scanner is unavailable (then it stays quarantined).
    /// </summary>
    public async Task<Attachment> UploadAsync(
        Guid userId, Guid conversationId, string? fileName, string? declaredContentType, long? declaredLength, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var options = settings.Value;
        if (!options.Enabled)
        {
            throw new FeatureDisabledException("attachments_disabled");
        }
        await RequireStorageWritesOpenAsync(cancellationToken).ConfigureAwait(false);

        var (conversation, _) = await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false);
        await RequireNotBlockedAsync(userId, conversation, cancellationToken).ConfigureAwait(false);

        var name = Attachment.NormalizeFileName(fileName);
        var type = FileTypes.RequireAllowed(name, options.EffectiveExtensions);
        FileTypes.RequireDeclaredMatches(type, declaredContentType);
        if (declaredLength > options.MaxFileSize)
        {
            throw new PayloadTooLargeException("attachment_too_large");
        }

        var used = options.UserQuota > 0 ? await attachments.SumStoredSizeAsync(userId, cancellationToken).ConfigureAwait(false) : 0;
        if (options.UserQuota > 0 && used + (declaredLength ?? 0) > options.UserQuota)
        {
            throw new PayloadTooLargeException("attachment_quota_exceeded");
        }

        await using var buffer = await BufferAsync(content, options.MaxFileSize, cancellationToken).ConfigureAwait(false);
        FileTypes.RequireSignature(type, buffer.Stream);
        if (options.UserQuota > 0 && used + buffer.Length > options.UserQuota)
        {
            throw new PayloadTooLargeException("attachment_quota_exceeded");
        }

        // 1. Commit the intent, so a crash after writing the bytes leaves something to clean up.
        await RequireStorageWritesOpenAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var provider = await ChooseStorageAsync(conversationId, type.ContentType, buffer.Length, cancellationToken).ConfigureAwait(false);
        var key = await storageProviders.Resolve(provider).NewKeyAsync(now, cancellationToken).ConfigureAwait(false);
        var attachment = Attachment.Begin(Guid.CreateVersion7(now), conversationId, userId, key, name, now, provider);
        attachments.Add(attachment);
        await attachments.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (migrationGate is not null && await migrationGate.IsClosedAsync(cancellationToken).ConfigureAwait(false))
        {
            attachment.Delete(time.GetUtcNow());
            await attachments.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            throw new ConflictException("storage_migration_cutover_in_progress");
        }

        // 2. Write the bytes under the generated key.
        try
        {
            buffer.Stream.Position = 0;
            await storageProviders.Resolve(provider).PutAsync(attachment.StorageKey, buffer.Stream, buffer.Length, type.ContentType, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            attachment.Delete(time.GetUtcNow());
            await TryRemoveContentAsync(attachment, CancellationToken.None).ConfigureAwait(false);
            await attachments.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            throw ex as StorageUnavailableException ?? new StorageUnavailableException("The attachment could not be stored.", ex);
        }

        attachment.Stored(buffer.Length, type.ContentType, buffer.Sha256);

        // 3. Scan when configured; files stay quarantined until a clean verdict.
        await ScanAsync(attachment, buffer.Stream, cancellationToken).ConfigureAwait(false);
        await attachments.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        if (attachment.Status == AttachmentStatus.Rejected)
        {
            throw new RequestValidationException("file", attachment.RejectionCode ?? "attachment_rejected");
        }

        return attachment;
    }

    /// <summary>Metadata of an attachment the caller may see (their own uploads in any state; others' only when ready and visible).</summary>
    public async Task<Attachment> GetAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var attachment = await attachments.FindAsync(attachmentId, cancellationToken).ConfigureAwait(false);
        if (attachment is null || attachment.Status is AttachmentStatus.Deleted or AttachmentStatus.Retained)
        {
            throw new ResourceNotFoundException(NotFound);
        }

        if (attachment.OwnerUserId == userId && !attachment.IsLinked)
        {
            await RequireConversationAccessAsync(userId, attachment.ConversationId, cancellationToken).ConfigureAwait(false);
            return attachment;
        }

        return await RequireReadableAsync(userId, attachment, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens a ready attachment the caller may read. Authorized on every request through its conversation and message.</summary>
    public Task<AttachmentContent> OpenAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken) =>
        OpenAsync(userId, attachmentId, null, cancellationToken);

    /// <summary>Phase 67: as <see cref="OpenAsync(Guid, Guid, CancellationToken)"/>, only <paramref name="range"/> when given.</summary>
    public async Task<AttachmentContent> OpenAsync(Guid userId, Guid attachmentId, ByteRange? range, CancellationToken cancellationToken)
    {
        var attachment = await attachments.FindAsync(attachmentId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException(NotFound);
        await RequireReadableAsync(userId, attachment, cancellationToken).ConfigureAwait(false);
        var stream = await OpenContentAsync(attachment, range, cancellationToken).ConfigureAwait(false);

        // A missing object must not look like an available file.
        return stream is null ? throw new ResourceNotFoundException(NotFound) : new AttachmentContent(attachment, stream);
    }

    /// <summary>Same checks as <see cref="OpenAsync"/> without reading the content (conditional requests).</summary>
    public async Task<Attachment> AuthorizeReadAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var attachment = await attachments.FindAsync(attachmentId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException(NotFound);
        return await RequireReadableAsync(userId, attachment, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Phase 92: the whole content of a sent file, for a job somebody with access asked for. Null when its message is gone.</summary>
    internal async Task<byte[]?> ReadSentAsync(Guid attachmentId, CancellationToken cancellationToken)
    {
        if (await attachments.FindCurrentAsync(attachmentId, cancellationToken).ConfigureAwait(false) is not { IsReady: true, IsLinked: true } attachment
            || await OpenContentAsync(attachment, null, cancellationToken).ConfigureAwait(false) is not { } stream)
        {
            return null;
        }

        await using (stream.ConfigureAwait(false))
        {
            using var content = new MemoryStream();
            await stream.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
            return content.ToArray();
        }
    }

    /// <summary>The owner removes an upload that was not sent. Sent files go with their message.</summary>
    public async Task DeleteAsync(Guid userId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var attachment = await attachments.FindAsync(attachmentId, cancellationToken).ConfigureAwait(false);
        if (attachment is null || attachment.OwnerUserId != userId || attachment.Status is AttachmentStatus.Deleted or AttachmentStatus.Retained)
        {
            throw new ResourceNotFoundException(NotFound);
        }

        if (attachment.IsLinked)
        {
            throw new ConflictException("attachment_in_use");
        }

        attachment.Delete(time.GetUtcNow());
        await attachments.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await RemoveContentAndSaveAsync([attachment], cancellationToken).ConfigureAwait(false);
    }

    // ---- Used by messaging -------------------------------------------------------------------

    /// <summary>
    /// Checks and links attachments to a new message (saved with it by the caller). Each must be a
    /// ready, unsent upload of the sender in the same conversation.
    /// </summary>
    public async Task LinkAsync(Guid userId, ConversationEvent message, IReadOnlyCollection<Guid> attachmentIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        foreach (var attachment in await RequireLinkableAsync(userId, message.ConversationId, attachmentIds, cancellationToken).ConfigureAwait(false))
        {
            attachment.Link(message.ConversationId, userId, message.Id);
        }
    }

    /// <summary>
    /// Copies the ready files of a message into another conversation as the caller's own unsent
    /// uploads, for forwarding (Phase 18). The copies count towards the caller's quota; the bytes
    /// were already checked (and scanned) as the originals, so the copies are ready at once.
    /// Copies that are never sent are removed by the cleanup job like any unsent upload.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> CopyForForwardAsync(Guid userId, Guid sourceMessageId, Guid targetConversationId, CancellationToken cancellationToken)
    {
        var originals = (await attachments.ListForMessageAsync(sourceMessageId, cancellationToken).ConfigureAwait(false)).Where(a => a.IsReady).ToList();
        if (originals.Count == 0)
        {
            return [];
        }

        var options = settings.Value;
        if (!options.Enabled)
        {
            throw new FeatureDisabledException("attachments_disabled");
        }
        await RequireStorageWritesOpenAsync(cancellationToken).ConfigureAwait(false);

        if (options.UserQuota > 0
            && await attachments.SumStoredSizeAsync(userId, cancellationToken).ConfigureAwait(false) + originals.Sum(a => a.Size) > options.UserQuota)
        {
            throw new PayloadTooLargeException("attachment_quota_exceeded");
        }

        var copies = new List<Guid>();
        foreach (var original in originals.OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id))
        {
            await RequireStorageWritesOpenAsync(cancellationToken).ConfigureAwait(false);
            var now = time.GetUtcNow();
            var provider = await ChooseStorageAsync(targetConversationId, original.ContentType, original.Size, cancellationToken).ConfigureAwait(false);
            var key = await storageProviders.Resolve(provider).NewKeyAsync(now, cancellationToken).ConfigureAwait(false);
            var copy = Attachment.Begin(Guid.CreateVersion7(now), targetConversationId, userId, key, original.FileName, now, provider);
            attachments.Add(copy);
            await attachments.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (migrationGate is not null && await migrationGate.IsClosedAsync(cancellationToken).ConfigureAwait(false))
            {
                copy.Delete(time.GetUtcNow());
                await attachments.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                throw new ConflictException("storage_migration_cutover_in_progress");
            }
            try
            {
                var source = await OpenContentAsync(original, null, cancellationToken).ConfigureAwait(false)
                    ?? throw new ResourceNotFoundException(NotFound);
                await using (source.ConfigureAwait(false))
                {
                    await StorageFor(copy).PutAsync(copy.StorageKey, source, original.Size, original.ContentType, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                copy.Delete(time.GetUtcNow());
                await TryRemoveContentAsync(copy, CancellationToken.None).ConfigureAwait(false);
                await attachments.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                if (ex is ApplicationRuleException or StorageUnavailableException)
                {
                    throw;
                }

                throw new StorageUnavailableException("The attachment could not be copied.", ex);
            }

            copy.Stored(original.Size, original.ContentType, original.Sha256);
            copy.MarkReady(time.GetUtcNow());
            await attachments.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            copies.Add(copy.Id);
        }

        return copies;
    }

    /// <summary>Validates ids for a send without changing anything (count, duplicates, ownership, readiness).</summary>
    public async Task<IReadOnlyList<Attachment>> RequireLinkableAsync(
        Guid userId, Guid conversationId, IReadOnlyCollection<Guid> attachmentIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attachmentIds);
        if (attachmentIds.Count > settings.Value.MaxPerMessage)
        {
            throw new RequestValidationException("attachmentIds", "too_many_attachments");
        }

        if (attachmentIds.Distinct().Count() != attachmentIds.Count)
        {
            throw new RequestValidationException("attachmentIds", "attachment_duplicate");
        }

        var found = await attachments.FindManyAsync(attachmentIds, cancellationToken).ConfigureAwait(false);
        if (found.Count != attachmentIds.Count
            || found.Any(a => a.OwnerUserId != userId || a.ConversationId != conversationId || a.IsLinked || a.Status == AttachmentStatus.Deleted))
        {
            // One code for every reason: other people's uploads are not revealed.
            throw new RequestValidationException("attachmentIds", "attachment_not_available");
        }

        if (found.Any(a => !a.IsReady))
        {
            throw new RequestValidationException("attachmentIds", "attachment_not_ready");
        }

        return found;
    }

    /// <summary>Phase 84: one more file for a sent message.</summary>
    public async Task RequireRoomAsync(Guid messageEntryId, CancellationToken cancellationToken)
    {
        if ((await attachments.ListForMessageAsync(messageEntryId, cancellationToken).ConfigureAwait(false)).Count >= settings.Value.MaxPerMessage)
        {
            throw new RequestValidationException("attachmentIds", "too_many_attachments");
        }
    }

    /// <summary>Marks the attachments of a deleted message as deleted (saved with the message by the caller).</summary>
    public async Task<IReadOnlyList<Attachment>> DeleteForMessageAsync(Guid messageEntryId, CancellationToken cancellationToken)
    {
        var linked = await attachments.ListForMessageAsync(messageEntryId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        foreach (var attachment in linked)
        {
            attachment.Delete(now);
        }

        return linked;
    }

    /// <summary>Phase 78: keeps the files of a deleted message for the restore window (saved with the message by the caller).</summary>
    public async Task RetainForMessageAsync(Guid messageEntryId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        foreach (var attachment in await attachments.ListForMessageAsync(messageEntryId, cancellationToken).ConfigureAwait(false))
        {
            attachment.Retain(now);
        }
    }

    /// <summary>Phase 78: the message is restored with its files (saved by the caller).</summary>
    public async Task RestoreForMessageAsync(Guid messageEntryId, CancellationToken cancellationToken)
    {
        foreach (var attachment in await attachments.ListRetainedForMessagesAsync([messageEntryId], cancellationToken).ConfigureAwait(false))
        {
            attachment.Restore();
        }
    }

    /// <summary>Phase 78: gives up the kept files of deleted messages (saved by the caller, who then removes the content).</summary>
    public async Task<IReadOnlyList<Attachment>> ReleaseRetainedAsync(IReadOnlyCollection<Guid> messageEntryIds, CancellationToken cancellationToken)
    {
        var kept = await attachments.ListRetainedForMessagesAsync(messageEntryIds, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        foreach (var attachment in kept)
        {
            attachment.Delete(now);
        }

        return kept;
    }

    /// <summary>Names of the files kept with deleted messages, for the person who may restore them.</summary>
    public async Task<ILookup<Guid, AttachmentView>> ListRetainedAsync(IReadOnlyCollection<Guid> messageEntryIds, CancellationToken cancellationToken) =>
        (await attachments.ListRetainedForMessagesAsync(messageEntryIds, cancellationToken).ConfigureAwait(false))
            .ToLookup(a => a.MessageEntryId!.Value, ToView);

    /// <summary>Removes stored content after the deletion was committed; failures are retried by the cleanup job.</summary>
    public async Task RemoveContentAndSaveAsync(IReadOnlyCollection<Attachment> deleted, CancellationToken cancellationToken)
    {
        var changed = false;
        foreach (var attachment in deleted.Where(a => !a.ContentRemoved))
        {
            changed |= await TryRemoveContentAsync(attachment, cancellationToken).ConfigureAwait(false);
        }

        if (changed)
        {
            await attachments.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>How an attachment is shown with its message (history and message events).</summary>
    public static AttachmentView ToView(Attachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        return new(attachment.Id, attachment.FileName, attachment.ContentType, FileTypes.KindOf(attachment.ContentType), attachment.Size);
    }

    // ---- Cleanup -----------------------------------------------------------------------------

    public sealed record CleanupResult(int Abandoned, int ContentRemoved, int Rescanned);

    /// <summary>
    /// Idempotent cleanup: deletes abandoned and unfinished uploads, retries content removal and
    /// rescans quarantined files when a scanner is configured.
    /// </summary>
    public async Task<CleanupResult> CleanUpAsync(int limit, CancellationToken cancellationToken)
    {
        var options = settings.Value;
        var now = time.GetUtcNow();
        var abandoned = await attachments.ListAbandonedAsync(now - options.AbandonedAfter, now - options.PendingTimeout, limit, cancellationToken).ConfigureAwait(false);
        foreach (var attachment in abandoned)
        {
            attachment.Delete(now);
        }

        if (abandoned.Count > 0)
        {
            await attachments.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var removed = 0;
        foreach (var attachment in await attachments.ListContentToRemoveAsync(limit, cancellationToken).ConfigureAwait(false))
        {
            if (await TryRemoveContentAsync(attachment, cancellationToken).ConfigureAwait(false))
            {
                removed++;
            }
        }

        var rescanned = 0;
        if (scanner.Enabled)
        {
            foreach (var attachment in await attachments.ListQuarantinedAsync(limit, cancellationToken).ConfigureAwait(false))
            {
                var stream = await TryOpenAsync(attachment, cancellationToken).ConfigureAwait(false);
                if (stream is null)
                {
                    continue;
                }

                await using (stream.ConfigureAwait(false))
                {
                    await ScanAsync(attachment, stream, cancellationToken).ConfigureAwait(false);
                }

                if (attachment.Status != AttachmentStatus.Quarantined)
                {
                    rescanned++;
                }
            }
        }

        await attachments.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CleanupResult(abandoned.Count, removed, rescanned);
    }

    // ---- Helpers -----------------------------------------------------------------------------

    private async Task ScanAsync(Attachment attachment, Stream content, CancellationToken cancellationToken)
    {
        if (!scanner.Enabled)
        {
            attachment.MarkReady(time.GetUtcNow());
            return;
        }

        ScanVerdict verdict;
        try
        {
            content.Position = content.CanSeek ? 0 : content.Position;
            verdict = await scanner.ScanAsync(content, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            verdict = ScanVerdict.Unavailable;
        }

        switch (verdict)
        {
            case ScanVerdict.Clean:
                attachment.MarkReady(time.GetUtcNow());
                break;
            case ScanVerdict.Infected:
                attachment.Reject("attachment_infected", time.GetUtcNow());
                await TryRemoveContentAsync(attachment, CancellationToken.None).ConfigureAwait(false);
                break;
            default:
                break; // Stays quarantined; the cleanup job scans again.
        }
    }

    private async Task<Stream?> TryOpenAsync(Attachment attachment, CancellationToken cancellationToken)
    {
        try
        {
            // Checked against the uploaded file: a swapped one must not earn the original a clean verdict.
            var stream = await OpenContentAsync(attachment, null, cancellationToken).ConfigureAwait(false);
            if (stream is null || stream.CanSeek)
            {
                return stream;
            }

            // The scanner may need to read from the start more than once.
            var copy = new MemoryStream();
            await using (stream.ConfigureAwait(false))
            {
                await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            }

            copy.Position = 0;
            return copy;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Removes the stored bytes; true when they are gone (now or already).</summary>
    private async Task<bool> TryRemoveContentAsync(Attachment attachment, CancellationToken cancellationToken)
    {
        try
        {
            await StorageFor(attachment).DeleteAsync(attachment.StorageKey, cancellationToken).ConfigureAwait(false);
            attachment.ContentWasRemoved();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false; // Retried by the cleanup job.
        }
    }

    /// <summary>Phase 83: documents of an organization with its own storage go there; pictures, audio and video never do.</summary>
    private async Task<string> ChooseStorageAsync(Guid conversationId, string contentType, long size, CancellationToken cancellationToken)
    {
        if (fileStores is null || FileTypes.KindOf(contentType) != FileKind.File
            || await fileStores.FindActiveAsync(conversationId, cancellationToken).ConfigureAwait(false) is not { } provider)
        {
            return storageProviders.DefaultProvider;
        }

        return size <= CompanyStorageMaxFileSize ? provider : throw new PayloadTooLargeException("attachment_too_large_for_company_storage");
    }

    /// <summary>
    /// The stored bytes, or null when they are missing. People with access to a company drive can change
    /// files there, past the type check and the malware scan: such a file is read whole and compared first.
    /// </summary>
    private async Task<Stream?> OpenContentAsync(Attachment attachment, ByteRange? range, CancellationToken cancellationToken)
    {
        if (await OpenStoredAsync(attachment, range, cancellationToken).ConfigureAwait(false) is { } stream)
        {
            return stream;
        }

        // Phase 84: it may have been moved to another storage since the record was read.
        return await attachments.FindCurrentAsync(attachment.Id, cancellationToken).ConfigureAwait(false) is { ContentRemoved: false } current && current.StorageKey != attachment.StorageKey
            ? await OpenStoredAsync(current, range, cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <summary>
    /// Phase 84: copies the content to another storage and reads it back. Both the original and the
    /// copy must be what was uploaded. Storage failures are thrown; the caller removes what was written.
    /// </summary>
    public async Task<ContentCopy> CopyContentAsync(Attachment attachment, string provider, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        var target = storageProviders.Resolve(provider);
        BufferedUpload? content;
        try
        {
            content = await ReadVerifiedAsync(StorageFor(attachment), attachment.StorageKey, attachment, cancellationToken).ConfigureAwait(false);
        }
        catch (ConflictException)
        {
            return ContentCopy.Changed;
        }

        if (content is null)
        {
            return await attachments.FindCurrentAsync(attachment.Id, cancellationToken).ConfigureAwait(false) is { ContentRemoved: false } current && current.StorageKey == attachment.StorageKey
                ? ContentCopy.Missing : ContentCopy.Gone;
        }

        await using (content.ConfigureAwait(false))
        {
            await target.PutAsync(key, content.Stream, content.Length, attachment.ContentType, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var copy = await ReadVerifiedAsync(target, key, attachment, cancellationToken).ConfigureAwait(false) ?? throw new IOException("The copy is missing.");
            await copy.DisposeAsync().ConfigureAwait(false);
        }
        catch (ConflictException ex)
        {
            throw new IOException("The copy differs from the original.", ex);
        }

        return ContentCopy.Copied;
    }

    private async Task<Stream?> OpenStoredAsync(Attachment attachment, ByteRange? range, CancellationToken cancellationToken)
    {
        var storage = StorageFor(attachment);
        if (!Domain.Organizations.OrganizationFileStore.IsCompanyStorage(attachment.StorageProvider))
        {
            return range is { } wanted
                ? await storage.OpenRangeAsync(attachment.StorageKey, wanted.Offset, wanted.Length, cancellationToken).ConfigureAwait(false)
                : await storage.OpenReadAsync(attachment.StorageKey, cancellationToken).ConfigureAwait(false);
        }

        if (await ReadVerifiedAsync(storage, attachment.StorageKey, attachment, cancellationToken).ConfigureAwait(false) is not { } copy)
        {
            return null;
        }

        if (range is not { } part)
        {
            return copy.Stream;
        }

        copy.Stream.Position = part.Offset;
        return new ByteRange.LimitedStream(copy.Stream, part.Length);
    }

    /// <summary>The whole content in a temporary file, or null when it is missing. <c>attachment_changed</c> when it is not what was uploaded.</summary>
    private static async Task<BufferedUpload?> ReadVerifiedAsync(IAttachmentStorage storage, string key, Attachment attachment, CancellationToken cancellationToken)
    {
        var stored = await storage.OpenReadAsync(key, cancellationToken).ConfigureAwait(false);
        if (stored is null)
        {
            return null;
        }

        BufferedUpload copy;
        await using (stored.ConfigureAwait(false))
        {
            try
            {
                copy = await BufferAsync(stored, attachment.Size, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PayloadTooLargeException or RequestValidationException)
            {
                throw new ConflictException("attachment_changed");
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                throw new StorageUnavailableException("The storage stopped answering.", ex)
                {
                    Code = storage.Name == "CompanyDrive" ? "company_storage_unavailable" : "attachment_storage_unavailable",
                };
            }
        }

        if (copy.Sha256 != attachment.Sha256)
        {
            await copy.DisposeAsync().ConfigureAwait(false);
            throw new ConflictException("attachment_changed");
        }

        return copy;
    }

    private IAttachmentStorage StorageFor(Attachment attachment) => storageProviders.Resolve(attachment.StorageProvider);

    /// <summary>
    /// Others' attachments: ready, linked to a message that is not deleted and inside the caller's
    /// visible history. The caller's own unsent upload: ready. Everything else is "not found".
    /// </summary>
    private async Task<Attachment> RequireReadableAsync(Guid userId, Attachment attachment, CancellationToken cancellationToken)
    {
        if (!attachment.IsReady)
        {
            throw new ResourceNotFoundException(NotFound);
        }

        var me = await RequireConversationAccessAsync(userId, attachment.ConversationId, cancellationToken).ConfigureAwait(false);
        if (attachment.MessageEntryId is not { } entryId)
        {
            return attachment.OwnerUserId == userId ? attachment : throw new ResourceNotFoundException(NotFound);
        }

        var entry = await conversationStore.FindEntryAsync(attachment.ConversationId, entryId, cancellationToken).ConfigureAwait(false);
        return entry is { IsMessage: true, IsDeleted: false } && entry.Sequence >= me.VisibleFromSequence
            ? attachment
            : throw new ResourceNotFoundException(NotFound);
    }

    private async Task<ConversationParticipant> RequireConversationAccessAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken)
    {
        try
        {
            return (await conversations.RequireAccessAsync(userId, conversationId, cancellationToken).ConfigureAwait(false)).Me;
        }
        catch (ResourceNotFoundException)
        {
            throw new ResourceNotFoundException(NotFound);
        }
    }

    private async Task RequireNotBlockedAsync(Guid userId, Conversation conversation, CancellationToken cancellationToken)
    {
        if (conversation.Type != ConversationType.Direct)
        {
            return;
        }

        var others = (await conversationStore.ListActiveParticipantsAsync(conversation.Id, cancellationToken).ConfigureAwait(false)).Where(p => p.UserId != userId);
        var blocks = await contacts.ListBlockPartnersAsync(userId, cancellationToken).ConfigureAwait(false);
        if (others.Any(o => blocks.Contains(o.UserId)))
        {
            throw new ForbiddenException("messaging_blocked");
        }
    }

    /// <summary>Copies the upload to a temporary file, enforcing the size limit while reading and hashing the bytes.</summary>
    private static async Task<BufferedUpload> BufferAsync(Stream content, long maxSize, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), "chatx-upload-" + Guid.NewGuid().ToString("N"));
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var chunk = new byte[81920];
            long total = 0;
            int read;
            while ((read = await content.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maxSize)
                {
                    throw new PayloadTooLargeException("attachment_too_large");
                }

                hash.AppendData(chunk, 0, read);
                await file.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            if (total == 0)
            {
                throw new RequestValidationException("file", "attachment_empty");
            }

            await file.FlushAsync(cancellationToken).ConfigureAwait(false);
            file.Position = 0;
            return new BufferedUpload(file, total, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        catch
        {
            await file.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed record BufferedUpload(FileStream Stream, long Length, string Sha256) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Stream.DisposeAsync();
    }
}
