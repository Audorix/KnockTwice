using System.Globalization;
using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.Logging;

namespace Audorix.KnockTwice.Infrastructure.Drives;

/// <summary>
/// My Drive and shared drives of a Google Workspace through the Drive API (Phase 82), read-only and as
/// the signed-in person. Listing shared drives needs <c>drive.readonly</c>; the metadata scope is not accepted there.
/// </summary>
internal sealed class GoogleDriveProvider(IHttpClientFactory clients, ILogger<GoogleDriveProvider> logger) : DriveHttp(clients, HttpClientName, logger), IDriveProvider
{
    public const string HttpClientName = "google-drive";

    /// <summary>Google gives files outside shared drives no drive id; messages and the dialog use this one.</summary>
    public const string MyDrive = "my-drive";

    /// <summary>The folder behind a shortcut can be in any drive: looked up when it is opened.</summary>
    private const string BehindShortcut = "shortcut";

    private const string DriveScope = "https://www.googleapis.com/auth/drive.readonly";
    private const string FolderType = "application/vnd.google-apps.folder";
    private const string ShortcutType = "application/vnd.google-apps.shortcut";
    private const string ItemFields = "id,name,mimeType,size,modifiedTime,webViewLink,driveId,trashed,shortcutDetails(targetId,targetMimeType)";

    public string Name => OrganizationDrive.Google;

    protected override string ApiRoot => "https://www.googleapis.com/drive/v3";

    public Uri SignInUrl(DriveRegistration registration, Uri redirectUri, string state, string codeChallenge)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(redirectUri);
        return Address("https://accounts.google.com/o/oauth2/v2/auth", new()
        {
            ["client_id"] = registration.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri.AbsoluteUri,
            ["scope"] = "openid email " + DriveScope,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["access_type"] = "offline",
            // Google sends a refresh token only with a new consent.
            ["prompt"] = "consent select_account",
            // Helps to choose the right account; RedeemAsync checks it.
            ["hd"] = registration.TenantId,
        });
    }

    public async Task<DriveTokens> RedeemAsync(DriveRegistration registration, Uri redirectUri, string code, string codeVerifier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(redirectUri);
        using var answer = await TokenAsync(registration, new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri.AbsoluteUri,
            ["code_verifier"] = codeVerifier,
        }, cancellationToken).ConfigureAwait(false);

        // Only accounts of the company: the claim is missing for private Google accounts.
        if (!string.Equals(Claim(answer.RootElement, "hd"), registration.TenantId, StringComparison.OrdinalIgnoreCase))
        {
            throw new DriveException(DriveFailure.WrongAccount);
        }

        // People can untick the permission on Google's page.
        if (Text(answer.RootElement, "scope")?.Split(' ').Contains(DriveScope) != true)
        {
            throw new DriveException(DriveFailure.NotGranted);
        }

        return Tokens(answer.RootElement, Claim(answer.RootElement, "email"));
    }

    public async Task<DriveTokens> RefreshAsync(DriveRegistration registration, string refreshToken, CancellationToken cancellationToken)
    {
        using var answer = await TokenAsync(registration, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }, cancellationToken).ConfigureAwait(false);
        return Tokens(answer.RootElement, null);
    }

    public async Task<DrivePage> ListAsync(string accessToken, string? driveId, string? itemId, string? query, string? pageAddress, CancellationToken cancellationToken)
    {
        if (pageAddress is null)
        {
            if (driveId == BehindShortcut)
            {
                using var folder = await GetJsonAsync(accessToken, FileAddress(itemId ?? string.Empty, "driveId"), cancellationToken).ConfigureAwait(false);
                driveId = Text(folder.RootElement, "driveId");
            }

            var shared = driveId is null or MyDrive ? null : driveId;
            var values = new Dictionary<string, string>
            {
                // Search covers the whole drive. A shared drive's own id is its top folder.
                ["q"] = (query is null ? $"'{Quote(itemId ?? shared ?? "root")}' in parents" : $"name contains '{Quote(query)}'") + " and trashed = false",
                ["orderBy"] = "folder,name_natural",
                ["pageSize"] = "50",
                ["fields"] = $"nextPageToken,files({ItemFields})",
                ["supportsAllDrives"] = "true",
                ["includeItemsFromAllDrives"] = "true",
                ["corpora"] = shared is null ? "user" : "drive",
            };
            if (shared is not null)
            {
                values["driveId"] = shared;
            }

            pageAddress = Address(ApiRoot + "/files", values).AbsoluteUri;
        }

        return await PageAsync(accessToken, pageAddress, "files", Item, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Google has no sites: the shared drives are the libraries.</summary>
    public Task<DrivePage> SearchSitesAsync(string accessToken, string query, string? pageAddress, CancellationToken cancellationToken) =>
        throw new DriveException(DriveFailure.NotFound);

    public Task<DrivePage> ListLibrariesAsync(string accessToken, string? siteId, string? pageAddress, CancellationToken cancellationToken) =>
        PageAsync(accessToken, pageAddress ?? Address(ApiRoot + "/drives", new() { ["pageSize"] = "100", ["fields"] = "nextPageToken,drives(id,name)" }).AbsoluteUri, "drives",
            d => Text(d, "id") is { } id ? new DriveItem(id, id, "library", CleanName(Text(d, "name") ?? id), null, null, null, null) : null, cancellationToken);

    public async Task<DriveItem> GetAsync(string accessToken, string driveId, string itemId, CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(accessToken, FileAddress(itemId, ItemFields), cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;

        // The dialog offers what a shortcut points to, never the shortcut.
        return Text(root, "mimeType") != ShortcutType && Item(root) is { } item ? item : throw new DriveException(DriveFailure.NotFound);
    }

    /// <summary>Google's own documents have no file: they are exported as Office files (at most 10 MB, says Google).</summary>
    public async Task<(Stream Content, string? Extension)> OpenAsync(string accessToken, string driveId, string itemId, string? contentType, CancellationToken cancellationToken)
    {
        var file = $"{ApiRoot}/files/{Uri.EscapeDataString(itemId)}";
        if (contentType?.StartsWith("application/vnd.google-apps.", StringComparison.Ordinal) != true)
        {
            return (await GetContentAsync(accessToken, Address(file, new() { ["alt"] = "media", ["supportsAllDrives"] = "true" }).AbsoluteUri, cancellationToken).ConfigureAwait(false), null);
        }

        var extension = contentType["application/vnd.google-apps.".Length..] switch
        {
            "document" => "docx",
            "spreadsheet" => "xlsx",
            "presentation" => "pptx",
            "drawing" => "pdf",
            _ => throw new DriveException(DriveFailure.NotDownloadable),
        };
        var address = Address(file + "/export", new() { ["mimeType"] = Application.Attachments.FileTypes.Known[extension].ContentType }).AbsoluteUri;
        return (await GetContentAsync(accessToken, address, cancellationToken).ConfigureAwait(false), extension);
    }

    protected override DriveFailure Classify(HttpStatusCode status, JsonElement body)
    {
        var reason = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
            && error.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array
            ? errors.EnumerateArray().Select(e => Text(e, "reason")).FirstOrDefault(r => r is not null)
            : null;
        return (status, reason) switch
        {
            (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable, _) => DriveFailure.Busy,
            (HttpStatusCode.Forbidden, "userRateLimitExceeded" or "rateLimitExceeded" or "dailyLimitExceeded") => DriveFailure.Busy,
            (HttpStatusCode.Forbidden, "accessNotConfigured" or "domainPolicy") => DriveFailure.Registration, // the Drive API is not switched on, or not allowed
            (HttpStatusCode.Forbidden, "cannotDownloadFile" or "cannotDownloadAbusiveFile" or "exportSizeLimitExceeded" or "fileNotDownloadable" or "fileNotExportable") => DriveFailure.NotDownloadable,
            (HttpStatusCode.Forbidden, "insufficientPermissions") => DriveFailure.SignIn,
            (HttpStatusCode.Unauthorized, _) => DriveFailure.SignIn,
            (HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest, _) => DriveFailure.NotFound,
            _ => DriveFailure.Unavailable,
        };
    }

    private string FileAddress(string id, string fields) =>
        Address($"{ApiRoot}/files/{Uri.EscapeDataString(id)}", new() { ["fields"] = fields, ["supportsAllDrives"] = "true" }).AbsoluteUri;

    private static string Quote(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    private Task<JsonDocument> TokenAsync(DriveRegistration registration, Dictionary<string, string> values, CancellationToken cancellationToken) =>
        PostTokenAsync("https://oauth2.googleapis.com/token", registration, values, cancellationToken);

    private async Task<DrivePage> PageAsync(string accessToken, string address, string list, Func<JsonElement, DriveItem?> read, CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(accessToken, address, cancellationToken).ConfigureAwait(false);
        var items = Items(document.RootElement, list, read);
        if (Text(document.RootElement, "nextPageToken") is not { } token)
        {
            return new DrivePage(items, null);
        }

        // The same question again, with the position.
        var first = address.Split("&pageToken=", 2)[0];
        return new DrivePage(items, $"{first}&pageToken={Uri.EscapeDataString(token)}");
    }

    private static DriveItem? Item(JsonElement item)
    {
        if (Text(item, "id") is not { } id || Text(item, "name") is not { } name || (item.TryGetProperty("trashed", out var trashed) && trashed.ValueKind == JsonValueKind.True))
        {
            return null;
        }

        var type = Text(item, "mimeType");
        var driveId = Text(item, "driveId") ?? MyDrive;
        if (type == ShortcutType)
        {
            if (!item.TryGetProperty("shortcutDetails", out var target) || Text(target, "targetId") is not { } targetId)
            {
                return null;
            }

            (id, type, driveId) = (targetId, Text(target, "targetMimeType"), BehindShortcut);
        }

        return new DriveItem(driveId, id, type == FolderType ? "folder" : "file", CleanName(name), type,
            long.TryParse(Text(item, "size"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : null,
            Time(Text(item, "modifiedTime")), Text(item, "webViewLink"));
    }
}
