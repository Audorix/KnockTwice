using System.Text.RegularExpressions;

namespace Audorix.KnockTwice.Domain.Organizations;

/// <summary>
/// The app registration an organization uses to reach its company drive (Phase 81, ADR-045). The
/// client secret is protected at rest and never returned.
/// </summary>
public sealed partial class OrganizationDrive
{
    public const string Microsoft = "microsoft";

    private OrganizationDrive(Guid organizationId, string provider)
    {
        OrganizationId = organizationId;
        Provider = provider;
    }

    public Guid OrganizationId { get; private set; }

    public string Provider { get; private set; }

    /// <summary>The Microsoft Entra tenant: its id or a domain name.</summary>
    public string TenantId { get; private set; } = string.Empty;

    public string ClientId { get; private set; } = string.Empty;

    public string ProtectedClientSecret { get; private set; } = string.Empty;

    public static OrganizationDrive Create(Guid organizationId, string provider) => new(Require.Id(organizationId), provider);

    /// <summary>
    /// Changes the registration. A secret belongs to one app, so another tenant or app needs a new one.
    /// Returns true when the tenant or app changed: connections made with the old one are useless.
    /// </summary>
    public bool Configure(string? tenantId, string? clientId, string? protectedClientSecret)
    {
        var tenant = tenantId?.Trim().ToLowerInvariant() ?? string.Empty;
        var client = clientId?.Trim().ToLowerInvariant() ?? string.Empty;

        // Not "common" or "organizations": only accounts of the company's own tenant may connect.
        if (!Guid.TryParseExact(tenant, "D", out _) && (tenant.Length > 253 || !Domain().IsMatch(tenant)))
        {
            throw new DomainRuleException("drive_tenant_invalid", "The tenant must be its id or a domain name.");
        }

        if (!Guid.TryParseExact(client, "D", out _))
        {
            throw new DomainRuleException("drive_client_invalid", "The client id must be the id of the app registration.");
        }

        var changed = tenant != TenantId || client != ClientId;
        if (string.IsNullOrEmpty(protectedClientSecret) && (changed || ProtectedClientSecret.Length == 0))
        {
            throw new DomainRuleException("drive_secret_required", "The client secret is required.");
        }

        TenantId = tenant;
        ClientId = client;
        ProtectedClientSecret = string.IsNullOrEmpty(protectedClientSecret) ? ProtectedClientSecret : protectedClientSecret;
        return changed;
    }

    [GeneratedRegex(@"^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Domain();
}

/// <summary>One person's own sign-in to the organization's drive (Phase 81). The refresh token is protected at rest.</summary>
public sealed class DriveConnection
{
    private DriveConnection(Guid organizationId, Guid userId, string provider)
    {
        OrganizationId = organizationId;
        UserId = userId;
        Provider = provider;
    }

    public Guid OrganizationId { get; private set; }

    public Guid UserId { get; private set; }

    public string Provider { get; private set; }

    /// <summary>Changes with every sign-in, so that an access token of an earlier one is not used any more.</summary>
    public Guid Stamp { get; private set; }

    /// <summary>The account name at the provider, shown to its owner only.</summary>
    public string Account { get; private set; } = string.Empty;

    /// <summary>Empty when the provider refused it: the person has to connect again.</summary>
    public string ProtectedRefreshToken { get; private set; } = string.Empty;

    public long ConnectedTicks { get; private set; }

    public bool IsUsable => ProtectedRefreshToken.Length > 0;

    public static DriveConnection Create(Guid organizationId, Guid userId, string provider) => new(Require.Id(organizationId), Require.Id(userId), provider);

    public void Connect(string account, string protectedRefreshToken, DateTimeOffset nowUtc)
    {
        Stamp = Guid.NewGuid();
        Account = account.Length > 256 ? account[..256] : account;
        ProtectedRefreshToken = protectedRefreshToken;
        ConnectedTicks = nowUtc.UtcTicks;
    }
}
