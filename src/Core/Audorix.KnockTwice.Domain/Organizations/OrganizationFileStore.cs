using System.Buffers.Text;

namespace Audorix.KnockTwice.Domain.Organizations;

/// <summary>
/// A SharePoint library or Google shared drive that keeps an organization's new documents (Phase 83,
/// ADR-047). The app signs in as itself, so files stay reachable whoever set it up. A store that is no
/// longer used for new files stays as long as files are in it. The credential is protected at rest.
/// </summary>
public sealed class OrganizationFileStore
{
    /// <summary>What attachments in such a store have as their storage provider, before the store's id.</summary>
    public const string StoragePrefix = "drive:";

    public const int NameMaxLength = 200;
    public const int AddressMaxLength = 1000;

    private OrganizationFileStore(Guid id, Guid organizationId, string provider)
    {
        Id = id;
        OrganizationId = organizationId;
        Provider = provider;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary><see cref="OrganizationDrive.Microsoft"/> or <see cref="OrganizationDrive.Google"/>.</summary>
    public string Provider { get; private set; }

    /// <summary>The Microsoft tenant; empty for Google.</summary>
    public string TenantId { get; private set; } = string.Empty;

    /// <summary>The app registration, or the email address of the service account.</summary>
    public string ClientId { get; private set; } = string.Empty;

    /// <summary>The client secret, or the service account's private key with its id.</summary>
    public string ProtectedCredential { get; private set; } = string.Empty;

    /// <summary>Changes with the credential, so that an access token of an earlier one is not used any more.</summary>
    public Guid Stamp { get; private set; }

    public string DriveId { get; private set; } = string.Empty;

    /// <summary>The app's own folder in the drive.</summary>
    public string FolderId { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Address { get; private set; } = string.Empty;

    /// <summary>New documents go here. At most one store of an organization is active.</summary>
    public bool IsActive { get; private set; }

    public string StorageProvider => StoragePrefix + Base64Url.EncodeToString(Id.ToByteArray());

    public string FolderName => $"KnockTwice-{Id:N}";

    public static OrganizationFileStore Create(Guid id, Guid organizationId, string provider) => new(Require.Id(id), Require.Id(organizationId), provider);

    public static bool IsCompanyStorage(string? storageProvider) => storageProvider?.StartsWith(StoragePrefix, StringComparison.Ordinal) == true;

    public static Guid? IdOf(string? storageProvider) =>
        IsCompanyStorage(storageProvider) && storageProvider!.Length == StoragePrefix.Length + 22 && Base64Url.IsValid(storageProvider.AsSpan(StoragePrefix.Length))
            ? new Guid(Base64Url.DecodeFromChars(storageProvider.AsSpan(StoragePrefix.Length)))
            : null;

    public void UseCredential(string? tenantId, string? clientId, string protectedCredential)
    {
        var tenant = tenantId?.Trim().ToLowerInvariant() ?? string.Empty;
        var client = clientId?.Trim().ToLowerInvariant() ?? string.Empty;
        if (Provider == OrganizationDrive.Microsoft)
        {
            OrganizationDrive.RequireTenant(Provider, tenant);
            if (!Guid.TryParseExact(client, "D", out _))
            {
                throw new DomainRuleException("drive_client_invalid", "The client id must be the id of the app registration.");
            }
        }

        (TenantId, ClientId, ProtectedCredential, Stamp) = (tenant, client, protectedCredential, Guid.NewGuid());
    }

    public void Place(string driveId, string name, string address) =>
        (DriveId, Name, Address) = (driveId, name.Length > NameMaxLength ? name[..NameMaxLength] : name, address);

    public void UseFolder(string folderId) => FolderId = folderId;

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;
}
