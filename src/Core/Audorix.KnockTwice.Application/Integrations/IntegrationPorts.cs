using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Integrations;

namespace Audorix.KnockTwice.Application.Integrations;

/// <summary>Service accounts and webhooks (Phase 85).</summary>
public sealed class IntegrationSettings
{
    public const string SectionName = "Integrations";

    /// <summary>
    /// Lets webhooks reach private and local addresses, also with plain http. For installations whose
    /// organizations are all trusted with the server's internal network.
    /// </summary>
    public bool AllowPrivateNetworks { get; set; }

    /// <summary>How long a delivery is tried.</summary>
    public TimeSpan RetryWindow { get; set; } = TimeSpan.FromDays(3);

    /// <summary>How long deliveries stay in the history.</summary>
    public TimeSpan HistoryRetention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Requests per minute and address to the API for service accounts.</summary>
    public int RequestsPerMinute { get; set; } = 300;

    public bool IsValid() =>
        RetryWindow >= TimeSpan.FromMinutes(1) && RetryWindow <= TimeSpan.FromDays(14)
        && HistoryRetention >= RetryWindow && HistoryRetention <= TimeSpan.FromDays(365)
        && RequestsPerMinute is >= 1 and <= 100_000;
}

/// <param name="Error">Null when it was delivered; a code from <see cref="WebhookErrors"/> otherwise.</param>
public sealed record WebhookResult(int? Status, string? Error);

public static class WebhookErrors
{
    /// <summary>An answer other than 2xx.</summary>
    public const string Refused = "webhook_refused";
    public const string Timeout = "webhook_timeout";
    public const string Unreachable = "webhook_unreachable";
    public const string AddressNotAllowed = "webhook_address_not_allowed";

    /// <summary>The secret can no longer be read, for example after a restore without the keys.</summary>
    public const string SecretUnreadable = "webhook_secret_unreadable";
}

public interface IWebhookSender
{
    Task<WebhookResult> SendAsync(Uri address, Guid eventId, string payload, IReadOnlyList<string> secrets, CancellationToken cancellationToken);
}

public interface IWebhookSecretProtector
{
    string Protect(string value);

    string? Unprotect(string value);
}

/// <param name="Failed">Deliveries in the history that were given up.</param>
public sealed record WebhookCounts(int Pending, int Failed, long? LastDeliveredTicks);

public sealed record DeliveryPage(IReadOnlyList<WebhookDelivery> Items, int Total);

public interface IIntegrationStore
{
    Task<IReadOnlyList<ServiceAccount>> ListAccountsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Not tracked.</summary>
    Task<ServiceAccount?> FindAccountByKeyAsync(string keyHash, CancellationToken cancellationToken);

    Task TouchAccountAsync(Guid accountId, long nowTicks, long ifBeforeTicks, CancellationToken cancellationToken);

    void Add(ServiceAccount account);

    void Remove(ServiceAccount account);

    Task<IReadOnlyList<Webhook>> ListWebhooksAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, WebhookCounts>> CountDeliveriesAsync(IReadOnlyCollection<Guid> webhookIds, CancellationToken cancellationToken);

    void Add(Webhook webhook);

    void Add(WebhookDelivery delivery);

    /// <summary>With its deliveries.</summary>
    void Remove(Webhook webhook);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<DeliveryPage> ListDeliveriesAsync(Guid webhookId, WebhookDeliveryState? state, int skip, int take, CancellationToken cancellationToken);

    /// <summary>Sends one delivery, or all given up ones, again. Returns how many.</summary>
    Task<int> ReplayAsync(Guid webhookId, Guid? deliveryId, long nowTicks, long giveUpAtTicks, CancellationToken cancellationToken);

    // ---- Cases for service accounts ---

    /// <summary>Highest case number first, without demo data.</summary>
    Task<IReadOnlyList<Conversation>> ListCasesAsync(Guid organizationId, SupportStatus? status, long beforeNumber, int take, CancellationToken cancellationToken);

    Task<Conversation?> FindCaseAsync(Guid organizationId, Guid conversationId, CancellationToken cancellationToken);

    // ---- Dispatcher ---

    /// <summary>Turns waiting support events into deliveries. Returns how many events were handled.</summary>
    Task<int> DistributeEventsAsync(int limit, TimeSpan window, CancellationToken cancellationToken);

    /// <summary>A webhook with due deliveries, for this worker only until <paramref name="untilTicks"/>.</summary>
    Task<Webhook?> ClaimAsync(long nowTicks, long untilTicks, Guid token, CancellationToken cancellationToken);

    /// <summary>False when it was removed, switched off, or another worker has it.</summary>
    Task<bool> IsMineAsync(Guid webhookId, Guid token, CancellationToken cancellationToken);

    /// <summary>Oldest first, not tracked.</summary>
    Task<IReadOnlyList<WebhookDelivery>> ListDueAsync(Guid webhookId, long nowTicks, int take, CancellationToken cancellationToken);

    Task RecordAttemptAsync(Guid deliveryId, WebhookDeliveryState state, WebhookResult result, long nowTicks, long nextAttemptTicks, CancellationToken cancellationToken);

    Task ReleaseAsync(Guid webhookId, Guid token, int failures, long notBeforeTicks, CancellationToken cancellationToken);

    /// <summary>Finished deliveries older than this leave the history.</summary>
    Task<int> ForgetDeliveriesAsync(long createdBeforeTicks, CancellationToken cancellationToken);
}
