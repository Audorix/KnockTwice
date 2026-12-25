using Audorix.KnockTwice.Application.Importing;
using Audorix.KnockTwice.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Importing;

/// <summary>Checks and runs imports one after another (Phase 80), and erases files that are no longer needed. Leases work as for exports.</summary>
internal sealed class WorkspaceImportWorker(
    IServiceScopeFactory scopes, IOptions<ImportSettings> settings, TimeProvider time, ILogger<WorkspaceImportWorker> logger) : Hosting.QuietBackgroundService
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RenewEvery = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PurgeEvery = TimeSpan.FromMinutes(1);

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var nextPurge = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(settings.Value.PollInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                while (await RunNextAsync(stoppingToken).ConfigureAwait(false))
                {
                    nextPurge = DateTimeOffset.MinValue;
                }

                if (time.GetUtcNow() >= nextPurge)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<WorkspaceImportService>().PurgeAsync(100, stoppingToken).ConfigureAwait(false);
                    nextPurge = time.GetUtcNow() + PurgeEvery;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable (or not migrated yet): try again on the next tick.
                logger.LogDebug("Imports skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }

    private async Task<bool> RunNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IWorkspaceImportStore>();
        var token = Guid.NewGuid();
        var now = time.GetUtcNow();
        if (await store.ClaimAsync(now.UtcTicks, (now + Lease).UtcTicks, token, stoppingToken).ConfigureAwait(false) is not { } import)
        {
            return false;
        }

        if (import.Attempts > MaxAttempts)
        {
            // The process ended every time while working on it.
            await store.ReleaseAsync(import.Id, token, null, "import_failed", stoppingToken).ConfigureAwait(false);
            return true;
        }

        using var working = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var renewing = RenewAsync(import.Id, token, working);
        var progressed = false;
        try
        {
            var importer = scope.ServiceProvider.GetRequiredService<WorkspaceImporter>();
            if (import.Status == WorkspaceImportStatus.Checking)
            {
                var report = await importer.CheckAsync(import, working.Token).ConfigureAwait(false);
                await store.SaveReportAsync(import.Id, token, report, stoppingToken).ConfigureAwait(false);
            }
            else
            {
                await importer.ImportAsync(import, done =>
                {
                    progressed = true;
                    return store.SaveProgressAsync(import.Id, token, done, working.Token);
                }, working.Token).ConfigureAwait(false);
                await store.CompleteAsync(import.Id, token, time.GetUtcNow().UtcTicks, stoppingToken).ConfigureAwait(false);
                logger.LogInformation("Import {ImportId} is complete.", import.Id);
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Deleted, or taken over by another worker.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var code = (ex as ImportFileException)?.Code;
            var final = code is not null || (!progressed && import.Attempts >= MaxAttempts);
            logger.LogWarning(ex, "Import {ImportId} failed, {Next}.", import.Id, final ? "giving up" : "will be tried again");
            await using var retry = scopes.CreateAsyncScope();
            await retry.ServiceProvider.GetRequiredService<IWorkspaceImportStore>().ReleaseAsync(import.Id, token,
                final ? null : (time.GetUtcNow() + (settings.Value.PollInterval * 10 * import.Attempts)).UtcTicks, code ?? "import_failed", stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            await working.CancelAsync().ConfigureAwait(false);
            await renewing.ConfigureAwait(false);
        }

        return true;
    }

    private async Task RenewAsync(Guid importId, Guid token, CancellationTokenSource working)
    {
        try
        {
            using var timer = new PeriodicTimer(RenewEvery);
            while (await timer.WaitForNextTickAsync(working.Token).ConfigureAwait(false))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    if (!await scope.ServiceProvider.GetRequiredService<IWorkspaceImportStore>()
                            .RenewAsync(importId, token, (time.GetUtcNow() + Lease).UtcTicks, working.Token).ConfigureAwait(false))
                    {
                        await working.CancelAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug("The lease of an import could not be renewed ({ExceptionType}).", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Finished.
        }
    }
}
