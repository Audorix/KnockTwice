using System.Security.Cryptography;
using Audorix.KnockTwice.Api.Hosting;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Audorix.KnockTwice.Api.SupportQueue;

internal sealed class AttachmentStorageMigrationWorker(IServiceScopeFactory scopes, TimeProvider time,
    ILogger<AttachmentStorageMigrationWorker> logger) : QuietBackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    // Short leases, renewed while a file is worked on: after a process exit another worker (or the
    // restarted one) takes the job over within LeaseDuration.
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LeaseRenewal = TimeSpan.FromSeconds(30);
    private const int MaxAttempts = 5;

    /// <summary>When this process started: only a switch begun before it can have been interrupted by an exit.</summary>
    private DateTimeOffset _startedAtUtc;

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        _startedAtUtc = time.GetUtcNow();
        using var timer = new PeriodicTimer(PollInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try { await ProcessOneAsync(stoppingToken).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { logger.LogWarning(ex, "Attachment storage migration worker iteration failed ({ExceptionType}).", ex.GetType().Name); }
        }
    }

    private async Task ProcessOneAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
        var activeProvider = scope.ServiceProvider.GetRequiredService<IAttachmentStorageProviderRegistry>().DefaultProvider;
        var now = time.GetUtcNow();
        await RecoverInterruptedSwitchesAsync(db, activeProvider, _startedAtUtc, now, ct).ConfigureAwait(false);
        await db.AttachmentStorageMigrationJobs
            .Where(x => x.State == "AwaitingRestart" && x.DestinationProvider == activeProvider)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "CutoverComplete").SetProperty(x => x.UpdatedAtUtc, now), ct)
            .ConfigureAwait(false);
        await db.AttachmentStorageMigrationJobs
            .Where(x => x.State == "RollbackAwaitingRestart" && x.SourceProvider == activeProvider)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "RolledBack").SetProperty(x => x.UpdatedAtUtc, now), ct)
            .ConfigureAwait(false);
        var candidate = await db.AttachmentStorageMigrationJobs.AsNoTracking()
            .Where(x => x.State == "Queued" || (x.State == "Running" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= now.UtcTicks)))
            .OrderBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (candidate is null)
        {
            await CleanUpSourceAsync(scope.ServiceProvider, db, ct).ConfigureAwait(false);
            return;
        }
        var token = Guid.NewGuid();
        var updated = await db.AttachmentStorageMigrationJobs.Where(x => x.Id == candidate &&
                (x.State == "Queued" || (x.State == "Running" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= now.UtcTicks))))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "Running")
                .SetProperty(x => x.UpdatedAtUtc, now)
                .SetProperty(x => x.LeaseToken, (Guid?)token)
                .SetProperty(x => x.LeaseExpiresAtTicks, (long?)(now + LeaseDuration).UtcTicks), ct).ConfigureAwait(false);
        if (updated != 1) return;

        while (!ct.IsCancellationRequested)
        {
            var job = await db.AttachmentStorageMigrationJobs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == candidate && x.LeaseToken == token, ct).ConfigureAwait(false);
            if (job is null || job.State != "Running") return;
            var ticks = time.GetUtcNow().UtcTicks;
            // A file another worker is still copying (its lease is live) is left to it.
            var fileId = await db.AttachmentStorageMigrationFiles.AsNoTracking()
                .Where(x => x.JobId == candidate && x.AvailableAtTicks <= ticks
                    && (x.State == "Pending" || (x.State == "Copying" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= ticks))))
                .OrderBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (fileId is null) { await CompleteIfFinishedAsync(db, candidate.Value, token, ct).ConfigureAwait(false); return; }
            var itemToken = Guid.NewGuid();
            var claimed = await db.AttachmentStorageMigrationFiles.Where(x => x.Id == fileId && x.JobId == candidate && x.AvailableAtTicks <= ticks
                    && (x.State == "Pending" || (x.State == "Copying" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= ticks))))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "Copying")
                    .SetProperty(x => x.Attempts, x => x.Attempts + 1)
                    .SetProperty(x => x.LeaseToken, (Guid?)itemToken)
                    .SetProperty(x => x.LeaseExpiresAtTicks, (long?)(time.GetUtcNow() + LeaseDuration).UtcTicks), ct).ConfigureAwait(false);
            if (claimed != 1) continue;
            var item = await db.AttachmentStorageMigrationFiles.AsNoTracking().SingleAsync(x => x.Id == fileId && x.LeaseToken == itemToken, ct).ConfigureAwait(false);
            using var renewal = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var renewing = RenewLeasesAsync(candidate.Value, token, item.Id, itemToken, renewal.Token);
            try
            {
                var attachment = await db.Attachments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.AttachmentId, ct).ConfigureAwait(false);
                if (attachment is null || attachment.ContentRemoved || attachment.Size != item.Size || attachment.Sha256 != item.Sha256
                    || attachment.StorageKey != item.StorageKey || (attachment.StorageProvider is not null && attachment.StorageProvider != job.SourceProvider))
                {
                    await SetFileStateAsync(db, item.Id, itemToken, "Skipped", null, null, ct).ConfigureAwait(false);
                    continue;
                }
                var registry = scope.ServiceProvider.GetRequiredService<IAttachmentStorageProviderRegistry>();
                var source = registry.Resolve(job.SourceProvider);
                var destination = registry.Resolve(job.DestinationProvider);
                await using var input = await source.OpenReadAsync(item.StorageKey, ct).ConfigureAwait(false) ?? throw new IOException("source_file_missing");
                // The hash lives outside the stream: a destination may dispose the stream it uploads (S3 sends it as HTTP content).
                using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var hashing = new HashingReadStream(input, sha256);
                await destination.PutAsync(item.StorageKey, hashing, item.Size, item.ContentType, ct).ConfigureAwait(false);
                if (hashing.BytesRead != item.Size || !string.Equals(Convert.ToHexStringLower(sha256.GetHashAndReset()), item.Sha256, StringComparison.Ordinal))
                    throw new IOException("source_content_mismatch");
                await using var copied = await destination.OpenReadAsync(item.StorageKey, ct).ConfigureAwait(false) ?? throw new IOException("destination_file_missing");
                var (bytes, hash) = await HashAsync(copied, ct).ConfigureAwait(false);
                if (bytes != item.Size || !string.Equals(hash, item.Sha256, StringComparison.Ordinal)) throw new IOException("destination_verification_failed");
                await SetFileStateAsync(db, item.Id, itemToken, "Copied", time.GetUtcNow(), null, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var attempts = item.Attempts;
                var terminal = attempts >= MaxAttempts;
                var error = (ex.GetType().Name + ": " + ex.Message);
                if (error.Length > 1000) error = error[..1000];
                var retryAt = time.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, attempts)));
                await SetFileStateAsync(db, item.Id, itemToken, terminal ? "Failed" : "Pending", null, error, ct, terminal ? 0 : retryAt.UtcTicks).ConfigureAwait(false);
                logger.LogWarning("Attachment migration file {FileId} failed on attempt {Attempt}.", item.Id, attempts);
                if (!terminal)
                {
                    await StopRenewingAsync(renewal, renewing).ConfigureAwait(false);
                    await db.AttachmentStorageMigrationJobs.Where(x => x.Id == candidate && x.LeaseToken == token && x.State == "Running")
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtTicks, (long?)retryAt.UtcTicks), ct).ConfigureAwait(false);
                    return;
                }
            }
            finally
            {
                await StopRenewingAsync(renewal, renewing).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Keeps the job's and the file's leases alive while one file is copied or cleaned up, however long it takes.</summary>
    private async Task RenewLeasesAsync(Guid jobId, Guid jobToken, Guid fileId, Guid fileToken, CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(LeaseRenewal, time);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
                    var until = (long?)(time.GetUtcNow() + LeaseDuration).UtcTicks;
                    await db.AttachmentStorageMigrationJobs.Where(x => x.Id == jobId && x.LeaseToken == jobToken)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtTicks, until), ct).ConfigureAwait(false);
                    await db.AttachmentStorageMigrationFiles.Where(x => x.Id == fileId && x.LeaseToken == fileToken)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtTicks, until), ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Renewing the lease of migration file {FileId} failed ({ExceptionType}).", fileId, ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The file is done.
        }
    }

    private static async Task StopRenewingAsync(CancellationTokenSource renewal, Task renewing)
    {
        if (!renewal.IsCancellationRequested) await renewal.CancelAsync().ConfigureAwait(false);
        await renewing.ConfigureAwait(false);
    }

    /// <summary>
    /// Source cleanup (requested through the admin API after the rollback window): removes the copies a
    /// completed cutover, and any finished rollback copy, left in the previous provider. A copy is kept
    /// when an attachment still uses the previous provider, or when the attachment's active copy cannot
    /// be read back with the recorded size and SHA-256. Copies of deleted attachments are removed.
    /// </summary>
    private async Task CleanUpSourceAsync(IServiceProvider services, ChatXDbContext db, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var candidate = await db.AttachmentStorageMigrationJobs.AsNoTracking()
            .Where(x => x.State == "SourceCleanupQueued" || (x.State == "SourceCleaning" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= now.UtcTicks)))
            .OrderBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (candidate is null) return;
        var token = Guid.NewGuid();
        var claimedJob = await db.AttachmentStorageMigrationJobs.Where(x => x.Id == candidate &&
                (x.State == "SourceCleanupQueued" || (x.State == "SourceCleaning" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= now.UtcTicks))))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "SourceCleaning").SetProperty(x => x.UpdatedAtUtc, now)
                .SetProperty(x => x.LeaseToken, (Guid?)token).SetProperty(x => x.LeaseExpiresAtTicks, (long?)(now + LeaseDuration).UtcTicks), ct).ConfigureAwait(false);
        if (claimedJob != 1) return;
        var job = await db.AttachmentStorageMigrationJobs.AsNoTracking().SingleAsync(x => x.Id == candidate, ct).ConfigureAwait(false);
        var reverseJobIds = (await db.AttachmentStorageMigrationJobs.AsNoTracking()
                .Where(x => x.Id != job.Id && x.SourceProvider == job.DestinationProvider && x.DestinationProvider == job.SourceProvider
                    && (x.State == "Completed" || x.State == "CompletedWithErrors"))
                .ToListAsync(ct).ConfigureAwait(false))
            .Where(x => x.CreatedAtUtc > job.CreatedAtUtc).Select(x => x.Id).ToList();
        var registry = services.GetRequiredService<IAttachmentStorageProviderRegistry>();
        var source = registry.Resolve(job.SourceProvider);

        while (!ct.IsCancellationRequested)
        {
            var ticks = time.GetUtcNow().UtcTicks;
            var fileId = await db.AttachmentStorageMigrationFiles.AsNoTracking()
                .Where(x => (x.JobId == job.Id || reverseJobIds.Contains(x.JobId))
                    && (x.State == "Copied" || (x.State == "SourceCleaning" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= ticks)))
                    && x.AvailableAtTicks <= ticks)
                .OrderBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (fileId is null)
            {
                await FinishSourceCleanupAsync(services, db, job, reverseJobIds, token, ct).ConfigureAwait(false);
                return;
            }
            var itemToken = Guid.NewGuid();
            var claimed = await db.AttachmentStorageMigrationFiles.Where(x => x.Id == fileId
                    && (x.State == "Copied" || (x.State == "SourceCleaning" && (x.LeaseExpiresAtTicks == null || x.LeaseExpiresAtTicks <= ticks))))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "SourceCleaning").SetProperty(x => x.Attempts, x => x.Attempts + 1)
                    .SetProperty(x => x.LeaseToken, (Guid?)itemToken)
                    .SetProperty(x => x.LeaseExpiresAtTicks, (long?)(time.GetUtcNow() + LeaseDuration).UtcTicks), ct).ConfigureAwait(false);
            if (claimed != 1) continue;
            var item = await db.AttachmentStorageMigrationFiles.AsNoTracking().SingleAsync(x => x.Id == fileId && x.LeaseToken == itemToken, ct).ConfigureAwait(false);
            using var renewal = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var renewing = RenewLeasesAsync(job.Id, token, item.Id, itemToken, renewal.Token);
            try
            {
                var (state, reason) = await CleanUpSourceFileAsync(db, registry, source, job.SourceProvider, item, ct).ConfigureAwait(false);
                await SetFileStateAsync(db, item.Id, itemToken, state, item.CopiedAtUtc, reason, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var terminal = item.Attempts >= MaxAttempts;
                var error = ex.GetType().Name + ": " + ex.Message;
                if (error.Length > 1000) error = error[..1000];
                var retryAt = time.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(300, Math.Pow(2, item.Attempts)));
                await SetFileStateAsync(db, item.Id, itemToken, terminal ? "SourceCleanupFailed" : "Copied", item.CopiedAtUtc, error, ct, terminal ? 0 : retryAt.UtcTicks).ConfigureAwait(false);
                logger.LogWarning("Source cleanup for migration file {FileId} failed on attempt {Attempt}.", item.Id, item.Attempts);
                if (!terminal)
                {
                    await StopRenewingAsync(renewal, renewing).ConfigureAwait(false);
                    await db.AttachmentStorageMigrationJobs.Where(x => x.Id == job.Id && x.LeaseToken == token && x.State == "SourceCleaning")
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtTicks, (long?)retryAt.UtcTicks), ct).ConfigureAwait(false);
                    return;
                }
            }
            finally
            {
                await StopRenewingAsync(renewal, renewing).ConfigureAwait(false);
            }
        }
    }

    private static async Task<(string State, string? Reason)> CleanUpSourceFileAsync(ChatXDbContext db, IAttachmentStorageProviderRegistry registry,
        IAttachmentStorage source, string sourceProvider, AttachmentStorageMigrationFile item, CancellationToken ct)
    {
        var attachment = await db.Attachments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.AttachmentId, ct).ConfigureAwait(false);
        var live = attachment is not null && !attachment.ContentRemoved;
        var activeProvider = attachment?.StorageProvider ?? registry.DefaultProvider;
        if (live && activeProvider == sourceProvider) return ("SourceKept", "in_use_at_source");
        if (live && attachment!.StorageKey == item.StorageKey && attachment.Status is AttachmentStatus.Ready or AttachmentStatus.Quarantined or AttachmentStatus.Retained)
        {
            await using var active = await registry.Resolve(activeProvider).OpenReadAsync(attachment.StorageKey, ct).ConfigureAwait(false);
            if (active is null) return ("SourceKept", "active_copy_missing");
            var (bytes, hash) = await HashAsync(active, ct).ConfigureAwait(false);
            if (bytes != attachment.Size || !string.Equals(hash, attachment.Sha256, StringComparison.Ordinal)) return ("SourceKept", "active_copy_mismatch");
        }
        await source.DeleteAsync(item.StorageKey, ct).ConfigureAwait(false);
        return ("SourceDeleted", null);
    }

    private async Task FinishSourceCleanupAsync(IServiceProvider services, ChatXDbContext db, AttachmentStorageMigrationJob job,
        IReadOnlyCollection<Guid> reverseJobIds, Guid token, CancellationToken ct)
    {
        var files = db.AttachmentStorageMigrationFiles.Where(x => x.JobId == job.Id || reverseJobIds.Contains(x.JobId));
        var waiting = await files.Where(x => x.State == "Copied" || x.State == "SourceCleaning").Select(x => (long?)x.AvailableAtTicks).MinAsync(ct).ConfigureAwait(false);
        if (waiting is not null)
        {
            // Retries are scheduled; keep the lease until the earliest one is due.
            await db.AttachmentStorageMigrationJobs.Where(x => x.Id == job.Id && x.LeaseToken == token && x.State == "SourceCleaning")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtTicks, waiting), ct).ConfigureAwait(false);
            return;
        }
        var deleted = await files.LongCountAsync(x => x.State == "SourceDeleted", ct).ConfigureAwait(false);
        var kept = await files.LongCountAsync(x => x.State == "SourceKept", ct).ConfigureAwait(false);
        var failed = await files.LongCountAsync(x => x.State == "SourceCleanupFailed", ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var finished = await db.AttachmentStorageMigrationJobs.Where(x => x.Id == job.Id && x.LeaseToken == token && x.State == "SourceCleaning")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, kept + failed == 0 ? "SourceCleaned" : "SourceCleanedWithWarnings")
                .SetProperty(x => x.UpdatedAtUtc, now).SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.LeaseExpiresAtTicks, (long?)null), ct)
            .ConfigureAwait(false);
        if (finished != 1) return;
        // A rollback copy whose files were removed can no longer be used for a rollback.
        await db.AttachmentStorageMigrationJobs.Where(x => reverseJobIds.Contains(x.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "Superseded").SetProperty(x => x.UpdatedAtUtc, now), ct).ConfigureAwait(false);
        await services.GetRequiredService<AuditService>().RecordAsync(AuditActions.StorageMigrationSourceCleanupCompleted, null, "storage_migration", job.Id.ToString("D"),
            new Dictionary<string, object?> { ["sourceProvider"] = job.SourceProvider, ["deleted"] = deleted, ["kept"] = kept, ["failed"] = failed },
            succeeded: failed == 0, cancellationToken: ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        logger.LogInformation("Storage migration {JobId}: source cleanup finished ({Deleted} removed, {Kept} kept, {Failed} failed).", job.Id, deleted, kept, failed);
    }

    /// <summary>
    /// Finishes or releases a switch that a process exit left half done. A switch that began after this
    /// process started is still being carried out by an admin request (verification can take a while),
    /// so it is left alone.
    /// </summary>
    private static async Task RecoverInterruptedSwitchesAsync(ChatXDbContext db, string activeProvider, DateTimeOffset startedAtUtc, DateTimeOffset now, CancellationToken ct)
    {
        var switching = await db.AttachmentStorageMigrationJobs.AsNoTracking()
            .Where(x => x.State == "CuttingOver" || x.State == "RollbackCuttingOver")
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var job in switching.Where(x => x.UpdatedAtUtc < startedAtUtc))
        {
            if (job.State == "CuttingOver" && activeProvider == job.SourceProvider)
            {
                await db.AttachmentStorageMigrationJobs.Where(x => x.Id == job.Id && x.State == "CuttingOver")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "Completed").SetProperty(x => x.UpdatedAtUtc, now), ct).ConfigureAwait(false);
                continue;
            }
            if (job.State == "CuttingOver" && activeProvider == job.DestinationProvider)
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                await MoveProviderReferencesAsync(db, job.SourceProvider, job.DestinationProvider, ct).ConfigureAwait(false);
                await db.AttachmentStorageMigrationJobs.Where(x => x.Id == job.Id && x.State == "CuttingOver")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "CutoverComplete").SetProperty(x => x.UpdatedAtUtc, now), ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                continue;
            }
            if (job.State == "RollbackCuttingOver" && activeProvider == job.DestinationProvider)
            {
                await db.AttachmentStorageMigrationJobs.Where(x => x.Id == job.Id && x.State == "RollbackCuttingOver")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "CutoverComplete").SetProperty(x => x.UpdatedAtUtc, now), ct).ConfigureAwait(false);
                continue;
            }
            if (job.State == "RollbackCuttingOver" && activeProvider == job.SourceProvider)
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
                await MoveProviderReferencesAsync(db, job.DestinationProvider, job.SourceProvider, ct).ConfigureAwait(false);
                await db.AttachmentStorageMigrationJobs.Where(x => x.Id == job.Id && x.State == "RollbackCuttingOver")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "RolledBack").SetProperty(x => x.UpdatedAtUtc, now), ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private static Task<int> MoveProviderReferencesAsync(ChatXDbContext db, string from, string to, CancellationToken ct) =>
        db.Attachments.Where(a => (a.StorageProvider == from || a.StorageProvider == null)
                && !a.ContentRemoved && (a.Status == Domain.Attachments.AttachmentStatus.Ready || a.Status == Domain.Attachments.AttachmentStatus.Quarantined || a.Status == Domain.Attachments.AttachmentStatus.Retained))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.StorageProvider, to), ct);

    private async Task CompleteIfFinishedAsync(ChatXDbContext db, Guid jobId, Guid token, CancellationToken ct)
    {
        var remaining = await db.AttachmentStorageMigrationFiles.AnyAsync(x => x.JobId == jobId && (x.State == "Pending" || x.State == "Copying"), ct).ConfigureAwait(false);
        if (remaining)
        {
            // Look again when the next retry is due or another worker's file lease runs out, whichever comes first.
            var nextRetry = await db.AttachmentStorageMigrationFiles.Where(x => x.JobId == jobId && (x.State == "Pending" || x.State == "Copying"))
                .Select(x => (long?)(x.State == "Pending" ? x.AvailableAtTicks : x.LeaseExpiresAtTicks ?? 0)).MinAsync(ct).ConfigureAwait(false);
            if (nextRetry is not null)
                await db.AttachmentStorageMigrationJobs.Where(x => x.Id == jobId && x.LeaseToken == token && x.State == "Running")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseExpiresAtTicks, nextRetry), ct).ConfigureAwait(false);
            return;
        }
        var failed = await db.AttachmentStorageMigrationFiles.AnyAsync(x => x.JobId == jobId && x.State == "Failed", ct).ConfigureAwait(false);
        await db.AttachmentStorageMigrationJobs.Where(x => x.Id == jobId && x.LeaseToken == token && x.State == "Running")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, failed ? "CompletedWithErrors" : "Completed")
                .SetProperty(x => x.UpdatedAtUtc, time.GetUtcNow())
                .SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.LeaseExpiresAtTicks, (long?)null), ct).ConfigureAwait(false);
    }

    private static Task<int> SetFileStateAsync(ChatXDbContext db, Guid id, Guid token, string state, DateTimeOffset? copiedAt,
        string? error, CancellationToken ct, long availableAtTicks = 0) =>
        db.AttachmentStorageMigrationFiles.Where(x => x.Id == id && x.LeaseToken == token)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, state).SetProperty(x => x.CopiedAtUtc, copiedAt)
                .SetProperty(x => x.LastError, error).SetProperty(x => x.AvailableAtTicks, availableAtTicks)
                .SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.LeaseExpiresAtTicks, (long?)null), ct);

    private static async Task<(long Bytes, string Hash)> HashAsync(Stream input, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024]; long bytes = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0) { hash.AppendData(buffer, 0, read); bytes += read; }
        return (bytes, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    /// <summary>Counts and hashes what is read through it. Does not own <paramref name="hash"/>, which stays usable after the stream is disposed.</summary>
    private sealed class HashingReadStream(Stream inner, IncrementalHash hash) : Stream
    {
        public long BytesRead { get; private set; }
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) { var n = inner.Read(buffer, offset, count); hash.AppendData(buffer, offset, n); BytesRead += n; return n; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) { var n = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false); hash.AppendData(buffer.Span[..n]); BytesRead += n; return n; }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
