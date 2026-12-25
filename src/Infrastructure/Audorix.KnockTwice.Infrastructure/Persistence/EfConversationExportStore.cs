using Audorix.KnockTwice.Application.Exports;
using Audorix.KnockTwice.Domain.Conversations;
using Microsoft.EntityFrameworkCore;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Exports (Phase 79). Every step of a worker is one conditional update with its lease token, so two instances never finish the same export.</summary>
internal sealed class EfConversationExportStore(ChatXDbContext db) : IConversationExportStore
{
    public void Add(ConversationExport request) => db.ConversationExports.Add(request);

    public Task<ConversationExport?> FindAsync(Guid exportId, CancellationToken cancellationToken) =>
        db.ConversationExports.AsNoTracking().FirstOrDefaultAsync(e => e.Id == exportId, cancellationToken);

    public async Task<IReadOnlyList<ConversationExport>> ListForPersonAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.ConversationExports.AsNoTracking().Where(e => e.UserId == userId).OrderByDescending(e => e.RequestedTicks)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<ConversationExport?> ClaimAsync(string storageProvider, long nowTicks, long leaseUntilTicks, Guid leaseToken, CancellationToken cancellationToken)
    {
        var due = Due(nowTicks);
        var id = await due.OrderBy(e => e.AvailableTicks).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (id is null || await due.Where(e => e.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Status, ConversationExportStatus.Running)
                .SetProperty(e => e.LeaseToken, leaseToken)
                .SetProperty(e => e.AvailableTicks, leaseUntilTicks)
                .SetProperty(e => e.Attempts, e => e.Attempts + 1)
                // A second try stays with the first provider, so nothing is left behind there.
                .SetProperty(e => e.StorageProvider, e => e.StorageProvider ?? storageProvider), cancellationToken).ConfigureAwait(false) == 0)
        {
            return null;
        }

        return await FindAsync(id.Value, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> RenewAsync(Guid exportId, Guid leaseToken, long leaseUntilTicks, CancellationToken cancellationToken) =>
        await Held(exportId, leaseToken).ExecuteUpdateAsync(s => s.SetProperty(e => e.AvailableTicks, leaseUntilTicks), cancellationToken).ConfigureAwait(false) == 1;

    public async Task<bool> CompleteAsync(Guid exportId, Guid leaseToken, ExportResult result, long nowTicks, CancellationToken cancellationToken) =>
        await Held(exportId, leaseToken).Where(e => e.KeptFromTicks > 0).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.Status, ConversationExportStatus.Ready)
            .SetProperty(e => e.LeaseToken, (Guid?)null)
            .SetProperty(e => e.Size, result.Size)
            .SetProperty(e => e.MessageCount, result.Messages)
            .SetProperty(e => e.FileCount, result.Files)
            .SetProperty(e => e.SkippedFileCount, result.SkippedFiles)
            .SetProperty(e => e.KeptFromTicks, nowTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task ReleaseAsync(Guid exportId, Guid leaseToken, long? retryTicks, CancellationToken cancellationToken) =>
        Held(exportId, leaseToken).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.Status, retryTicks == null ? ConversationExportStatus.Failed : ConversationExportStatus.Pending)
            .SetProperty(e => e.LeaseToken, (Guid?)null)
            .SetProperty(e => e.AvailableTicks, retryTicks ?? 0L), cancellationToken);

    public async Task<IReadOnlyList<ConversationExport>> ListExpiredAsync(long untilTicks, int limit, CancellationToken cancellationToken) =>
        await db.ConversationExports.AsNoTracking().Where(e => e.KeptFromTicks <= untilTicks).OrderBy(e => e.KeptFromTicks).Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task RemoveAsync(Guid exportId, CancellationToken cancellationToken) =>
        db.ConversationExports.Where(e => e.Id == exportId).ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlyList<ConversationEvent>> ListEntriesAsync(
        Guid conversationId, long afterSequence, long upToSequence, long? fromTicks, long? toTicks, int limit, CancellationToken cancellationToken)
    {
        var entries = db.ConversationEvents.AsNoTracking()
            .Where(e => e.ConversationId == conversationId && e.Sequence > afterSequence && e.Sequence <= upToSequence);
        if (fromTicks is { } from)
        {
            entries = entries.Where(e => EF.Property<long>(e, ChatXDbContext.CreatedAtTicks) >= from);
        }

        if (toTicks is { } to)
        {
            entries = entries.Where(e => EF.Property<long>(e, ChatXDbContext.CreatedAtTicks) < to);
        }

        return await entries.OrderBy(e => e.Sequence).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private IQueryable<ConversationExport> Due(long nowTicks) => db.ConversationExports.Where(e =>
        (e.Status == ConversationExportStatus.Pending || e.Status == ConversationExportStatus.Running) && e.AvailableTicks <= nowTicks && e.KeptFromTicks > 0);

    private IQueryable<ConversationExport> Held(Guid exportId, Guid leaseToken) =>
        db.ConversationExports.Where(e => e.Id == exportId && e.LeaseToken == leaseToken && e.Status == ConversationExportStatus.Running);
}
