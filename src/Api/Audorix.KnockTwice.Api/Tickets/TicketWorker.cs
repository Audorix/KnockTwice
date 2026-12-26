using Audorix.KnockTwice.Application.Tickets;

namespace Audorix.KnockTwice.Api.Tickets;

/// <summary>Repeats unanswered ticket requests and reads the statuses of linked tickets (Phase 86).</summary>
internal sealed class TicketWorker(IServiceScopeFactory scopes, ILogger<TicketWorker> logger) : Hosting.QuietBackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    // Two loops: reading many statuses does not hold up a ticket somebody waits for.
    protected override Task RunAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(LoopAsync((s, ct) => s.RetryDueAsync(ct), stoppingToken), LoopAsync((s, ct) => s.RefreshAsync(ct), stoppingToken));

    private async Task LoopAsync(Func<TicketService, CancellationToken, Task<bool>> work, CancellationToken stoppingToken)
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
                    more = await work(scope.ServiceProvider.GetRequiredService<TicketService>(), stoppingToken).ConfigureAwait(false);
                }
                while (more);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable, or not migrated yet: tried again at the next tick.
                logger.LogDebug("Ticket work skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
