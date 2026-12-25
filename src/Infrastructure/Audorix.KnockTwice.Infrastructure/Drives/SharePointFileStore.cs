using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Infrastructure.Drives;

/// <summary>
/// A SharePoint library through Microsoft Graph with the app's own permission, meant for
/// <c>Sites.Selected</c> on one site (Phase 83). Files have random names without an extension, so
/// SharePoint does not treat them as Office documents and people browsing the library learn nothing.
/// </summary>
internal sealed class SharePointFileStore(IHttpClientFactory clients, IOptions<MicrosoftDriveSettings> settings, ILogger<SharePointFileStore> logger)
    : FileStoreHttp(clients, logger), IFileStoreProvider
{
    public string Name => OrganizationDrive.Microsoft;

    private string Api => settings.Value.GraphUrl.TrimEnd('/') + "/v1.0";

    public async Task<DriveTokens> SignInAsync(FileStoreAccess access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var address = $"{settings.Value.LoginUrl.TrimEnd('/')}/{Uri.EscapeDataString(access.TenantId)}/oauth2/v2.0/token";
        return Token(await JsonAsync(null, HttpMethod.Post, address, cancellationToken, () => new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = access.ClientId,
            ["client_secret"] = access.Credential,
            ["scope"] = settings.Value.GraphUrl.TrimEnd('/') + "/.default",
        })).ConfigureAwait(false));
    }

    /// <summary>
    /// People copy the address while the library is open: <c>https://contoso.sharepoint.com/sites/Team/Shared Documents/Forms/AllItems.aspx</c>.
    /// Only Graph is asked, never the address itself.
    /// </summary>
    public async Task<(string DriveId, string Name)?> FindDriveAsync(string accessToken, Uri address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        var parts = address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        var site = parts is [var kind, var name, ..] && kind.ToLowerInvariant() is "sites" or "teams" && parts.Count > 1
            ? $"{address.IdnHost}:/{Uri.EscapeDataString(parts[0])}/{Uri.EscapeDataString(parts[1])}" : address.IdnHost;
        var siteId = Text(await JsonAsync(accessToken, HttpMethod.Get, $"{Api}/sites/{site}?$select=id", cancellationToken).ConfigureAwait(false), "id");
        var wanted = "/" + string.Join('/', parts) + "/";
        (string Id, string Name, int Length)? best = null;
        var page = $"{Api}/sites/{Uri.EscapeDataString(siteId)}/drives?$select=id,name,webUrl";
        for (var i = 0; i < 10; i++)
        {
            var answer = await JsonAsync(accessToken, HttpMethod.Get, page, cancellationToken).ConfigureAwait(false);
            foreach (var drive in answer.GetProperty("value").EnumerateArray())
            {
                var path = Uri.TryCreate(Text(drive, "webUrl"), UriKind.Absolute, out var url) ? Uri.UnescapeDataString(url.AbsolutePath).TrimEnd('/') + "/" : null;
                if (path is not null && path.Length > (best?.Length ?? 0) && wanted.StartsWith(path, StringComparison.OrdinalIgnoreCase))
                {
                    best = (Text(drive, "id"), Text(drive, "name"), path.Length);
                }
            }

            if (!answer.TryGetProperty("@odata.nextLink", out var following) || following.GetString() is not { } next || !next.StartsWith(Api + "/", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            page = next;
        }

        return best is { } found ? (found.Id, found.Name) : null;
    }

    public async Task<string> CreateFolderAsync(string accessToken, string driveId, string name, CancellationToken cancellationToken) =>
        Text(await JsonAsync(accessToken, HttpMethod.Post, $"{Drive(driveId)}/root/children", cancellationToken,
            () => JsonContent.Create(new Dictionary<string, object> { ["name"] = name, ["folder"] = new { }, ["@microsoft.graph.conflictBehavior"] = "rename" })).ConfigureAwait(false), "id");

    public Task DeleteFolderAsync(string accessToken, string driveId, string folderId, CancellationToken cancellationToken) =>
        DeleteItemAsync(accessToken, driveId, folderId, cancellationToken);

    public Task<string> NewKeyAsync(string accessToken, CancellationToken cancellationToken) =>
        Task.FromResult(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)));

    public async Task PutAsync(string accessToken, OrganizationFileStore store, string key, Stream content, long length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var _ = await SendAsync(accessToken, HttpMethod.Put, File(store, key) + ":/content", cancellationToken, Upload(content, length), content.CanSeek).ConfigureAwait(false);
    }

    public async Task<Stream?> OpenAsync(string accessToken, OrganizationFileStore store, string key, CancellationToken cancellationToken)
    {
        var answer = await SendAsync(accessToken, HttpMethod.Get, File(store, key) + ":/content", cancellationToken, expected: [HttpStatusCode.Found, HttpStatusCode.NotFound]).ConfigureAwait(false);
        if (answer.IsSuccessStatusCode)
        {
            return await ContentAsync(answer, cancellationToken).ConfigureAwait(false);
        }

        using (answer)
        {
            if (answer.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            // A short-lived address that needs no token, so the token is not sent there.
            var place = answer.Headers.Location;
            if (place is not { IsAbsoluteUri: true } || place.Scheme != Uri.UriSchemeHttps)
            {
                throw new DriveException(DriveFailure.Unavailable);
            }

            return await ContentAsync(await SendAsync(null, HttpMethod.Get, place.AbsoluteUri, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task DeleteAsync(string accessToken, OrganizationFileStore store, string key, CancellationToken cancellationToken)
    {
        string id;
        try
        {
            id = Text(await JsonAsync(accessToken, HttpMethod.Get, File(store, key) + "?$select=id", cancellationToken).ConfigureAwait(false), "id");
        }
        catch (DriveException ex) when (ex.Failure == DriveFailure.NotFound)
        {
            return;
        }

        await DeleteItemAsync(accessToken, store.DriveId, id, cancellationToken).ConfigureAwait(false);
    }

    protected override DriveFailure Classify(HttpStatusCode status, string? reason) => (status, reason) switch
    {
        (_, "invalid_client" or "unauthorized_client" or "invalid_request" or "invalid_scope" or "invalid_grant") => DriveFailure.Registration,
        (HttpStatusCode.InsufficientStorage, _) or (_, "quotaLimitReached") => DriveFailure.Full,
        (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, _) => DriveFailure.SignIn,
        (HttpStatusCode.NotFound, _) => DriveFailure.NotFound,
        (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.Locked, _) => DriveFailure.Busy,
        _ => DriveFailure.Unavailable,
    };

    /// <summary>For good where Graph allows it, else to the recycle bin.</summary>
    private async Task DeleteItemAsync(string accessToken, string driveId, string itemId, CancellationToken cancellationToken)
    {
        var item = $"{Drive(driveId)}/items/{Uri.EscapeDataString(itemId)}";
        using var forGood = await SendAsync(accessToken, HttpMethod.Post, item + "/permanentDelete", cancellationToken,
            expected: [HttpStatusCode.NotFound, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.MethodNotAllowed, HttpStatusCode.NotImplemented]).ConfigureAwait(false);
        if (!forGood.IsSuccessStatusCode)
        {
            using var _ = await SendAsync(accessToken, HttpMethod.Delete, item, cancellationToken, expected: [HttpStatusCode.NotFound]).ConfigureAwait(false);
        }
    }

    private string Drive(string driveId) => $"{Api}/drives/{Uri.EscapeDataString(driveId)}";

    private string File(OrganizationFileStore store, string key) => $"{Drive(store.DriveId)}/items/{Uri.EscapeDataString(store.FolderId)}:/{Uri.EscapeDataString(key)}";
}
