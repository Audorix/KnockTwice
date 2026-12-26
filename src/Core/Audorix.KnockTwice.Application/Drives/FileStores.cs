using System.Security.Cryptography;
using System.Text.Json;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Drives;

/// <summary>How the app signs in as itself. <paramref name="Credential"/> is the readable secret.</summary>
public sealed record FileStoreAccess(string TenantId, string ClientId, string Credential);

/// <summary>A service account key: what is needed from the JSON file Google hands out.</summary>
public sealed record GoogleServiceKey(string KeyId, string PrivateKey);

/// <summary>Keeps files in one SharePoint library or Google shared drive as the app itself (Phase 83). Failures are <see cref="DriveException"/>.</summary>
public interface IFileStoreProvider
{
    string Name { get; }

    Task<DriveTokens> SignInAsync(FileStoreAccess access, CancellationToken cancellationToken);

    /// <summary>The library or shared drive behind the address people copy from their browser; null when the address has another form.</summary>
    Task<(string DriveId, string Name)?> FindDriveAsync(string accessToken, Uri address, CancellationToken cancellationToken);

    Task<string> CreateFolderAsync(string accessToken, string driveId, string name, CancellationToken cancellationToken);

    /// <summary>Deletes the folder with everything in it. A missing one is fine.</summary>
    Task DeleteFolderAsync(string accessToken, string driveId, string folderId, CancellationToken cancellationToken);

    /// <summary>The key of a file that is about to be stored; storing it twice under the same key leaves one file.</summary>
    Task<string> NewKeyAsync(string accessToken, CancellationToken cancellationToken);

    Task PutAsync(string accessToken, OrganizationFileStore store, string key, Stream content, long length, CancellationToken cancellationToken);

    /// <summary>Null when it does not exist.</summary>
    Task<Stream?> OpenAsync(string accessToken, OrganizationFileStore store, string key, CancellationToken cancellationToken);

    /// <summary>A missing file is fine.</summary>
    Task DeleteAsync(string accessToken, OrganizationFileStore store, string key, CancellationToken cancellationToken);
}

/// <param name="Files">Files whose content is still there, also those kept for the restore window.</param>
public sealed record FileStoreView(OrganizationFileStore Store, long Files, long Bytes);

public interface IFileStoreStore
{
    void Add(OrganizationFileStore store);

    /// <summary>Not tracked.</summary>
    Task<OrganizationFileStore?> FindAsync(Guid storeId, CancellationToken cancellationToken);

    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<OrganizationFileStore>> ListAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>The storage provider for new documents of a conversation; null = the installation's own storage.</summary>
    Task<string?> FindActiveAsync(Guid conversationId, CancellationToken cancellationToken);

    Task<(long Files, long Bytes)> CountFilesAsync(string storageProvider, CancellationToken cancellationToken);

    void Remove(OrganizationFileStore store);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Works with a store as the app: signs in, keeps the token in memory and renews a refused one once.</summary>
public sealed class FileStoreClient(IEnumerable<IFileStoreProvider> providers, IDriveSecretProtector secrets, DriveTokenCache tokens)
{
    public IFileStoreProvider? Find(string? provider) => providers.FirstOrDefault(p => p.Name == provider);

    public async Task<T> UseAsync<T>(OrganizationFileStore store, Func<IFileStoreProvider, string, Task<T>> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(action);
        var provider = Find(store.Provider) ?? throw new DriveException(DriveFailure.Registration);
        if (tokens.Find(store.Stamp) is { } known)
        {
            try
            {
                return await action(provider, known).ConfigureAwait(false);
            }
            catch (DriveException ex) when (ex.Failure == DriveFailure.SignIn)
            {
                tokens.Remove(store.Stamp);
            }
        }

        var credential = secrets.Unprotect(store.ProtectedCredential) ?? throw new DriveException(DriveFailure.Registration);
        var token = await provider.SignInAsync(new FileStoreAccess(store.TenantId, store.ClientId, credential), cancellationToken).ConfigureAwait(false);
        tokens.Set(store.Stamp, token);
        return await action(provider, token.AccessToken).ConfigureAwait(false);
    }

    public Task UseAsync(OrganizationFileStore store, Func<IFileStoreProvider, string, Task> action, CancellationToken cancellationToken) =>
        UseAsync(store, async (provider, token) =>
        {
            await action(provider, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
}

/// <summary>
/// Where an organization keeps new documents (Phase 83, ADR-047), chosen by its owners and
/// administrators. Conversation access still decides who can open a file here; the drive's own
/// permissions decide who can open it there.
/// </summary>
public sealed class FileStoreService(
    IFileStoreStore stores,
    IFileMoveStore moves,
    FileStoreClient client,
    IDriveSecretProtector secrets,
    OrganizationService organizations,
    AuditService audit)
{
    public async Task<IReadOnlyList<FileStoreView>> ListAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var views = new List<FileStoreView>();
        foreach (var store in await stores.ListAsync(organizationId, cancellationToken).ConfigureAwait(false))
        {
            var (files, bytes) = await stores.CountFilesAsync(store.StorageProvider, cancellationToken).ConfigureAwait(false);
            views.Add(new FileStoreView(store, files, bytes));
        }

        return views.OrderByDescending(v => v.Store.IsActive).ThenBy(v => v.Store.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Uses a library or shared drive for new documents, after storing, reading and deleting a test
    /// file in it. Naming one that is already known renews its credential. Files stay where they are.
    /// </summary>
    public async Task SetAsync(
        Guid userId, Guid organizationId, string? provider, string? address, string? tenantId, string? clientId, string? credential, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (client.Find(provider) is null)
        {
            throw new ResourceNotFoundException("drive_provider_not_found");
        }

        var text = address?.Trim();
        if (text is not { Length: > 0 and <= OrganizationFileStore.AddressMaxLength } || !Uri.TryCreate(text, UriKind.Absolute, out var place) || place.Scheme != Uri.UriSchemeHttps)
        {
            throw new RequestValidationException("address", "file_store_address_invalid");
        }

        var secret = credential?.Trim();
        if (secret?.Length > 8192)
        {
            throw new RequestValidationException("credential", "file_store_key_invalid");
        }

        var known = await stores.ListAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var store = OrganizationFileStore.Create(Guid.NewGuid(), organizationId, provider!);
        if (!string.IsNullOrEmpty(secret))
        {
            if (provider == OrganizationDrive.Google)
            {
                (clientId, secret) = ReadServiceKey(secret);
            }

            store.UseCredential(tenantId, clientId, secrets.Protect(secret));
        }
        else
        {
            // The saved credential, for the same app only.
            var tenant = tenantId?.Trim().ToLowerInvariant() ?? string.Empty;
            var app = clientId?.Trim().ToLowerInvariant() ?? string.Empty;
            var saved = known.Where(s => s.Provider == provider && (provider == OrganizationDrive.Google || (s.TenantId == tenant && s.ClientId == app)))
                .OrderByDescending(s => s.IsActive).FirstOrDefault()
                ?? throw new RequestValidationException("credential", "drive_secret_required");
            store.UseCredential(saved.TenantId, saved.ClientId, saved.ProtectedCredential);
        }

        var renewing = false;
        try
        {
            var (driveId, name) = await client.UseAsync(store, (drive, token) => drive.FindDriveAsync(token, place, cancellationToken), cancellationToken).ConfigureAwait(false)
                ?? throw new RequestValidationException("address", "file_store_address_invalid");
            if (known.FirstOrDefault(s => s.Provider == provider && s.DriveId == driveId) is { } existing)
            {
                renewing = existing.IsActive;
                existing.UseCredential(store.TenantId, store.ClientId, store.ProtectedCredential);
                store = existing;
            }

            if (!renewing)
            {
                await RequireNoMoveAsync(organizationId, cancellationToken).ConfigureAwait(false);
            }

            store.Place(driveId, name, text);
            await CheckAsync(store, cancellationToken).ConfigureAwait(false);
        }
        catch (DriveException ex)
        {
            throw ex.Failure switch
            {
                DriveFailure.Registration => new ConflictException("drive_setup_invalid"),
                DriveFailure.NotFound => new ConflictException("file_store_not_found"),
                DriveFailure.SignIn => new ConflictException("file_store_access_denied"),
                DriveFailure.Full => new ConflictException("company_storage_full"),
                DriveFailure.Busy => new DependencyUnavailableException("drive_busy"),
                _ => new DependencyUnavailableException("drive_unavailable"),
            };
        }

        foreach (var other in known)
        {
            other.Deactivate();
        }

        store.Activate();
        if (!known.Contains(store))
        {
            stores.Add(store);
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.FileStoreChosen, userId, store, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>New documents go to the installation's storage again. The store is forgotten once no files are in it.</summary>
    public async Task StopAsync(Guid userId, Guid organizationId, Guid storeId, CancellationToken cancellationToken)
    {
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var store = (await stores.ListAsync(organizationId, cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.Id == storeId)
            ?? throw new ResourceNotFoundException("file_store_unknown");
        await RequireNoMoveAsync(organizationId, cancellationToken).ConfigureAwait(false);
        var again = !store.IsActive;
        store.Deactivate();
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        if ((await stores.CountFilesAsync(store.StorageProvider, cancellationToken).ConfigureAwait(false)).Files == 0)
        {
            if (await TryRemoveFolderAsync(store, cancellationToken).ConfigureAwait(false)
                || !await moves.HasRemovalsAsync(store.StorageProvider, cancellationToken).ConfigureAwait(false))
            {
                stores.Remove(store);
                await SaveAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (again)
            {
                // Phase 84: originals of moved documents are still there, and deleting them needs the credential.
                throw new Attachments.StorageUnavailableException("The company drive refused to delete the folder.", null) { Code = "company_storage_unavailable" };
            }
        }

        await RecordAsync(AuditActions.FileStoreStopped, userId, store, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The organization is being deleted: its files on its own drives go too. A drive that refuses does
    /// not hold up the deletion; what is left there belongs to the company. Returns how many drives refused.
    /// </summary>
    public async Task<int> RemoveForOrganizationAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var refused = 0;
        foreach (var store in await stores.ListAsync(organizationId, cancellationToken).ConfigureAwait(false))
        {
            refused += await TryRemoveFolderAsync(store, cancellationToken).ConfigureAwait(false) ? 0 : 1;
        }

        return refused;
    }

    private async Task<bool> TryRemoveFolderAsync(OrganizationFileStore store, CancellationToken cancellationToken)
    {
        try
        {
            await client.UseAsync(store, (drive, token) => drive.DeleteFolderAsync(token, store.DriveId, store.FolderId, cancellationToken), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DriveException)
        {
            return false;
        }
    }

    /// <summary>Creates the folder if needed, then stores, reads and deletes a test file.</summary>
    private async Task CheckAsync(OrganizationFileStore store, CancellationToken cancellationToken)
    {
        if (store.FolderId.Length > 0)
        {
            try
            {
                await ProbeAsync(store, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (DriveException ex) when (ex.Failure == DriveFailure.NotFound)
            {
                // Someone removed the folder at the provider: start a new one.
            }
        }

        store.UseFolder(await client.UseAsync(store, (drive, token) => drive.CreateFolderAsync(token, store.DriveId, store.FolderName, cancellationToken), cancellationToken).ConfigureAwait(false));
        await ProbeAsync(store, cancellationToken).ConfigureAwait(false);
    }

    private async Task ProbeAsync(OrganizationFileStore store, CancellationToken cancellationToken)
    {
        var probe = RandomNumberGenerator.GetBytes(32);
        var key = await client.UseAsync(store, (drive, token) => drive.NewKeyAsync(token, cancellationToken), cancellationToken).ConfigureAwait(false);
        await client.UseAsync(store, (drive, token) => drive.PutAsync(token, store, key, new MemoryStream(probe, writable: false), probe.Length, cancellationToken), cancellationToken).ConfigureAwait(false);
        var read = new MemoryStream();
        var stream = await client.UseAsync(store, (drive, token) => drive.OpenAsync(token, store, key, cancellationToken), cancellationToken).ConfigureAwait(false)
            ?? throw new DriveException(DriveFailure.Unavailable);
        await using (stream.ConfigureAwait(false))
        {
            await stream.CopyToAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await client.UseAsync(store, (drive, token) => drive.DeleteAsync(token, store, key, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!read.ToArray().AsSpan().SequenceEqual(probe))
        {
            throw new DriveException(DriveFailure.Unavailable);
        }
    }

    /// <summary>Keeps only what signing in needs, and refuses a key that cannot sign.</summary>
    private static (string Email, string Credential) ReadServiceKey(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            string Read(string name) => root.GetProperty(name).GetString() is { Length: > 0 } value ? value : throw new FormatException();
            var (type, email, key) = (Read("type"), Read("client_email"), new GoogleServiceKey(Read("private_key_id"), Read("private_key")));
            using var rsa = RSA.Create();
            rsa.ImportFromPem(key.PrivateKey);
            return type == "service_account" && email.Length <= OrganizationDrive.ClientIdMaxLength && email.EndsWith(".gserviceaccount.com", StringComparison.Ordinal)
                ? (email, JsonSerializer.Serialize(key))
                : throw new FormatException();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or CryptographicException)
        {
            throw new RequestValidationException("credential", "file_store_key_invalid");
        }
    }

    /// <summary>Phase 84: where documents go does not change while existing ones are on their way there.</summary>
    private async Task RequireNoMoveAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await moves.FindAsync(organizationId, cancellationToken).ConfigureAwait(false) is { State: FileMoveState.Running })
        {
            throw new ConflictException("file_move_running");
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await stores.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }
    }

    private async Task RequireManagerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }

    private Task RecordAsync(string action, Guid userId, OrganizationFileStore store, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, userId, "organization", store.OrganizationId.ToString(),
            new Dictionary<string, object?> { ["provider"] = store.Provider, ["name"] = store.Name }, cancellationToken: cancellationToken);
}
