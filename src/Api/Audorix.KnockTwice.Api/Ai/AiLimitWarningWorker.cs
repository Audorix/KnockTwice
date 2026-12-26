using Audorix.KnockTwice.Application.Ai;

namespace Audorix.KnockTwice.Api.Ai;

/// <summary>Looks every five minutes whether owners have to be told that a monthly AI limit is near or reached (Phase 88).</summary>
internal sealed class AiLimitWarningWorker(IServiceScopeFactory scopes, ILogger<AiLimitWarningWorker> logger) : Hosting.QuietBackgroundService
{
    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                foreach (var (warning, sent) in await scope.ServiceProvider.GetRequiredService<AiService>().WarnAsync(stoppingToken).ConfigureAwait(false))
                {
                    logger.LogInformation("Organization {OrganizationId} is at {Percent} % of its {Capability} limit. {Count} owner(s) were emailed.",
                        warning.OrganizationId, warning.Percent, warning.Capability, sent);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable, or not migrated yet: tried again at the next tick.
                logger.LogDebug("AI limit check skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
