using System.Net;
using System.Net.Http.Headers;
using System.Text;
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
internal sealed class MicrosoftDriveProvider(IHttpClientFactory clients, IOptions<MicrosoftDriveSettings> settings, ILogger<MicrosoftDriveProvider> logger) : IDriveProvider
{
    public const string HttpClientName = "microsoft-drive";
    private const string Scope = "openid profile offline_access Files.Read.All Sites.Read.All";
    private const string ItemFields = "$select=id,name,size,file,folder,package,remoteItem,webUrl,lastModifiedDateTime,parentReference";
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    public string Name => OrganizationDrive.Microsoft;

    private string Graph => settings.Value.GraphUrl.TrimEnd('/') + "/v1.0";

    public Uri SignInUrl(DriveRegistration registration, Uri redirectUri, string state, string codeChallenge)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(redirectUri);
        var values = new Dictionary<string, string>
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
        };
        return new Uri(Login(registration, "authorize") + "?" + string.Join('&', values.Select(v => $"{v.Key}={Uri.EscapeDataString(v.Value)}")));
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

    public async Task<DrivePage> ListAsync(string accessToken, string? driveId, string? itemId, string? query, string? pageAddress, CancellationToken cancellationToken)
    {
        var drive = driveId is null ? "/me/drive" : $"/drives/{Uri.EscapeDataString(driveId)}";
        var folder = itemId is null ? "/root" : $"/items/{Uri.EscapeDataString(itemId)}";
        var path = query is null ? $"{drive}{folder}/children" : $"{drive}{folder}/search(q='{Quote(query)}')";
        return await PageAsync(accessToken, pageAddress ?? $"{Graph}{path}?$top=50&{ItemFields}", Item, cancellationToken).ConfigureAwait(false);
    }

    public Task<DrivePage> SearchSitesAsync(string accessToken, string query, string? pageAddress, CancellationToken cancellationToken) =>
        PageAsync(accessToken, pageAddress ?? $"{Graph}/sites?search={Uri.EscapeDataString(query)}&$select=id,displayName,name,webUrl",
            s => Text(s, "id") is { } id ? new DriveItem(null, id, "site", Text(s, "displayName") ?? Text(s, "name") ?? id, null, null, null, Text(s, "webUrl")) : null,
            cancellationToken);

    public Task<DrivePage> ListLibrariesAsync(string accessToken, string siteId, string? pageAddress, CancellationToken cancellationToken) =>
        PageAsync(accessToken, pageAddress ?? $"{Graph}/sites/{Uri.EscapeDataString(siteId)}/drives?$select=id,name,webUrl",
            d => Text(d, "id") is { } id ? new DriveItem(id, id, "library", Text(d, "name") ?? id, null, null, null, Text(d, "webUrl")) : null, cancellationToken);

    public async Task<DriveItem> GetAsync(string accessToken, string driveId, string itemId, CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(accessToken, $"{Graph}/drives/{Uri.EscapeDataString(driveId)}/items/{Uri.EscapeDataString(itemId)}?{ItemFields}", cancellationToken)
            .ConfigureAwait(false);
        return Item(document.RootElement) ?? throw new DriveException(DriveFailure.NotFound);
    }

    private static string Quote(string query) => Uri.EscapeDataString(query.Replace("'", "''", StringComparison.Ordinal));

    private string Login(DriveRegistration registration, string what) =>
        $"{settings.Value.LoginUrl.TrimEnd('/')}/{Uri.EscapeDataString(registration.TenantId)}/oauth2/v2.0/{what}";

    private async Task<DriveTokens> TokenAsync(DriveRegistration registration, Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        values["client_id"] = registration.ClientId;
        values["client_secret"] = registration.ClientSecret;
        values["scope"] = Scope;
        using var request = new HttpRequestMessage(HttpMethod.Post, Login(registration, "token")) { Content = new FormUrlEncodedContent(values) };
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        using var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        var root = document?.RootElement ?? default;
        if (response.IsSuccessStatusCode && Text(root, "access_token") is { } accessToken)
        {
            var seconds = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            return new DriveTokens(accessToken, TimeSpan.FromSeconds(seconds), Text(root, "refresh_token"), Account(Text(root, "id_token")));
        }

        // The description can hold the account name: only the code is logged.
        var error = Text(root, "error");
        logger.LogWarning("Microsoft refused a token request ({Status}, {Error}).", (int)response.StatusCode, error is { Length: <= 60 } ? error : "unknown");
        throw new DriveException(error switch
        {
            "invalid_grant" or "interaction_required" or "consent_required" or "login_required" => DriveFailure.SignIn,
            "invalid_client" or "unauthorized_client" or "invalid_request" or "invalid_scope" => DriveFailure.Registration,
            _ => response.StatusCode == HttpStatusCode.TooManyRequests ? DriveFailure.Busy : DriveFailure.Unavailable,
        });
    }

    private async Task<DrivePage> PageAsync(string accessToken, string address, Func<JsonElement, DriveItem?> read, CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(accessToken, address, cancellationToken).ConfigureAwait(false);
        var items = document.RootElement.TryGetProperty("value", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(read).OfType<DriveItem>().ToList()
            : [];
        var next = Text(document.RootElement, "@odata.nextLink");
        return new DrivePage(items, next is not null && IsGraph(next) ? next : null);
    }

    private bool IsGraph(string address) => address.StartsWith(Graph + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The token goes to Graph only, whatever the address says.</summary>
    private async Task<JsonDocument> GetJsonAsync(string accessToken, string address, CancellationToken cancellationToken)
    {
        if (!IsGraph(address))
        {
            throw new DriveException(DriveFailure.NotFound);
        }

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return await ReadAsync(response, cancellationToken).ConfigureAwait(false) ?? throw new DriveException(DriveFailure.Unavailable);
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                // Graph says how long to wait. A person is waiting too: only for a moment.
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
                if (attempt == 1 && wait <= LongestWait)
                {
                    await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                throw new DriveException(DriveFailure.Busy);
            }

            throw new DriveException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => DriveFailure.SignIn,
                HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Gone => DriveFailure.NotFound,
                _ => DriveFailure.Unavailable,
            });
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new DriveException(DriveFailure.Unavailable, ex);
        }
    }

    private static async Task<JsonDocument?> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var content = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var _ = content.ConfigureAwait(false);
            var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken).ConfigureAwait(false);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document : null;
        }
        catch (JsonException)
        {
            return null;
        }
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
        var cleaned = new string(name.Where(c => !char.IsControl(c)).ToArray());
        return new DriveItem(driveId, id, source.TryGetProperty("folder", out _) ? "folder" : "file", cleaned.Length > 400 ? cleaned[..400] : cleaned,
            Text(file, "mimeType"), source.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : null,
            Text(source, "lastModifiedDateTime") is { } at && DateTimeOffset.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, out var modified) ? modified : null,
            Text(source, "webUrl") ?? Text(item, "webUrl"));
    }

    /// <summary>For display only. The id token came straight from the token endpoint over TLS, so its signature adds nothing here.</summary>
    private static string? Account(string? idToken)
    {
        try
        {
            var part = idToken?.Split('.') is { Length: 3 } parts ? parts[1].Replace('-', '+').Replace('_', '/') : null;
            if (part is null)
            {
                return null;
            }

            using var claims = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '='))));
            return Text(claims.RootElement, "preferred_username") ?? Text(claims.RootElement, "name");
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text : null;
}
