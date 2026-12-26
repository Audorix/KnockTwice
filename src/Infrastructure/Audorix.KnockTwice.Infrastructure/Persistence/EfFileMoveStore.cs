using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Moves of documents between storages and leftover files (Phase 84). Nothing here is tracked.</summary>
internal sealed class EfFileMoveStore(ChatXDbContext db) : IFileMoveStore
{
    public Task<OrganizationFileMove?> FindAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.OrganizationFileMoves.AsNoTracking().FirstOrDefaultAsync(m => m.OrganizationId == organizationId, cancellationToken);

    public async Task<FileMovePlan> PlanAsync(Guid organizationId, string? target, CancellationToken cancellationToken)
    {
        var files = Elsewhere(organizationId, target);
        var movable = files.Where(a => a.Size <= AttachmentService.CompanyStorageMaxFileSize || target == null);
        var (count, bytes) = (await movable.LongCountAsync(cancellationToken).ConfigureAwait(false), await movable.SumAsync(a => a.Size, cancellationToken).ConfigureAwait(false));
        return new FileMovePlan(count, bytes, await files.LongCountAsync(cancellationToken).ConfigureAwait(false) - count);
    }

    public async Task<bool> TryStartAsync(OrganizationFileMove move, CancellationToken cancellationToken)
    {
        await db.OrganizationFileMoves.Where(m => m.OrganizationId == move.OrganizationId && m.State != FileMoveState.Running).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        db.OrganizationFileMoves.Add(move);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            return false; // One is running: the organization is the key.
        }
        finally
        {
            db.Entry(move).State = EntityState.Detached;
        }
    }

    public async Task<bool> StopAsync(Guid organizationId, long nowTicks, CancellationToken cancellationToken) =>
        await db.OrganizationFileMoves.Where(m => m.OrganizationId == organizationId && m.State == FileMoveState.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.State, FileMoveState.Stopped).SetProperty(m => m.FinishedAtTicks, nowTicks)
                .SetProperty(m => m.LeaseToken, (Guid?)null).SetProperty(m => m.ErrorCode, (string?)null), cancellationToken).ConfigureAwait(false) == 1;

    public Task RemoveAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.OrganizationFileMoves.Where(m => m.OrganizationId == organizationId).ExecuteDeleteAsync(cancellationToken);

    public async Task<OrganizationFileMove?> ClaimAsync(long nowTicks, long untilTicks, Guid token, CancellationToken cancellationToken)
    {
        var due = await db.OrganizationFileMoves.AsNoTracking().Where(m => m.State == FileMoveState.Running && m.NotBeforeTicks <= nowTicks)
            .OrderBy(m => m.NotBeforeTicks).Select(m => (Guid?)m.OrganizationId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return due is { } organizationId
            && await db.OrganizationFileMoves.Where(m => m.OrganizationId == organizationId && m.State == FileMoveState.Running && m.NotBeforeTicks <= nowTicks)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LeaseToken, token).SetProperty(m => m.NotBeforeTicks, untilTicks), cancellationToken).ConfigureAwait(false) == 1
            ? await Mine(organizationId, token).AsNoTracking().FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            : null;
    }

    public async Task<bool> RenewAsync(Guid organizationId, Guid token, long untilTicks, CancellationToken cancellationToken) =>
        await Mine(organizationId, token).ExecuteUpdateAsync(s => s.SetProperty(m => m.NotBeforeTicks, untilTicks), cancellationToken).ConfigureAwait(false) == 1;

    public Task<Attachment?> NextAsync(Guid organizationId, string? target, int skipped, CancellationToken cancellationToken) =>
        Elsewhere(organizationId, target).Where(a => a.Size <= AttachmentService.CompanyStorageMaxFileSize || target == null)
            .OrderBy(a => a.Id).Skip(skipped).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> SwitchAsync(
        Guid organizationId, Guid token, Attachment file, string provider, string key, StoredFileRemoval copy, StoredFileRemoval original, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var size = file.Size;

            // The move's row first: stopping it, or deleting the organization, excludes a later switch.
            if (await Mine(organizationId, token).ExecuteUpdateAsync(s => s.SetProperty(m => m.MovedFiles, m => m.MovedFiles + 1).SetProperty(m => m.MovedBytes, m => m.MovedBytes + size)
                    .SetProperty(m => m.Failures, 0).SetProperty(m => m.ErrorCode, (string?)null), cancellationToken).ConfigureAwait(false) != 1
                || await db.Attachments.Where(a => a.Id == file.Id && a.StorageKey == file.StorageKey && a.StorageProvider == file.StorageProvider && !a.ContentRemoved
                        && (a.Status == AttachmentStatus.Ready || a.Status == AttachmentStatus.Retained))
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.StorageProvider, provider).SetProperty(a => a.StorageKey, key), cancellationToken).ConfigureAwait(false) != 1
                || await db.StoredFileRemovals.Where(r => r.Id == copy.Id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false; // Rolled back.
            }

            db.StoredFileRemovals.Add(original);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            db.ChangeTracker.Clear();
            return true;
        }).ConfigureAwait(false);
    }

    public Task SkipAsync(Guid organizationId, Guid token, CancellationToken cancellationToken) =>
        Mine(organizationId, token).ExecuteUpdateAsync(s => s.SetProperty(m => m.Skipped, m => m.Skipped + 1), cancellationToken);

    public Task PostponeAsync(Guid organizationId, Guid token, bool skipFile, string errorCode, long notBeforeTicks, CancellationToken cancellationToken)
    {
        var more = skipFile ? 1 : 0;
        return Mine(organizationId, token).ExecuteUpdateAsync(s => s.SetProperty(m => m.Failures, m => m.Failures + 1).SetProperty(m => m.Skipped, m => m.Skipped + more)
            .SetProperty(m => m.ErrorCode, errorCode).SetProperty(m => m.NotBeforeTicks, notBeforeTicks).SetProperty(m => m.LeaseToken, (Guid?)null), cancellationToken);
    }

    public Task ReleaseAsync(Guid organizationId, Guid token, long nowTicks, CancellationToken cancellationToken) =>
        Mine(organizationId, token).ExecuteUpdateAsync(s => s.SetProperty(m => m.NotBeforeTicks, nowTicks).SetProperty(m => m.LeaseToken, (Guid?)null), cancellationToken);

    public async Task<bool> FinishAsync(Guid organizationId, Guid token, FileMoveState state, string? errorCode, long nowTicks, CancellationToken cancellationToken) =>
        await Mine(organizationId, token).ExecuteUpdateAsync(s => s.SetProperty(m => m.State, state).SetProperty(m => m.ErrorCode, errorCode)
            .SetProperty(m => m.FinishedAtTicks, nowTicks).SetProperty(m => m.LeaseToken, (Guid?)null), cancellationToken).ConfigureAwait(false) == 1;

    public async Task PlanRemovalAsync(StoredFileRemoval removal, CancellationToken cancellationToken)
    {
        db.StoredFileRemovals.Add(removal);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.Entry(removal).State = EntityState.Detached;
    }

    public async Task<IReadOnlyList<StoredFileRemoval>> ListRemovalsAsync(long nowTicks, int limit, CancellationToken cancellationToken) =>
        await db.StoredFileRemovals.AsNoTracking().Where(r => r.NotBeforeTicks <= nowTicks).OrderBy(r => r.NotBeforeTicks).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<bool> HasRemovalsAsync(string storageProvider, CancellationToken cancellationToken) =>
        db.StoredFileRemovals.AnyAsync(r => r.StorageProvider == storageProvider, cancellationToken);

    public Task RemovedAsync(Guid removalId, CancellationToken cancellationToken) =>
        db.StoredFileRemovals.Where(r => r.Id == removalId).ExecuteDeleteAsync(cancellationToken);

    public Task RetryRemovalAsync(Guid removalId, long notBeforeTicks, CancellationToken cancellationToken) =>
        db.StoredFileRemovals.Where(r => r.Id == removalId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.NotBeforeTicks, notBeforeTicks).SetProperty(r => r.Attempts, r => r.Attempts + 1), cancellationToken);

    /// <summary>
    /// For bulk deletions of attachments whose content was deleted just before, inside their transaction:
    /// a file a running move put elsewhere in between is cleaned up there.
    /// </summary>
    internal static async Task PlanRemovalsAsync(ChatXDbContext db, IQueryable<Attachment> deleted, CancellationToken cancellationToken)
    {
        var moving = from a in deleted
                     where !a.ContentRemoved && db.Conversations.Any(c => c.Id == a.ConversationId
                         && db.OrganizationFileMoves.Any(m => m.OrganizationId == c.OrganizationId && m.State == FileMoveState.Running))
                     select a;

        // Holds the rows, so that no switch happens between reading and deleting them.
        if (await moving.ExecuteUpdateAsync(s => s.SetProperty(a => a.ContentRemoved, a => a.ContentRemoved), cancellationToken).ConfigureAwait(false) == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var file in await moving.Select(a => new { a.StorageProvider, a.StorageKey }).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            db.StoredFileRemovals.Add(StoredFileRemoval.Plan(Guid.CreateVersion7(now), file.StorageProvider, file.StorageKey, now));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private IQueryable<OrganizationFileMove> Mine(Guid organizationId, Guid token) =>
        db.OrganizationFileMoves.Where(m => m.OrganizationId == organizationId && m.State == FileMoveState.Running && m.LeaseToken == token);

    /// <summary>Sent, unsent and restorable documents that are not at the target. Without one: everything on company drives.</summary>
    private IQueryable<Attachment> Elsewhere(Guid organizationId, string? target)
    {
        var files = db.Attachments.AsNoTracking().Where(a => !a.ContentRemoved && (a.Status == AttachmentStatus.Ready || a.Status == AttachmentStatus.Retained)
            && db.Conversations.Any(c => c.Id == a.ConversationId && c.OrganizationId == organizationId));
        var media = FileTypes.MediaContentTypes;
        return target is null
            ? files.Where(a => a.StorageProvider != null && a.StorageProvider.StartsWith(OrganizationFileStore.StoragePrefix))
            : files.Where(a => (a.StorageProvider == null || a.StorageProvider != target) && !media.Contains(a.ContentType));
    }
}

internal sealed class OrganizationFileMoveConfiguration : IEntityTypeConfiguration<OrganizationFileMove>
{
    public void Configure(EntityTypeBuilder<OrganizationFileMove> builder)
    {
        builder.ToTable("organization_file_moves");
        builder.HasKey(m => m.OrganizationId);
        builder.Property(m => m.OrganizationId).ValueGeneratedNever();
        builder.Property(m => m.Target).HasMaxLength(32);
        builder.Property(m => m.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(m => m.ErrorCode).HasMaxLength(OrganizationFileMove.ErrorCodeMaxLength);
        builder.HasOne<Organization>().WithMany().HasForeignKey(m => m.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StoredFileRemovalConfiguration : IEntityTypeConfiguration<StoredFileRemoval>
{
    public void Configure(EntityTypeBuilder<StoredFileRemoval> builder)
    {
        // No reference to the organization: leftovers of a deleted one still have to go.
        builder.ToTable("stored_file_removals");
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.StorageProvider).HasMaxLength(32);
        builder.Property(r => r.StorageKey).HasMaxLength(Attachment.StorageKeyMaxLength);
        builder.HasIndex(r => r.NotBeforeTicks);
    }
}
