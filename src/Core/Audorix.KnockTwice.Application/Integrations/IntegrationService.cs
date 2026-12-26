using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Domain.Integrations;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Integrations;

public sealed record WebhookView(Webhook Webhook, WebhookCounts Counts);

/// <summary>
/// Service accounts and webhooks of an organization (Phase 85, ADR-049), set up by its owners and
/// administrators. Keys and secrets are shown once, when they are made.
/// </summary>
public sealed class IntegrationService(
    IIntegrationStore store, OrganizationService organizations, IWebhookSecretProtector secrets, AuditService audit, IOptions<IntegrationSettings> settings, TimeProvider time)
{
    public const string KeyPrefix = "ktsa_";
    public const string SecretPrefix = "whsec_";
    public const int MaxAccounts = 20;
    public const int MaxWebhooks = 10;
    public const int MaxDeliveriesPerPage = 50;

    /// <summary>After a change of the secret, long enough to enter the new one at the receiver.</summary>
    private static readonly TimeSpan PreviousSecretLifetime = TimeSpan.FromDays(1);

    // ---- Service accounts ---

    public async Task<IReadOnlyList<ServiceAccount>> ListAccountsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await store.ListAccountsAsync(organizationId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(ServiceAccount Account, string Key)> CreateAccountAsync(
        Guid userId, Guid organizationId, string? name, bool readMessages, int? expiresInDays, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if ((await store.ListAccountsAsync(organizationId, cancellationToken).ConfigureAwait(false)).Count >= MaxAccounts)
        {
            throw new ConflictException("service_accounts_limit");
        }

        var now = time.GetUtcNow();
        var rights = ServiceAccountRights.ReadCases | (readMessages ? ServiceAccountRights.ReadMessages : 0);
        var account = ServiceAccount.Create(Guid.CreateVersion7(now), organizationId, name!, rights, userId, now);
        var key = NewKey(account, expiresInDays, now);
        store.Add(account);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.ServiceAccountCreated, userId, organizationId, account.Name, cancellationToken).ConfigureAwait(false);
        return (account, key);
    }

    public async Task<(ServiceAccount Account, string Key)> ReplaceKeyAsync(Guid userId, Guid organizationId, Guid accountId, int? expiresInDays, CancellationToken cancellationToken)
    {
        var account = await RequireAccountAsync(userId, organizationId, accountId, cancellationToken).ConfigureAwait(false);
        var key = NewKey(account, expiresInDays, time.GetUtcNow());
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.ServiceAccountKeyReplaced, userId, organizationId, account.Name, cancellationToken).ConfigureAwait(false);
        return (account, key);
    }

    public async Task RemoveAccountAsync(Guid userId, Guid organizationId, Guid accountId, CancellationToken cancellationToken)
    {
        var account = await RequireAccountAsync(userId, organizationId, accountId, cancellationToken).ConfigureAwait(false);
        store.Remove(account);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.ServiceAccountRemoved, userId, organizationId, account.Name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The account a key belongs to; null when it is unknown or has expired.</summary>
    public async Task<ServiceAccount?> AuthenticateAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal) || key.Length > 100
            || await store.FindAccountByKeyAsync(Hash(key), cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return null;
        }

        var now = time.GetUtcNow();
        if (account.IsExpired(now))
        {
            return null;
        }

        var before = (now - TimeSpan.FromMinutes(1)).UtcTicks;
        if (account.LastUsedAtTicks is null || account.LastUsedAtTicks < before)
        {
            await store.TouchAccountAsync(account.Id, now.UtcTicks, before, cancellationToken).ConfigureAwait(false);
        }

        return account;
    }

    // ---- Webhooks ---

    public async Task<IReadOnlyList<WebhookView>> ListWebhooksAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var webhooks = await store.ListWebhooksAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var counts = await store.CountDeliveriesAsync(webhooks.Select(w => w.Id).ToList(), cancellationToken).ConfigureAwait(false);
        return webhooks.Select(w => new WebhookView(w, counts.GetValueOrDefault(w.Id) ?? new WebhookCounts(0, 0, null))).ToList();
    }

    public async Task<(Webhook Webhook, string Secret)> CreateWebhookAsync(
        Guid userId, Guid organizationId, string? name, string? address, IReadOnlyList<string>? events, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if ((await store.ListWebhooksAsync(organizationId, cancellationToken).ConfigureAwait(false)).Count >= MaxWebhooks)
        {
            throw new ConflictException("webhooks_limit");
        }

        var now = time.GetUtcNow();
        var secret = NewSecret();
        var webhook = Webhook.Create(Guid.CreateVersion7(now), organizationId, name!, CheckAddress(address), events, secrets.Protect(secret), userId, now);
        store.Add(webhook);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.WebhookCreated, userId, organizationId, webhook.Name, cancellationToken, webhook.Address).ConfigureAwait(false);
        return (webhook, secret);
    }

    public async Task ChangeWebhookAsync(
        Guid userId, Guid organizationId, Guid webhookId, string? name, string? address, IReadOnlyList<string>? events, bool active, CancellationToken cancellationToken)
    {
        var webhook = await RequireWebhookAsync(userId, organizationId, webhookId, cancellationToken).ConfigureAwait(false);
        webhook.Change(name!, CheckAddress(address), events, active);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.WebhookChanged, userId, organizationId, webhook.Name, cancellationToken, webhook.Address).ConfigureAwait(false);
    }

    /// <summary>Deliveries are signed with both secrets for a day, so that none is refused meanwhile.</summary>
    public async Task<string> ReplaceSecretAsync(Guid userId, Guid organizationId, Guid webhookId, CancellationToken cancellationToken)
    {
        var webhook = await RequireWebhookAsync(userId, organizationId, webhookId, cancellationToken).ConfigureAwait(false);
        var secret = NewSecret();
        webhook.UseSecret(secrets.Protect(secret), time.GetUtcNow() + PreviousSecretLifetime);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.WebhookSecretReplaced, userId, organizationId, webhook.Name, cancellationToken).ConfigureAwait(false);
        return secret;
    }

    public async Task RemoveWebhookAsync(Guid userId, Guid organizationId, Guid webhookId, CancellationToken cancellationToken)
    {
        var webhook = await RequireWebhookAsync(userId, organizationId, webhookId, cancellationToken).ConfigureAwait(false);
        store.Remove(webhook);
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.WebhookRemoved, userId, organizationId, webhook.Name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a test event like any other; the result is in the history.</summary>
    public async Task TestWebhookAsync(Guid userId, Guid organizationId, Guid webhookId, CancellationToken cancellationToken)
    {
        var webhook = await RequireActiveWebhookAsync(userId, organizationId, webhookId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var payload = JsonSerializer.Serialize(new { type = WebhookEvents.Test, timestamp = now, data = new { organizationId } });
        store.Add(WebhookDelivery.Create(webhook.Id, Guid.CreateVersion7(now), WebhookEvents.Test, payload, now, settings.Value.RetryWindow));
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<DeliveryPage> ListDeliveriesAsync(
        Guid userId, Guid organizationId, Guid webhookId, WebhookDeliveryState? state, int skip, int take, CancellationToken cancellationToken)
    {
        await RequireWebhookAsync(userId, organizationId, webhookId, cancellationToken).ConfigureAwait(false);
        if (skip < 0 || take is < 1 or > MaxDeliveriesPerPage)
        {
            throw new RequestValidationException("take", "limit_out_of_range");
        }

        return await store.ListDeliveriesAsync(webhookId, state, skip, take, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends one delivery again, or (without an id) all that were given up. Returns how many.</summary>
    public async Task<int> ReplayAsync(Guid userId, Guid organizationId, Guid webhookId, Guid? deliveryId, CancellationToken cancellationToken)
    {
        var webhook = await RequireActiveWebhookAsync(userId, organizationId, webhookId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        var count = await store.ReplayAsync(webhookId, deliveryId, now.UtcTicks, (now + settings.Value.RetryWindow).UtcTicks, cancellationToken).ConfigureAwait(false);
        if (count == 0 && deliveryId is not null)
        {
            throw new ResourceNotFoundException("webhook_delivery_not_found");
        }

        if (count > 0)
        {
            await RecordAsync(AuditActions.WebhookReplayed, userId, organizationId, webhook.Name, cancellationToken).ConfigureAwait(false);
        }

        return count;
    }

    // ---- Helpers ---

    private string CheckAddress(string? address)
    {
        var text = address?.Trim();
        return text is { Length: > 0 and <= Webhook.AddressMaxLength } && Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && settings.Value.AllowPrivateNetworks))
            && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0
            ? uri.AbsoluteUri.Length <= Webhook.AddressMaxLength ? uri.AbsoluteUri : throw Invalid()
            : throw Invalid();

        static RequestValidationException Invalid() => new("url", "webhook_url_invalid");
    }

    private static string NewKey(ServiceAccount account, int? expiresInDays, DateTimeOffset now)
    {
        if (expiresInDays is < 1 or > 3650)
        {
            throw new RequestValidationException("expiresInDays", "value_invalid");
        }

        var key = KeyPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        account.UseKey(Hash(key), key[^4..], expiresInDays is { } days ? now.AddDays(days) : null);
        return key;
    }

    private static string NewSecret() => SecretPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    private async Task<ServiceAccount> RequireAccountAsync(Guid userId, Guid organizationId, Guid accountId, CancellationToken cancellationToken) =>
        (await ListAccountsAsync(userId, organizationId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(a => a.Id == accountId)
            ?? throw new ResourceNotFoundException("service_account_not_found");

    private async Task<Webhook> RequireWebhookAsync(Guid userId, Guid organizationId, Guid webhookId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return (await store.ListWebhooksAsync(organizationId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(w => w.Id == webhookId)
            ?? throw new ResourceNotFoundException("webhook_not_found");
    }

    private async Task<Webhook> RequireActiveWebhookAsync(Guid userId, Guid organizationId, Guid webhookId, CancellationToken cancellationToken)
    {
        var webhook = await RequireWebhookAsync(userId, organizationId, webhookId, cancellationToken).ConfigureAwait(false);
        return webhook.IsActive ? webhook : throw new ConflictException("webhook_switched_off");
    }

    private async Task RequireManagerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private Task RecordAsync(string action, Guid userId, Guid organizationId, string name, CancellationToken cancellationToken, string? address = null)
    {
        var details = new Dictionary<string, object?> { ["name"] = name };
        if (address is not null)
        {
            details["host"] = new Uri(address).Host; // The rest of the address may contain a token.
        }

        return audit.RecordAsync(action, userId, "organization", organizationId.ToString(), details, cancellationToken: cancellationToken);
    }
}
