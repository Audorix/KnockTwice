using Audorix.KnockTwice.Application.Drives;

namespace Audorix.KnockTwice.Api.Drives;

/// <summary>Moves organizations' documents between storages and deletes leftover files (Phase 84).</summary>
internal sealed class FileMoveWorker(IServiceScopeFactory scopes, ILogger<FileMoveWorker> logger) : Hosting.QuietBackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                bool more;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var mover = scope.ServiceProvider.GetRequiredService<FileMover>();
                    more = await mover.RunAsync(stoppingToken).ConfigureAwait(false);
                    await mover.CleanUpAsync(20, stoppingToken).ConfigureAwait(false);
                }
                while (more);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable, or not migrated yet: the lease ends and the move continues.
                logger.LogDebug("Moving documents skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
