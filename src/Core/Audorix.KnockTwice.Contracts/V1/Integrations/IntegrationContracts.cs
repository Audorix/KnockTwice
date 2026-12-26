namespace Audorix.KnockTwice.Contracts.V1.Integrations;

/// <summary>Another system's access to the organization's support cases (Phase 85).</summary>
/// <param name="ReadMessages">It may read the messages of cases, not only the cases.</param>
/// <param name="KeyEnding">The key's last four characters.</param>
/// <param name="ExpiresAtUtc">From then on the key is refused; null = never.</param>
public sealed record ServiceAccountResponse(
    Guid Id, string Name, bool ReadMessages, string KeyEnding, DateTimeOffset CreatedAtUtc, DateTimeOffset? ExpiresAtUtc, DateTimeOffset? LastUsedAtUtc);

/// <param name="Key">Shown this once. Sent as <c>Authorization: Bearer</c>.</param>
public sealed record ServiceAccountKeyResponse(ServiceAccountResponse Account, string Key);

/// <param name="ExpiresInDays">1 to 3650; null = never.</param>
public sealed record CreateServiceAccountRequest(string? Name, bool ReadMessages = false, int? ExpiresInDays = null);

public sealed record ReplaceServiceAccountKeyRequest(int? ExpiresInDays = null);

/// <param name="Failures">Failed attempts in a row.</param>
/// <param name="Pending">Deliveries waiting for their first or next attempt.</param>
/// <param name="Failed">Deliveries that were given up.</param>
public sealed record WebhookResponse(
    Guid Id, string Name, string Url, IReadOnlyList<string> Events, bool Active, int Failures, int Pending, int Failed,
    DateTimeOffset? LastDeliveredAtUtc, DateTimeOffset CreatedAtUtc);

/// <param name="Events">At least one of <c>case.created</c>, <c>case.assigned</c>, <c>case.status_changed</c>, <c>case.priority_changed</c>, <c>case.tags_changed</c>, <c>case.message_added</c>.</param>
public sealed record SaveWebhookRequest(string? Name, string? Url, IReadOnlyList<string>? Events, bool? Active = null);

/// <param name="Secret">Shown this once. Deliveries are signed with it (Standard Webhooks).</param>
public sealed record WebhookSecretResponse(Guid Id, string Secret);

/// <param name="State"><c>pending</c>, <c>delivered</c> or <c>failed</c>.</param>
/// <param name="Attempts">Since it was created or last sent again by hand.</param>
/// <param name="Status">The HTTP status of the last answer; null when there was none.</param>
/// <param name="Payload">The JSON body, exactly as sent.</param>
public sealed record WebhookDeliveryResponse(
    Guid Id, Guid EventId, string Type, string State, int Attempts, int? Status, string? Error, string Payload,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? LastAttemptAtUtc, DateTimeOffset? NextAttemptAtUtc);

public sealed record WebhookDeliveriesResponse(IReadOnlyList<WebhookDeliveryResponse> Items, int Total);

public sealed record WebhookReplayResponse(int Count);

// ---- For service accounts ---

public sealed record IntegrationPersonResponse(Guid Id, string Name);

/// <param name="CustomerEmail">Only if the customer left an address for replies.</param>
/// <param name="Test">Started from the installation check of a widget.</param>
public sealed record IntegrationCaseResponse(
    Guid Id, long Number, string Status, string Priority, IReadOnlyList<string> Tags, string? Subject, string? CustomerName, string? CustomerEmail,
    IntegrationPersonResponse? Assignee, Guid? WidgetId, bool Test, DateTimeOffset CreatedAtUtc, DateTimeOffset LastActivityAtUtc, DateTimeOffset? FirstResponseAtUtc);

/// <param name="NextBefore">Pass as <c>before</c> for the next page; null on the last one.</param>
public sealed record IntegrationCasesResponse(IReadOnlyList<IntegrationCaseResponse> Items, long? NextBefore);

public sealed record IntegrationFileResponse(string Name, string ContentType, long Size);

/// <param name="From"><c>customer</c> or <c>team</c>.</param>
/// <param name="Text">Null when the message was deleted.</param>
public sealed record IntegrationMessageResponse(
    Guid Id, long Sequence, string From, string? AuthorName, string? Text, bool Deleted, DateTimeOffset SentAtUtc, DateTimeOffset? EditedAtUtc, IReadOnlyList<IntegrationFileResponse> Files);

public sealed record IntegrationMessagesResponse(IReadOnlyList<IntegrationMessageResponse> Items, long? NextBefore);
