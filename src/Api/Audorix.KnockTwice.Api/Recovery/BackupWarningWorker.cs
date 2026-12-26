using Audorix.KnockTwice.Application.Recovery;

namespace Audorix.KnockTwice.Api.Recovery;

/// <summary>Looks every ten minutes whether administrators have to be warned about backups (Phase 87).</summary>
internal sealed class BackupWarningWorker(IServiceScopeFactory scopes, ILogger<BackupWarningWorker> logger) : Hosting.QuietBackgroundService
{
    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                foreach (var (kind, state, sent) in await scope.ServiceProvider.GetRequiredService<RecoveryService>().WarnAsync(stoppingToken).ConfigureAwait(false))
                {
                    logger.LogWarning("{Kind}: {State}. {Count} administrator(s) were emailed.", kind, state, sent);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable, or not migrated yet: tried again at the next tick.
                logger.LogDebug("Backup check skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
