using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Domain.Attachments;
using Microsoft.EntityFrameworkCore;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

internal sealed class EfAttachmentStore(ChatXDbContext db) : IAttachmentStore
{
    public void Add(Attachment attachment) => db.Attachments.Add(attachment);

    public Task<Attachment?> FindAsync(Guid attachmentId, CancellationToken cancellationToken) =>
        db.Attachments.FirstOrDefaultAsync(a => a.Id == attachmentId, cancellationToken);

    public async Task<IReadOnlyList<Attachment>> FindManyAsync(IReadOnlyCollection<Guid> attachmentIds, CancellationToken cancellationToken) =>
        await db.Attachments.Where(a => attachmentIds.Contains(a.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Attachment>> ListReadyForMessagesAsync(IReadOnlyCollection<Guid> messageEntryIds, CancellationToken cancellationToken) =>
        await db.Attachments.AsNoTracking()
            .Where(a => a.MessageEntryId != null && messageEntryIds.Contains(a.MessageEntryId.Value) && a.Status == AttachmentStatus.Ready)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<Guid, string>> ListTranscriptsAsync(IReadOnlyCollection<Guid> attachmentIds, CancellationToken cancellationToken) =>
        await db.AttachmentTranscripts.AsNoTracking().Where(t => attachmentIds.Contains(t.AttachmentId))
            .ToDictionaryAsync(t => t.AttachmentId, t => t.Text, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Attachment>> ListForMessageAsync(Guid messageEntryId, CancellationToken cancellationToken) =>
        await db.Attachments.Where(a => a.MessageEntryId == messageEntryId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Attachment>> ListRetainedForMessagesAsync(IReadOnlyCollection<Guid> messageEntryIds, CancellationToken cancellationToken) =>
        await db.Attachments
            .Where(a => a.MessageEntryId != null && messageEntryIds.Contains(a.MessageEntryId.Value) && a.Status == AttachmentStatus.Retained)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<long> SumStoredSizeAsync(Guid ownerUserId, CancellationToken cancellationToken) =>
        await db.Attachments
            .Where(a => a.OwnerUserId == ownerUserId && a.Status != AttachmentStatus.Deleted && a.Status != AttachmentStatus.Rejected)
            .SumAsync(a => (long?)a.Size, cancellationToken).ConfigureAwait(false) ?? 0;

    public async Task<IReadOnlyList<Attachment>> ListAbandonedAsync(DateTimeOffset readyBefore, DateTimeOffset pendingBefore, int limit, CancellationToken cancellationToken) =>
        await db.Attachments
            .Where(a => a.MessageEntryId == null
                && ((a.Status == AttachmentStatus.PendingUpload && a.CreatedAtUtc < pendingBefore)
                    || ((a.Status == AttachmentStatus.Ready || a.Status == AttachmentStatus.Quarantined) && a.CreatedAtUtc < readyBefore))
                // Files waiting with a scheduled message (Phase 20) are kept until it is sent or removed.
                && !db.ScheduledMessageFiles.Any(f => f.AttachmentId == a.Id))
            .OrderBy(a => a.CreatedAtUtc)
            .Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Attachment>> ListContentToRemoveAsync(int limit, CancellationToken cancellationToken)
    {
        var waiting = db.Attachments.Where(a => !a.ContentRemoved && (a.Status == AttachmentStatus.Deleted || a.Status == AttachmentStatus.Rejected));
        var found = new List<Attachment>();
        foreach (var provider in await waiting.Select(a => a.StorageProvider).Distinct().ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            found.AddRange(await waiting.Where(a => a.StorageProvider == provider).OrderBy(a => a.CreatedAtUtc).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false));
        }

        return found;
    }

    public async Task<IReadOnlyList<Attachment>> ListQuarantinedAsync(int limit, CancellationToken cancellationToken) =>
        await db.Attachments
            .Where(a => a.Status == AttachmentStatus.Quarantined)
            .OrderBy(a => a.CreatedAtUtc)
            .Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<Attachment>> ListStorageMigrationCandidatesAsync(string sourceProvider, string legacyProvider, int skip, int take, CancellationToken cancellationToken) =>
        await db.Attachments.AsNoTracking()
            .Where(a => !a.ContentRemoved && (a.Status == AttachmentStatus.Ready || a.Status == AttachmentStatus.Quarantined || a.Status == AttachmentStatus.Retained)
                && (a.StorageProvider == sourceProvider || (a.StorageProvider == null && legacyProvider == sourceProvider)))
            .OrderBy(a => a.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<Attachment?> FindCurrentAsync(Guid attachmentId, CancellationToken cancellationToken) =>
        db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attachmentId, cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new Application.Common.ConflictException("conflict"); // Phase 84: moved to another storage at this moment.
        }
    }

    public Task<int> AssignProviderToLegacyAttachmentsAsync(string provider, CancellationToken cancellationToken) =>
        db.Attachments.Where(a => a.StorageProvider == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.StorageProvider, provider), cancellationToken);
}
