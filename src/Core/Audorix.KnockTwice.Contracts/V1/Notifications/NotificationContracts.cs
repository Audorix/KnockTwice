namespace Audorix.KnockTwice.Contracts.V1.Notifications;

/// <param name="Enabled">Whether the installation sends Web Push.</param>
/// <param name="PublicKey">The VAPID public key (base64url) to pass to <c>PushManager.subscribe</c> as <c>applicationServerKey</c>; null when disabled.</param>
public sealed record PushConfigurationResponse(bool Enabled, string? PublicKey);

/// <summary>A browser's push subscription, as <c>PushSubscription.toJSON()</c> returns it.</summary>
public sealed record PushSubscriptionRequest(string? Endpoint, PushSubscriptionKeys? Keys);

public sealed record PushSubscriptionKeys(string? P256dh, string? Auth);

public sealed record PushUnsubscribeRequest(string? Endpoint);

/// <summary>Phase 74: what the server can push to phones.</summary>
/// <param name="Platforms"><c>android</c> and/or <c>ios</c>: the platforms this server has push credentials for (empty when push is off).</param>
public sealed record NativePushConfigurationResponse(IReadOnlyList<string> Platforms);

/// <summary>Phase 74: a phone running the Knock Twice app.</summary>
/// <param name="Platform"><c>android</c> (Firebase Cloud Messaging) or <c>ios</c> (Apple Push Notification service).</param>
/// <param name="Token">The registration token FCM gave the app, or the APNs device token (hex).</param>
public sealed record NativePushDeviceRequest(string? Platform, string? Token);
