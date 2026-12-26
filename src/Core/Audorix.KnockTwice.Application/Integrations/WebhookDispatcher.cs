using Audorix.KnockTwice.Domain.Integrations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Integrations;

/// <summary>
/// Sends waiting deliveries (Phase 85). One worker at a time per webhook, oldest first; other webhooks
/// do not wait for a slow one. After a crash a delivery can be sent twice, with the same event id.
/// </summary>
public sealed class WebhookDispatcher(IIntegrationStore store, IWebhookSender sender, IWebhookSecretProtector secrets, IOptions<IntegrationSettings> settings, TimeProvider time)
{
    private const int DeliveriesPerTurn = 20;

    /// <summary>Longer than a turn in which every answer takes its full time.</summary>
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    public Task<int> DistributeAsync(CancellationToken cancellationToken) => store.DistributeEventsAsync(100, settings.Value.RetryWindow, cancellationToken);

    public Task<int> CleanUpAsync(CancellationToken cancellationToken) =>
        store.ForgetDeliveriesAsync((time.GetUtcNow() - settings.Value.HistoryRetention).UtcTicks, cancellationToken);

    /// <summary>Works on one webhook for a while. False when nothing is due.</summary>
    public async Task<bool> SendAsync(CancellationToken cancellationToken)
    {
        var token = Guid.NewGuid();
        var now = time.GetUtcNow();
        if (await store.ClaimAsync(now.UtcTicks, (now + Lease).UtcTicks, token, cancellationToken).ConfigureAwait(false) is not { } webhook)
        {
            return false;
        }

        var failures = webhook.Failures;
        try
        {
            var keys = Secrets(webhook, now);
            foreach (var delivery in await store.ListDueAsync(webhook.Id, now.UtcTicks, DeliveriesPerTurn, cancellationToken).ConfigureAwait(false))
            {
                if (!await store.IsMineAsync(webhook.Id, token, cancellationToken).ConfigureAwait(false))
                {
                    break;
                }

                var result = keys.Count == 0
                    ? new WebhookResult(null, WebhookErrors.SecretUnreadable)
                    : await sender.SendAsync(new Uri(webhook.Address), delivery.EventId, delivery.Payload, keys, cancellationToken).ConfigureAwait(false);
                failures = result.Error is null ? 0 : failures + 1;
                await RecordAsync(delivery, result).ConfigureAwait(false);
                if (failures > 0)
                {
                    break; // The next one waits for the pause below, instead of failing as well.
                }
            }
        }
        finally
        {
            var pause = failures == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Min(600, 5 * Math.Pow(2, Math.Min(failures, 10))));
            await store.ReleaseAsync(webhook.Id, token, failures, (time.GetUtcNow() + pause).UtcTicks, CancellationToken.None).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>When a delivery is tried again after so many attempts.</summary>
    public static TimeSpan RetryDelay(int attempts) => attempts switch
    {
        <= 1 => TimeSpan.FromSeconds(30),
        2 => TimeSpan.FromMinutes(2),
        3 => TimeSpan.FromMinutes(10),
        4 => TimeSpan.FromMinutes(30),
        5 => TimeSpan.FromHours(1),
        6 => TimeSpan.FromHours(3),
        _ => TimeSpan.FromHours(6),
    };

    private Task RecordAsync(WebhookDelivery delivery, WebhookResult result)
    {
        var now = time.GetUtcNow();
        var state = result.Error is null ? WebhookDeliveryState.Delivered
            : now.UtcTicks >= delivery.GiveUpAtTicks ? WebhookDeliveryState.Failed : WebhookDeliveryState.Pending;
        // The last attempt is at the end of the window, not somewhere before it.
        var next = Math.Min((now + RetryDelay(delivery.Attempts + 1)).UtcTicks, Math.Max(delivery.GiveUpAtTicks, now.UtcTicks));
        return store.RecordAttemptAsync(delivery.Id, state, result, now.UtcTicks, next, CancellationToken.None);
    }

    private List<string> Secrets(Webhook webhook, DateTimeOffset now)
    {
        var all = new List<string>();
        if (secrets.Unprotect(webhook.ProtectedSecret) is { } current)
        {
            all.Add(current);
        }

        if (webhook.ProtectedPreviousSecret is { } old && webhook.PreviousSecretUntilTicks > now.UtcTicks && secrets.Unprotect(old) is { } previous)
        {
            all.Add(previous);
        }

        return all;
    }
}
