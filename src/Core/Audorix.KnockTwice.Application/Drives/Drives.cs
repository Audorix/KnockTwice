using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Application.Drives;

/// <summary>Where Microsoft answers; other addresses are for national clouds and tests. Bound from <c>Drives:Microsoft</c>.</summary>
public sealed class MicrosoftDriveSettings
{
    public const string SectionName = "Drives:Microsoft";

    public string LoginUrl { get; set; } = "https://login.microsoftonline.com";

    public string GraphUrl { get; set; } = "https://graph.microsoft.com";

    public IReadOnlyList<string> Validate() =>
        new[] { (nameof(LoginUrl), LoginUrl), (nameof(GraphUrl), GraphUrl) }
            .Where(u => !Uri.TryCreate(u.Item2, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.PathAndQuery != "/")
            .Select(u => $"Drives:Microsoft:{u.Item1} must be an https address without a path.").ToList();
}

/// <summary>The registration with its secret in the clear, only in memory.</summary>
public sealed record DriveRegistration(string TenantId, string ClientId, string ClientSecret);

public sealed record DriveTokens(string AccessToken, TimeSpan Lifetime, string? RefreshToken, string? Account);

/// <param name="Kind"><c>file</c>, <c>folder</c>, <c>library</c> or <c>site</c>.</param>
public sealed record DriveItem(string? DriveId, string Id, string Kind, string Name, string? ContentType, long? Size, DateTimeOffset? ModifiedAtUtc, string? Url);

/// <param name="Next">Opaque position of the next page; null on the last one.</param>
public sealed record DrivePage(IReadOnlyList<DriveItem> Items, string? Next);

/// <summary>Why the provider refused.</summary>
public enum DriveFailure
{
    /// <summary>The person's sign-in is no longer valid.</summary>
    SignIn = 1,

    /// <summary>The app registration (client id, secret, redirect address) is not accepted.</summary>
    Registration = 2,

    /// <summary>It does not exist, or the person may not see it.</summary>
    NotFound = 3,
    Busy = 4,
    Unavailable = 5,

    /// <summary>The person did not allow reading the drive.</summary>
    NotGranted = 6,

    /// <summary>An account from outside the company.</summary>
    WrongAccount = 7,

    /// <summary>The storage has no room left.</summary>
    Full = 8,

    /// <summary>The provider does not hand out the content: its owner forbids it, or this kind cannot be downloaded.</summary>
    NotDownloadable = 9,
}

public sealed class DriveException(DriveFailure failure, Exception? inner = null) : Exception(failure.ToString(), inner)
{
    public DriveFailure Failure { get; } = failure;
}

/// <summary>A company drive, always asked as one person with their own rights. Read-only.</summary>
public interface IDriveProvider
{
    string Name { get; }

    Uri SignInUrl(DriveRegistration registration, Uri redirectUri, string state, string codeChallenge);

    Task<DriveTokens> RedeemAsync(DriveRegistration registration, Uri redirectUri, string code, string codeVerifier, CancellationToken cancellationToken);

    Task<DriveTokens> RefreshAsync(DriveRegistration registration, string refreshToken, CancellationToken cancellationToken);

    /// <summary>A folder, or search results below a drive. Without a drive: the person's own OneDrive.</summary>
    Task<DrivePage> ListAsync(string accessToken, string? driveId, string? itemId, string? query, string? pageAddress, CancellationToken cancellationToken);

    Task<DrivePage> SearchSitesAsync(string accessToken, string query, string? pageAddress, CancellationToken cancellationToken);

    /// <summary>The libraries of a site; Google's shared drives without one.</summary>
    Task<DrivePage> ListLibrariesAsync(string accessToken, string? siteId, string? pageAddress, CancellationToken cancellationToken);

    Task<DriveItem> GetAsync(string accessToken, string driveId, string itemId, CancellationToken cancellationToken);

    /// <summary>The content (Phase 84), and the extension its name needs when the provider converts it, as for Google's own documents.</summary>
    Task<(Stream Content, string? Extension)> OpenAsync(string accessToken, string driveId, string itemId, string? contentType, CancellationToken cancellationToken);
}

public interface IDriveSecretProtector
{
    string Protect(string value);

    /// <summary>Null when it was protected with keys this installation no longer has.</summary>
    string? Unprotect(string value);
}

public interface IDriveStore
{
    void Add(OrganizationDrive drive);

    void Add(DriveConnection connection);

    /// <summary>Tracked.</summary>
    Task<OrganizationDrive?> FindDriveAsync(Guid organizationId, string provider, CancellationToken cancellationToken);

    /// <summary>Tracked.</summary>
    Task<DriveConnection?> FindConnectionAsync(Guid organizationId, Guid userId, string provider, CancellationToken cancellationToken);

    /// <summary>Stores a renewed refresh token, unless the person disconnected or connected again meanwhile. Empty = connect again.</summary>
    Task RenewAsync(DriveConnection connection, string protectedRefreshToken, CancellationToken cancellationToken);

    Task RemoveDriveAsync(Guid organizationId, string provider, CancellationToken cancellationToken);

    /// <summary>Of one person, or of everyone when <paramref name="userId"/> is null.</summary>
    Task RemoveConnectionsAsync(Guid organizationId, Guid? userId, string provider, CancellationToken cancellationToken);

    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Access tokens live in memory only, for a little less than the provider allows.</summary>
public sealed class DriveTokenCache(TimeProvider time)
{
    private readonly ConcurrentDictionary<Guid, (string Token, DateTimeOffset Until)> _tokens = new();

    public string? Find(Guid stamp) => _tokens.TryGetValue(stamp, out var t) && t.Until > time.GetUtcNow() ? t.Token : null;

    public void Set(Guid stamp, DriveTokens tokens)
    {
        var now = time.GetUtcNow();
        foreach (var old in _tokens.Where(t => t.Value.Until <= now))
        {
            _tokens.TryRemove(old.Key, out _);
        }

        _tokens[stamp] = (tokens.AccessToken, now + tokens.Lifetime - TimeSpan.FromMinutes(5));
    }

    public void Remove(Guid stamp) => _tokens.TryRemove(stamp, out _);
}

/// <summary>What waits in the person's browser (protected, HttpOnly) while they sign in at the provider.</summary>
public sealed record DriveSignIn(string Provider, Guid OrganizationId, Guid UserId, string State, string Verifier, DateTimeOffset ExpiresAtUtc);

public sealed record DriveStatus(string Provider, bool Available, bool Connected, string? Account);

public sealed record DocumentReference(string Provider, string DriveId, string ItemId);

/// <summary>
/// Company drives (Phases 81 and 82, ADR-045): the organization's app registration, each member's own
/// connection, and reading lists and names as that member. Files pass through this server only when
/// someone saves a copy in a conversation (Phase 84).
/// </summary>
public sealed class DriveService(
    IDriveStore store,
    IEnumerable<IDriveProvider> providers,
    IDriveSecretProtector secrets,
    DriveTokenCache tokens,
    OrganizationService organizations,
    AuditService audit,
    TimeProvider time)
{
    private static readonly TimeSpan SignInLifetime = TimeSpan.FromMinutes(15);

    // ---- The organization's app registration --------------------------------------------------

    public async Task<OrganizationDrive?> GetSettingsAsync(Guid userId, Guid organizationId, string provider, CancellationToken cancellationToken)
    {
        Find(provider);
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        return await store.FindDriveAsync(organizationId, provider, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OrganizationDrive> SetSettingsAsync(
        Guid userId, Guid organizationId, string provider, string? tenantId, string? clientId, string? clientSecret, CancellationToken cancellationToken)
    {
        Find(provider);
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var secret = clientSecret?.Trim();
        if (secret?.Length > 1024)
        {
            throw new RequestValidationException("clientSecret", "drive_secret_required");
        }

        var drive = await store.FindDriveAsync(organizationId, provider, cancellationToken).ConfigureAwait(false);
        if (drive is null)
        {
            drive = OrganizationDrive.Create(organizationId, provider);
            store.Add(drive);
        }

        var changed = drive.Configure(tenantId, clientId, string.IsNullOrEmpty(secret) ? null : secrets.Protect(secret));
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }

        if (changed)
        {
            await store.RemoveConnectionsAsync(organizationId, null, provider, cancellationToken).ConfigureAwait(false);
        }

        await RecordAsync(AuditActions.DriveConfigured, userId, organizationId, provider, cancellationToken).ConfigureAwait(false);
        return drive;
    }

    /// <summary>Also forgets everyone's connection. Links in messages stay.</summary>
    public async Task RemoveSettingsAsync(Guid userId, Guid organizationId, string provider, CancellationToken cancellationToken)
    {
        Find(provider);
        await RequireManagerAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await store.RemoveDriveAsync(organizationId, provider, cancellationToken).ConfigureAwait(false);
        await store.RemoveConnectionsAsync(organizationId, null, provider, cancellationToken).ConfigureAwait(false);
        await RecordAsync(AuditActions.DriveRemoved, userId, organizationId, provider, cancellationToken).ConfigureAwait(false);
    }

    // ---- A member's own connection ------------------------------------------------------------

    /// <summary>Every drive this installation knows, whether the organization uses it and whether the person is connected.</summary>
    public async Task<IReadOnlyList<DriveStatus>> GetStatusAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var all = new List<DriveStatus>();
        foreach (var provider in providers.Select(p => p.Name))
        {
            var available = await store.FindDriveAsync(organizationId, provider, cancellationToken).ConfigureAwait(false) is not null;
            var connection = available ? await store.FindConnectionAsync(organizationId, userId, provider, cancellationToken).ConfigureAwait(false) : null;
            all.Add(new DriveStatus(provider, available, connection is { IsUsable: true }, connection?.Account));
        }

        return all;
    }

    /// <summary>Where to send the person's browser, and what it has to bring back.</summary>
    public async Task<(Uri Url, DriveSignIn SignIn)> BeginSignInAsync(Guid userId, Guid organizationId, string provider, Uri redirectUri, CancellationToken cancellationToken)
    {
        var registration = await RequireRegistrationAsync(userId, organizationId, provider, cancellationToken).ConfigureAwait(false);
        var signIn = new DriveSignIn(provider, organizationId, userId, Random(), Random(), time.GetUtcNow() + SignInLifetime);
        var challenge = Encode(SHA256.HashData(Encoding.ASCII.GetBytes(signIn.Verifier)));
        return (Find(provider).SignInUrl(registration, redirectUri, signIn.State, challenge), signIn);
    }

    /// <summary>Accepts only what this person's own browser started, so that nobody connects a foreign account for someone else.</summary>
    public async Task CompleteSignInAsync(Guid userId, string provider, DriveSignIn? signIn, string? state, string? code, Uri redirectUri, CancellationToken cancellationToken)
    {
        if (signIn is null || signIn.Provider != provider || signIn.UserId != userId || signIn.ExpiresAtUtc < time.GetUtcNow() || string.IsNullOrEmpty(code)
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(signIn.State), Encoding.UTF8.GetBytes(state ?? string.Empty)))
        {
            throw new RequestValidationException("state", "drive_connect_failed");
        }

        var registration = await RequireRegistrationAsync(userId, signIn.OrganizationId, provider, cancellationToken).ConfigureAwait(false);
        DriveTokens granted;
        try
        {
            granted = await Find(provider).RedeemAsync(registration, redirectUri, code, signIn.Verifier, cancellationToken).ConfigureAwait(false);
        }
        catch (DriveException ex)
        {
            throw Translate(ex, "drive_connect_failed");
        }

        if (string.IsNullOrEmpty(granted.RefreshToken))
        {
            throw new ConflictException("drive_connect_failed");
        }

        var connection = await store.FindConnectionAsync(signIn.OrganizationId, userId, provider, cancellationToken).ConfigureAwait(false);
        if (connection is null)
        {
            connection = DriveConnection.Create(signIn.OrganizationId, userId, provider);
            store.Add(connection);
        }

        tokens.Remove(connection.Stamp);
        connection.Connect(granted.Account ?? string.Empty, secrets.Protect(granted.RefreshToken), time.GetUtcNow());
        if (!await store.TrySaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException("conflict");
        }

        tokens.Set(connection.Stamp, granted);
    }

    public async Task DisconnectAsync(Guid userId, Guid organizationId, string provider, CancellationToken cancellationToken)
    {
        await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        if (await store.FindConnectionAsync(organizationId, userId, provider, cancellationToken).ConfigureAwait(false) is { } connection)
        {
            tokens.Remove(connection.Stamp);
            await store.RemoveConnectionsAsync(organizationId, userId, provider, cancellationToken).ConfigureAwait(false);
        }
    }

    // ---- Choosing files -----------------------------------------------------------------------

    public Task<DrivePage> ListAsync(Guid userId, Guid organizationId, string provider, string? driveId, string? itemId, string? query, string? cursor, CancellationToken cancellationToken) =>
        PageAsync(userId, organizationId, provider, cursor, (drive, token, next) =>
            drive.ListAsync(token, CheckId(driveId), CheckId(itemId), CheckQuery(query), next, cancellationToken), cancellationToken);

    public Task<DrivePage> SearchSitesAsync(Guid userId, Guid organizationId, string provider, string? query, string? cursor, CancellationToken cancellationToken) =>
        PageAsync(userId, organizationId, provider, cursor, (drive, token, next) =>
            drive.SearchSitesAsync(token, CheckQuery(query) ?? throw new RequestValidationException("query", "drive_query_required"), next, cancellationToken), cancellationToken);

    public Task<DrivePage> ListLibrariesAsync(Guid userId, Guid organizationId, string provider, string? siteId, string? cursor, CancellationToken cancellationToken) =>
        PageAsync(userId, organizationId, provider, cursor, (drive, token, next) =>
            drive.ListLibrariesAsync(token, CheckId(siteId), next, cancellationToken), cancellationToken);

    /// <summary>
    /// Reads name and address of the chosen files at the source, as the sender. What the sender's app
    /// says about them is not used, so a message cannot show an invented name or lead elsewhere.
    /// </summary>
    public async Task<IReadOnlyList<LinkedDocument>> ResolveAsync(
        Guid userId, Guid? organizationId, IReadOnlyList<DocumentReference> references, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(references);
        if (organizationId is not { } organization)
        {
            throw new RequestValidationException("documents", "documents_unavailable");
        }

        if (references.Count > LinkedDocument.MaxPerMessage)
        {
            throw new RequestValidationException("documents", "too_many_documents");
        }

        var documents = new List<LinkedDocument>();
        foreach (var reference in references.Distinct())
        {
            if (CheckId(reference.DriveId) is not { } driveId || CheckId(reference.ItemId) is not { } itemId)
            {
                throw new ResourceNotFoundException("drive_item_not_found");
            }

            var item = await AskAsync(userId, organization, reference.Provider, (drive, token) => drive.GetAsync(token, driveId, itemId, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (item.Kind != "file" || !Uri.TryCreate(item.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            {
                throw new RequestValidationException("documents", "document_not_linkable");
            }

            documents.Add(new LinkedDocument(reference.Provider, driveId, itemId, item.Name, item.ContentType, item.Size, url.AbsoluteUri));
        }

        return documents;
    }

    /// <summary>Phase 84: the content of a linked document, as this person may read it now.</summary>
    public async Task<(string FileName, Stream Content)> OpenAsync(Guid userId, Guid organizationId, LinkedDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var (content, extension) = await AskAsync(userId, organizationId, document.Provider,
            (drive, token) => drive.OpenAsync(token, document.DriveId, document.ItemId, document.ContentType, cancellationToken), cancellationToken).ConfigureAwait(false);
        return (extension is null || document.Name.EndsWith("." + extension, StringComparison.OrdinalIgnoreCase) ? document.Name : $"{document.Name}.{extension}", content);
    }

    private async Task<DrivePage> PageAsync(
        Guid userId, Guid organizationId, string provider, string? cursor, Func<IDriveProvider, string, string?, Task<DrivePage>> ask, CancellationToken cancellationToken)
    {
        // The provider's next page is an address: it leaves this server only protected, and only for this person.
        var owner = $"{provider}{organizationId:N}{userId:N}|";
        string? next = null;
        if (!string.IsNullOrEmpty(cursor))
        {
            next = secrets.Unprotect(cursor) is { } address && address.StartsWith(owner, StringComparison.Ordinal)
                ? address[owner.Length..]
                : throw new RequestValidationException("cursor", "cursor_invalid");
        }

        var page = await AskAsync(userId, organizationId, provider, (drive, token) => ask(drive, token, next), cancellationToken).ConfigureAwait(false);
        return page with { Next = page.Next is null ? null : secrets.Protect(owner + page.Next) };
    }

    /// <summary>Asks with a valid access token. A refused one is renewed once.</summary>
    private async Task<T> AskAsync<T>(Guid userId, Guid organizationId, string provider, Func<IDriveProvider, string, Task<T>> ask, CancellationToken cancellationToken)
    {
        var registration = await RequireRegistrationAsync(userId, organizationId, provider, cancellationToken).ConfigureAwait(false);
        var connection = await store.FindConnectionAsync(organizationId, userId, provider, cancellationToken).ConfigureAwait(false);
        if (connection is not { IsUsable: true })
        {
            throw new ConflictException("drive_not_connected");
        }

        try
        {
            if (tokens.Find(connection.Stamp) is { } known)
            {
                try
                {
                    return await ask(Find(provider), known).ConfigureAwait(false);
                }
                catch (DriveException ex) when (ex.Failure == DriveFailure.SignIn)
                {
                    tokens.Remove(connection.Stamp);
                }
            }

            var refreshToken = secrets.Unprotect(connection.ProtectedRefreshToken) ?? throw new DriveException(DriveFailure.SignIn);
            var renewed = await Find(provider).RefreshAsync(registration, refreshToken, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(renewed.RefreshToken))
            {
                await store.RenewAsync(connection, secrets.Protect(renewed.RefreshToken), cancellationToken).ConfigureAwait(false);
            }

            tokens.Set(connection.Stamp, renewed);
            return await ask(Find(provider), renewed.AccessToken).ConfigureAwait(false);
        }
        catch (DriveException ex)
        {
            if (ex.Failure == DriveFailure.SignIn)
            {
                tokens.Remove(connection.Stamp);
                await store.RenewAsync(connection, string.Empty, cancellationToken).ConfigureAwait(false);
            }

            throw Translate(ex, "drive_not_connected");
        }
    }

    private static ApplicationRuleException Translate(DriveException ex, string signInCode) => ex.Failure switch
    {
        DriveFailure.SignIn => new ConflictException(signInCode),
        DriveFailure.NotGranted => new ConflictException("drive_connect_declined"),
        DriveFailure.WrongAccount => new ConflictException("drive_account_not_allowed"),
        DriveFailure.Registration => new ConflictException("drive_setup_invalid"),
        DriveFailure.NotFound => new ResourceNotFoundException("drive_item_not_found"),
        DriveFailure.Busy => new DependencyUnavailableException("drive_busy"),
        DriveFailure.NotDownloadable => new ConflictException("document_not_downloadable"),
        _ => new DependencyUnavailableException("drive_unavailable"),
    };

    private async Task<DriveRegistration> RequireRegistrationAsync(Guid userId, Guid organizationId, string provider, CancellationToken cancellationToken)
    {
        await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        var drive = await store.FindDriveAsync(organizationId, provider, cancellationToken).ConfigureAwait(false)
            ?? throw new ConflictException("drive_not_configured");
        return new DriveRegistration(drive.TenantId, drive.ClientId, secrets.Unprotect(drive.ProtectedClientSecret) ?? throw new ConflictException("drive_setup_invalid"));
    }

    private IDriveProvider Find(string provider) =>
        providers.FirstOrDefault(p => p.Name == provider) ?? throw new ResourceNotFoundException("drive_provider_not_found");

    private async Task RequireManagerAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var (_, membership) = await organizations.RequireMembershipAsync(userId, organizationId, cancellationToken).ConfigureAwait(false);
        await organizations.RequirePermissionAsync(userId, organizationId, membership, "organization.manage", OrganizationPermission.Manage, cancellationToken).ConfigureAwait(false);
    }

    private Task RecordAsync(string action, Guid userId, Guid organizationId, string provider, CancellationToken cancellationToken) =>
        audit.RecordAsync(action, userId, "organization", organizationId.ToString(), new Dictionary<string, object?> { ["provider"] = provider },
            cancellationToken: cancellationToken);

    /// <summary>Ids come from the provider through the browser: only their own characters, nothing that changes a path.</summary>
    private static string? CheckId(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        return id.Length <= 400 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '!' or '-' or '_' or '.' or ',') && id.Any(char.IsAsciiLetterOrDigit)
            ? id
            : throw new ResourceNotFoundException("drive_item_not_found");
    }

    private static string? CheckQuery(string? query)
    {
        var text = query?.Trim();
        return string.IsNullOrEmpty(text) ? null
            : text.Length <= 200 && !text.Any(char.IsControl) ? text
            : throw new RequestValidationException("query", "drive_query_invalid");
    }

    private static string Random() => Encode(RandomNumberGenerator.GetBytes(32));

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
