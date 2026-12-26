using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Infrastructure.Drives;

/// <summary>
/// OneDrive for Business and SharePoint through Microsoft Graph (Phase 81), with delegated,
/// read-only permissions: Graph answers with what the signed-in person may see.
/// </summary>
internal sealed class MicrosoftDriveProvider(IHttpClientFactory clients, IOptions<MicrosoftDriveSettings> settings, ILogger<MicrosoftDriveProvider> logger)
    : DriveHttp(clients, HttpClientName, logger), IDriveProvider
{
    public const string HttpClientName = "microsoft-drive";
    private const string Scope = "openid profile offline_access Files.Read.All Sites.Read.All";
    private const string ItemFields = "$select=id,name,size,file,folder,package,remoteItem,webUrl,lastModifiedDateTime,parentReference";

    public string Name => OrganizationDrive.Microsoft;

    protected override string ApiRoot => settings.Value.GraphUrl.TrimEnd('/') + "/v1.0";

    public Uri SignInUrl(DriveRegistration registration, Uri redirectUri, string state, string codeChallenge)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(redirectUri);
        return Address(Login(registration, "authorize"), new()
        {
            ["client_id"] = registration.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri.AbsoluteUri,
            ["response_mode"] = "query",
            ["scope"] = Scope,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        });
    }

    public Task<DriveTokens> RedeemAsync(DriveRegistration registration, Uri redirectUri, string code, string codeVerifier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(redirectUri);
        return TokenAsync(registration, new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri.AbsoluteUri,
            ["code_verifier"] = codeVerifier,
        }, cancellationToken);
    }

    public Task<DriveTokens> RefreshAsync(DriveRegistration registration, string refreshToken, CancellationToken cancellationToken) =>
        TokenAsync(registration, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }, cancellationToken);

    public Task<DrivePage> ListAsync(string accessToken, string? driveId, string? itemId, string? query, string? pageAddress, CancellationToken cancellationToken)
    {
        var drive = driveId is null ? "/me/drive" : $"/drives/{Uri.EscapeDataString(driveId)}";
        var folder = itemId is null ? "/root" : $"/items/{Uri.EscapeDataString(itemId)}";
        var path = query is null ? $"{drive}{folder}/children" : $"{drive}{folder}/search(q='{Quote(query)}')";
        return PageAsync(accessToken, pageAddress ?? $"{ApiRoot}{path}?$top=50&{ItemFields}", Item, cancellationToken);
    }

    public Task<DrivePage> SearchSitesAsync(string accessToken, string query, string? pageAddress, CancellationToken cancellationToken) =>
        PageAsync(accessToken, pageAddress ?? $"{ApiRoot}/sites?search={Uri.EscapeDataString(query)}&$select=id,displayName,name,webUrl",
            s => Text(s, "id") is { } id ? new DriveItem(null, id, "site", Text(s, "displayName") ?? Text(s, "name") ?? id, null, null, null, Text(s, "webUrl")) : null,
            cancellationToken);

    public Task<DrivePage> ListLibrariesAsync(string accessToken, string? siteId, string? pageAddress, CancellationToken cancellationToken) =>
        PageAsync(accessToken, pageAddress ?? $"{ApiRoot}/sites/{Uri.EscapeDataString(siteId ?? throw new DriveException(DriveFailure.NotFound))}/drives?$select=id,name,webUrl",
            d => Text(d, "id") is { } id ? new DriveItem(id, id, "library", Text(d, "name") ?? id, null, null, null, Text(d, "webUrl")) : null, cancellationToken);

    public async Task<DriveItem> GetAsync(string accessToken, string driveId, string itemId, CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(accessToken, $"{ApiRoot}/drives/{Uri.EscapeDataString(driveId)}/items/{Uri.EscapeDataString(itemId)}?{ItemFields}", cancellationToken)
            .ConfigureAwait(false);
        return Item(document.RootElement) ?? throw new DriveException(DriveFailure.NotFound);
    }

    public async Task<(Stream Content, string? Extension)> OpenAsync(string accessToken, string driveId, string itemId, string? contentType, CancellationToken cancellationToken) =>
        (await GetContentAsync(accessToken, $"{ApiRoot}/drives/{Uri.EscapeDataString(driveId)}/items/{Uri.EscapeDataString(itemId)}/content", cancellationToken).ConfigureAwait(false), null);

    protected override DriveFailure Classify(HttpStatusCode status, JsonElement body) => status switch
    {
        HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable => DriveFailure.Busy,
        HttpStatusCode.Unauthorized => DriveFailure.SignIn,
        HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Gone => DriveFailure.NotFound,
        _ => DriveFailure.Unavailable,
    };

    private static string Quote(string query) => Uri.EscapeDataString(query.Replace("'", "''", StringComparison.Ordinal));

    private string Login(DriveRegistration registration, string what) =>
        $"{settings.Value.LoginUrl.TrimEnd('/')}/{Uri.EscapeDataString(registration.TenantId)}/oauth2/v2.0/{what}";

    private async Task<DriveTokens> TokenAsync(DriveRegistration registration, Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        values["scope"] = Scope;
        using var answer = await PostTokenAsync(Login(registration, "token"), registration, values, cancellationToken).ConfigureAwait(false);
        return Tokens(answer.RootElement, Claim(answer.RootElement, "preferred_username") ?? Claim(answer.RootElement, "name"));
    }

    private async Task<DrivePage> PageAsync(string accessToken, string address, Func<JsonElement, DriveItem?> read, CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(accessToken, address, cancellationToken).ConfigureAwait(false);
        var following = Text(document.RootElement, "@odata.nextLink");
        return new DrivePage(Items(document.RootElement, "value", read), following is not null && IsApi(following) ? following : null);
    }

    private static DriveItem? Item(JsonElement item)
    {
        // A shortcut to a shared folder or file: what counts is where it points.
        var source = item.TryGetProperty("remoteItem", out var remote) && remote.ValueKind == JsonValueKind.Object ? remote : item;
        if (Text(source, "id") is not { } id || (Text(item, "name") ?? Text(source, "name")) is not { } name)
        {
            return null;
        }

        var driveId = source.TryGetProperty("parentReference", out var parent) ? Text(parent, "driveId") : null;
        var file = source.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.Object ? f : default;
        return new DriveItem(driveId, id, source.TryGetProperty("folder", out _) ? "folder" : "file", CleanName(name),
            Text(file, "mimeType"), source.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : null,
            Time(Text(source, "lastModifiedDateTime")), Text(source, "webUrl") ?? Text(item, "webUrl"));
    }
}
