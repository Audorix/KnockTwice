using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Domain.Ai;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Ai;

/// <summary>
/// Runs jobs for AI providers, a few at a time (Phase 91). A lease that is renewed while working lets
/// another instance continue after a crash, and tells this one within seconds that a job was cancelled.
/// </summary>
internal sealed class AiJobWorker(IServiceScopeFactory scopes, IOptionsMonitor<AiSettings> settings, TimeProvider time, ILogger<AiJobWorker> logger) : Hosting.QuietBackgroundService
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PurgeEvery = TimeSpan.FromMinutes(1);

    private TimeSpan Interval => TimeSpan.FromMilliseconds(Math.Clamp(settings.CurrentValue.JobPollInterval.TotalMilliseconds, 50, 20_000));

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var running = new List<Task>();
        var nextPurge = DateTimeOffset.MinValue;
        try
        {
            while (true)
            {
                await Task.Delay(Interval, stoppingToken).ConfigureAwait(false);
                running.RemoveAll(task => task.IsCompleted);
                try
                {
                    if (time.GetUtcNow() >= nextPurge)
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<AiJobService>().PurgeAsync(stoppingToken).ConfigureAwait(false);
                        nextPurge = time.GetUtcNow() + PurgeEvery;
                    }

                    while (running.Count < Math.Clamp(settings.CurrentValue.JobsAtOnce, 1, 16))
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        var token = Guid.NewGuid();
                        var now = time.GetUtcNow();
                        if (await scope.ServiceProvider.GetRequiredService<IAiJobStore>().ClaimAsync(now.UtcTicks, (now + Lease).UtcTicks, token, stoppingToken).ConfigureAwait(false) is not { } job)
                        {
                            break;
                        }

                        running.Add(WorkAsync(job, token, stoppingToken));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Database unavailable (or not migrated yet): try again on the next tick.
                    logger.LogDebug("AI jobs skipped ({ExceptionType}).", ex.GetType().Name);
                }
            }
        }
        finally
        {
            await Task.WhenAll(running).ConfigureAwait(false);
        }
    }

    /// <summary>Never throws.</summary>
    private async Task WorkAsync(AiJob job, Guid token, CancellationToken stoppingToken)
    {
        using var working = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var renewing = RenewAsync(job.Id, token, working);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var state = await scope.ServiceProvider.GetRequiredService<AiJobService>().RunAsync(job, token, working.Token, stoppingToken).ConfigureAwait(false);
            logger.LogInformation("AI job {JobId} ({Kind}, {Seconds} s of audio), attempt {Attempt}: {State}.", job.Id, job.Kind, job.AudioSeconds, job.Attempts, state?.ToString() ?? "given up");
        }
        catch (OperationCanceledException)
        {
            // Cancelled, switched off, taken over, or the server stops: then another attempt follows when the lease ends.
        }
        catch (Exception ex)
        {
            // The database, most likely. The lease ends by itself.
            logger.LogWarning("AI job {JobId} was interrupted ({ExceptionType}).", job.Id, ex.GetType().Name);
        }
        finally
        {
            await working.CancelAsync().ConfigureAwait(false);
            await renewing.ConfigureAwait(false);
        }
    }

    private async Task RenewAsync(Guid jobId, Guid token, CancellationTokenSource working)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Interval, working.Token).ConfigureAwait(false);
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    if (!await scope.ServiceProvider.GetRequiredService<IAiJobStore>().RenewAsync(jobId, token, (time.GetUtcNow() + Lease).UtcTicks, working.Token).ConfigureAwait(false))
                    {
                        await working.CancelAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug("The lease of an AI job could not be renewed ({ExceptionType}).", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Finished.
        }
    }
}
