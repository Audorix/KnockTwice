using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Drives;

/// <param name="Files">Documents that are not where new ones go, and can be moved there.</param>
/// <param name="TooLarge">Documents that stay because the drive does not take files of their size.</param>
public sealed record FileMovePlan(long Files, long Bytes, long TooLarge);

/// <param name="Target">Where documents would go now; null = the installation's storage.</param>
/// <param name="Limits">Limits of the provider this move would meet: <c>google_daily</c>, <c>google_items</c>.</param>
/// <param name="Latest">The running move, or the last one.</param>
public sealed record FileMoveView(OrganizationFileStore? Target, FileMovePlan Plan, IReadOnlyList<string> Limits, OrganizationFileMove? Latest);

public interface IFileMoveStore
{
    Task<OrganizationFileMove?> FindAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<FileMovePlan> PlanAsync(Guid organizationId, string? target, CancellationToken cancellationToken);

    /// <summary>False when a move is running.</summary>
    Task<bool> TryStartAsync(OrganizationFileMove move, CancellationToken cancellationToken);

    Task<bool> StopAsync(Guid organizationId, long nowTicks, CancellationToken cancellationToken);

    /// <summary>Forgets the organization's move. After this no file of it changes its place.</summary>
    Task RemoveAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>A running move whose time has come, for this worker only until <paramref name="untilTicks"/>.</summary>
    Task<OrganizationFileMove?> ClaimAsync(long nowTicks, long untilTicks, Guid token, CancellationToken cancellationToken);

    /// <summary>False when the move was stopped or another worker has it.</summary>
    Task<bool> RenewAsync(Guid organizationId, Guid token, long untilTicks, CancellationToken cancellationToken);

    /// <summary>The next document to move, not tracked. Those left behind come first in the order and are passed over.</summary>
    Task<Attachment?> NextAsync(Guid organizationId, string? target, int skipped, CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: the attachment refers to the new place, the clean-up of the copy is called
    /// off and the clean-up of the original planned. False when the file was deleted or moved, or the
    /// move stopped, in the meantime; nothing changes then.
    /// </summary>
    Task<bool> SwitchAsync(Guid organizationId, Guid token, Attachment file, string provider, string key, StoredFileRemoval copy, StoredFileRemoval original, CancellationToken cancellationToken);

    Task SkipAsync(Guid organizationId, Guid token, CancellationToken cancellationToken);

    Task PostponeAsync(Guid organizationId, Guid token, bool skipFile, string errorCode, long notBeforeTicks, CancellationToken cancellationToken);

    /// <summary>Lets another worker, or this one later, continue.</summary>
    Task ReleaseAsync(Guid organizationId, Guid token, long nowTicks, CancellationToken cancellationToken);

    Task<bool> FinishAsync(Guid organizationId, Guid token, FileMoveState state, string? errorCode, long nowTicks, CancellationToken cancellationToken);

    Task PlanRemovalAsync(StoredFileRemoval removal, CancellationToken cancellationToken);

    Task<IReadOnlyList<StoredFileRemoval>> ListRemovalsAsync(long nowTicks, int limit, CancellationToken cancellationToken);

    /// <summary>Whether files still have to be deleted there.</summary>
    Task<bool> HasRemovalsAsync(string storageProvider, CancellationToken cancellationToken);

    Task RemovedAsync(Guid removalId, CancellationToken cancellationToken);

    Task RetryRemovalAsync(Guid removalId, long notBeforeTicks, CancellationToken cancellationToken);
}

/// <summary>
/// Moving an organization's existing documents to where its new ones go (Phase 84, ADR-048): to its
/// company drive, to another one, or back to the installation's storage. Owners and administrators
/// start and stop it; <see cref="FileMover"/> does the work in the background.
/// </summary>
public sealed class FileMoveService(
    IFileMoveStore moves, IFileStoreStore stores, OrganizationService organizations, AuditService audit, TimeProvider time)
{
    // Google's published limits: upload per account and day, and items in one folder.
    private const long GoogleBytesPerDay = 750L * 1000 * 1000 * 1000;
    private const long GoogleItemsPerFolder = 500_000;

    public async Task<FileMoveView> GetAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await ViewAsync(organizationId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<FileMoveView> StartAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var view = await ViewAsync(organizationId, cancellationToken).ConfigureAwait(false);
        if (view.Latest?.State == FileMoveState.Running)
        {
            throw new ConflictException("file_move_running");
        }

        if (view.Plan.Files == 0)
        {
            throw new ConflictException("file_move_nothing");
        }

        var move = OrganizationFileMove.Start(organizationId, userId, view.Target?.StorageProvider, view.Plan.Files, view.Plan.Bytes, time.GetUtcNow());
        if (!await moves.TryStartAsync(move, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("file_move_running");
        }

        await audit.RecordAsync(AuditActions.FileMoveStarted, userId, "organization", organizationId.ToString(), new Dictionary<string, object?>
        {
            ["target"] = view.Target?.Name,
            ["files"] = view.Plan.Files,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return view with { Latest = move };
    }

    /// <summary>The file being copied at this moment stays where it was. Moved ones stay moved.</summary>
    public async Task StopAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (await moves.StopAsync(organizationId, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false))
        {
            await audit.RecordAsync(AuditActions.FileMoveStopped, userId, "organization", organizationId.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<FileMoveView> ViewAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var target = (await stores.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.IsActive);
        var plan = await moves.PlanAsync(organizationId, target?.StorageProvider, cancellationToken).ConfigureAwait(false);
        var limits = new List<string>();
        if (target?.Provider == OrganizationDrive.Google)
        {
            if (plan.Bytes > GoogleBytesPerDay)
            {
                limits.Add("google_daily");
            }

            if (plan.Files + (await stores.CountFilesAsync(target.StorageProvider, cancellationToken).ConfigureAwait(false)).Files > GoogleItemsPerFolder)
            {
                limits.Add("google_items");
            }
        }

        return new FileMoveView(target, plan, limits, await moves.FindAsync(organizationId, cancellationToken).ConfigureAwait(false));
    }

    private async Task RequireManagerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Moves documents one by one (Phase 84): copy, compare the copy with the checksum of the upload,
/// switch, delete the original. Two workers on the same file do no harm: only one switch succeeds.
/// </summary>
public sealed class FileMover(
    IFileMoveStore moves, AttachmentService attachments, IAttachmentStorageProviderRegistry storage, IStorageMigrationGate gate, AuditService audit, TimeProvider time)
{
    /// <summary>Longer than copying one file takes. After a crash the move continues when it is over.</summary>
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(15);

    /// <summary>A copy nothing refers to by then never will be.</summary>
    private static readonly TimeSpan CopyDeadline = TimeSpan.FromDays(1);

    /// <summary>Then another organization gets its turn.</summary>
    private const int FilesPerTurn = 50;

    private const int TriesPerFile = 4;
    private const int RefusalsInARow = 12;
    private const int RemovalAttempts = 60;

    /// <summary>Works on one move for a while. False when there is nothing to do.</summary>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        // While all files move to another storage provider, nothing else is written.
        if (await gate.IsClosedAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var token = Guid.NewGuid();
        var now = time.GetUtcNow();
        if (await moves.ClaimAsync(now.UtcTicks, (now + Lease).UtcTicks, token, cancellationToken).ConfigureAwait(false) is not { } move)
        {
            return false;
        }

        var (organization, skipped, failures) = (move.OrganizationId, move.Skipped, move.Failures);
        for (var i = 0; i < FilesPerTurn; i++)
        {
            if (!await moves.RenewAsync(organization, token, (time.GetUtcNow() + Lease).UtcTicks, cancellationToken).ConfigureAwait(false)
                || await gate.IsClosedAsync(cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            if (await moves.NextAsync(organization, move.Target, skipped, cancellationToken).ConfigureAwait(false) is not { } file)
            {
                await FinishAsync(move, token, FileMoveState.Done, null, cancellationToken).ConfigureAwait(false);
                return true;
            }

            try
            {
                if (await MoveAsync(organization, token, move.Target, file, cancellationToken).ConfigureAwait(false))
                {
                    failures = 0;
                }
                else
                {
                    await moves.SkipAsync(organization, token, cancellationToken).ConfigureAwait(false);
                    skipped++;
                }
            }
            catch (Exception ex) when (ex is StorageUnavailableException or IOException or HttpRequestException or UnauthorizedAccessException)
            {
                var code = (ex as StorageUnavailableException)?.Code ?? "attachment_storage_unavailable";
                failures++;
                if (code == "company_storage_full" || failures >= RefusalsInARow)
                {
                    await FinishAsync(move, token, FileMoveState.Failed, code, cancellationToken).ConfigureAwait(false);
                    return true;
                }

                // Later again; a file that is refused every time does not hold up the others.
                var wait = TimeSpan.FromSeconds(Math.Min(600, 15 * Math.Pow(2, failures)));
                await moves.PostponeAsync(organization, token, failures % TriesPerFile == 0, code, (time.GetUtcNow() + wait).UtcTicks, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                // The server is being stopped: continue right after the start instead of when the lease ends.
                await moves.ReleaseAsync(organization, token, time.GetUtcNow().UtcTicks, CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }

        await moves.ReleaseAsync(organization, token, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Deletes what nothing refers to any more. Returns how many files are gone.</summary>
    public async Task<int> CleanUpAsync(int limit, CancellationToken cancellationToken)
    {
        var removed = 0;
        foreach (var file in await moves.ListRemovalsAsync(time.GetUtcNow().UtcTicks, limit, cancellationToken).ConfigureAwait(false))
        {
            removed += await RemoveAsync(file, cancellationToken).ConfigureAwait(false) ? 1 : 0;
        }

        return removed;
    }

    /// <summary>False when the file has to stay: missing, or changed since the upload.</summary>
    private async Task<bool> MoveAsync(Guid organization, Guid token, string? target, Attachment file, CancellationToken cancellationToken)
    {
        var provider = target ?? storage.DefaultProvider;
        var now = time.GetUtcNow();
        var key = await storage.Resolve(provider).NewKeyAsync(now, cancellationToken).ConfigureAwait(false);
        var copy = StoredFileRemoval.Plan(Guid.CreateVersion7(now), provider, key, now + CopyDeadline);
        await moves.PlanRemovalAsync(copy, cancellationToken).ConfigureAwait(false);
        var used = false;
        try
        {
            var outcome = await attachments.CopyContentAsync(file, provider, key, cancellationToken).ConfigureAwait(false);
            if (outcome == ContentCopy.Gone)
            {
                return true; // Deleted or moved a moment ago.
            }

            if (outcome != ContentCopy.Copied)
            {
                return false;
            }

            var original = StoredFileRemoval.Plan(Guid.CreateVersion7(now), file.StorageProvider, file.StorageKey, time.GetUtcNow());
            used = await moves.SwitchAsync(organization, token, file, provider, key, copy, original, CancellationToken.None).ConfigureAwait(false);
            if (used)
            {
                await RemoveAsync(original, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            if (!used)
            {
                await RemoveAsync(copy, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> RemoveAsync(StoredFileRemoval file, CancellationToken cancellationToken)
    {
        try
        {
            await storage.Resolve(file.StorageProvider).DeleteAsync(file.StorageKey, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is StorageUnavailableException or IOException or HttpRequestException or UnauthorizedAccessException)
        {
            if (file.Attempts < RemovalAttempts)
            {
                var wait = TimeSpan.FromMinutes(Math.Min(24 * 60, Math.Pow(2, Math.Min(file.Attempts, 11))));
                await moves.RetryRemovalAsync(file.Id, (time.GetUtcNow() + wait).UtcTicks, CancellationToken.None).ConfigureAwait(false);
                return false;
            }

            // About two months of refusals: the company has withdrawn the access for good.
        }

        await moves.RemovedAsync(file.Id, CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    private async Task FinishAsync(OrganizationFileMove move, Guid token, FileMoveState state, string? code, CancellationToken cancellationToken)
    {
        if (await moves.FinishAsync(move.OrganizationId, token, state, code, time.GetUtcNow().UtcTicks, cancellationToken).ConfigureAwait(false)
            && await moves.FindAsync(move.OrganizationId, cancellationToken).ConfigureAwait(false) is { } done)
        {
            await audit.RecordAsync(AuditActions.FileMoveFinished, move.StartedByUserId, "organization", move.OrganizationId.ToString(), new Dictionary<string, object?>
            {
                ["complete"] = state == FileMoveState.Done && done.Skipped == 0,
                ["files"] = done.MovedFiles,
                ["skipped"] = done.Skipped,
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }
}
