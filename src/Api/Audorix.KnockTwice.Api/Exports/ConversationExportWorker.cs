using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Exports;
using Audorix.KnockTwice.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Exports;

/// <summary>
/// Builds requested exports one after another and erases those whose time is over (Phase 79). A lease
/// that is renewed while building lets another instance continue after a crash.
/// </summary>
internal sealed class ConversationExportWorker(
    IServiceScopeFactory scopes, IOptions<ExportSettings> settings, TimeProvider time, ILogger<ConversationExportWorker> logger) : Hosting.QuietBackgroundService
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RenewEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PurgeEvery = TimeSpan.FromMinutes(1);

    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var nextPurge = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(settings.Value.PollInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                if (time.GetUtcNow() >= nextPurge)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var erased = await scope.ServiceProvider.GetRequiredService<ConversationExportService>().PurgeAsync(100, stoppingToken).ConfigureAwait(false);
                    if (erased > 0)
                    {
                        logger.LogInformation("{Count} conversation export(s) erased: their time is over.", erased);
                    }

                    nextPurge = time.GetUtcNow() + PurgeEvery;
                }

                while (await BuildNextAsync(stoppingToken).ConfigureAwait(false))
                {
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable (or not migrated yet): try again on the next tick.
                logger.LogDebug("Conversation exports skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }

    private async Task<bool> BuildNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;

        // While files move to another storage provider nothing new is written.
        if (await services.GetRequiredService<IStorageMigrationGate>().IsClosedAsync(stoppingToken).ConfigureAwait(false))
        {
            return false;
        }

        var store = services.GetRequiredService<IConversationExportStore>();
        var storage = services.GetRequiredService<IAttachmentStorageProviderRegistry>();
        var token = Guid.NewGuid();
        var now = time.GetUtcNow();
        if (await store.ClaimAsync(storage.DefaultProvider, now.UtcTicks, (now + Lease).UtcTicks, token, stoppingToken).ConfigureAwait(false) is not { } export)
        {
            return false;
        }

        if (export.Attempts > MaxAttempts)
        {
            // The process ended every time while building it.
            await store.ReleaseAsync(export.Id, token, null, stoppingToken).ConfigureAwait(false);
            return true;
        }

        using var working = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var renewing = RenewAsync(export.Id, token, working);
        try
        {
            var result = await services.GetRequiredService<ConversationExportBuilder>().BuildAsync(export, working.Token).ConfigureAwait(false);
            if (await store.CompleteAsync(export.Id, token, result, time.GetUtcNow().UtcTicks, stoppingToken).ConfigureAwait(false))
            {
                logger.LogInformation("Conversation export {ExportId} is ready: {Messages} message(s), {Files} file(s).", export.Id, result.Messages, result.Files);
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Deleted, or taken over by another worker.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Without access to the conversation another try cannot help.
            var final = ex is ResourceNotFoundException || export.Attempts >= MaxAttempts;
            logger.LogWarning("Conversation export {ExportId} failed ({ExceptionType}), {Next}.", export.Id, ex.GetType().Name, final ? "giving up" : "will be tried again");
            await using var retry = scopes.CreateAsyncScope();
            await retry.ServiceProvider.GetRequiredService<IConversationExportStore>()
                .ReleaseAsync(export.Id, token, final ? null : (time.GetUtcNow() + TimeSpan.FromSeconds(30 * export.Attempts)).UtcTicks, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            await working.CancelAsync().ConfigureAwait(false);
            await renewing.ConfigureAwait(false);
        }

        if (await store.FindAsync(export.Id, stoppingToken).ConfigureAwait(false) is null)
        {
            // Deleted while it was built: nothing refers to what was written any more.
            await storage.Resolve(export.StorageProvider).DeleteAsync(export.StorageKey, stoppingToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Keeps the lease while building; stops the work when the export was deleted or taken over.</summary>
    private async Task RenewAsync(Guid exportId, Guid token, CancellationTokenSource working)
    {
        try
        {
            using var timer = new PeriodicTimer(RenewEvery);
            while (await timer.WaitForNextTickAsync(working.Token).ConfigureAwait(false))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    if (!await scope.ServiceProvider.GetRequiredService<IConversationExportStore>()
                            .RenewAsync(exportId, token, (time.GetUtcNow() + Lease).UtcTicks, working.Token).ConfigureAwait(false))
                    {
                        await working.CancelAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogDebug("The lease of an export could not be renewed ({ExceptionType}).", ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Finished.
        }
    }
}
