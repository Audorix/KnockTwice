using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.Logging;

namespace Audorix.KnockTwice.Infrastructure.Drives;

/// <summary>
/// A Google shared drive that a service account is a member of (Phase 83). The service account sees only
/// the drives it was added to. Files have their own id as name, so people browsing the drive learn nothing.
/// </summary>
internal sealed class GoogleFileStore(IHttpClientFactory clients, TimeProvider time, ILogger<GoogleFileStore> logger) : FileStoreHttp(clients, logger), IFileStoreProvider
{
    private const string Api = "https://www.googleapis.com/drive/v3";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";
    private const string FolderType = "application/vnd.google-apps.folder";

    public string Name => OrganizationDrive.Google;

    public async Task<DriveTokens> SignInAsync(FileStoreAccess access, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        var key = JsonSerializer.Deserialize<GoogleServiceKey>(access.Credential) ?? throw new DriveException(DriveFailure.Registration);
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var unsigned = Encode(new { alg = "RS256", typ = "JWT", kid = key.KeyId }) + "."
            + Encode(new { iss = access.ClientId, scope = "https://www.googleapis.com/auth/drive", aud = TokenUrl, iat = now, exp = now + 3600 });
        using var rsa = RSA.Create();
        rsa.ImportFromPem(key.PrivateKey);
        var assertion = unsigned + "." + Encode(rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        return Token(await JsonAsync(null, HttpMethod.Post, TokenUrl, cancellationToken, () => new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
            ["assertion"] = assertion,
        })).ConfigureAwait(false));
    }

    /// <summary>The address of an open shared drive: <c>https://drive.google.com/drive/folders/{id}</c>. My Drive folders are not found as a shared drive.</summary>
    public async Task<(string DriveId, string Name)?> FindDriveAsync(string accessToken, Uri address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        var id = address.Segments[^1].Trim('/');
        if (!address.IdnHost.Equals("drive.google.com", StringComparison.OrdinalIgnoreCase) || id.Length is < 10 or > 100 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return null;
        }

        var drive = await JsonAsync(accessToken, HttpMethod.Get, $"{Api}/drives/{id}?fields=id,name", cancellationToken).ConfigureAwait(false);
        return (Text(drive, "id"), Text(drive, "name"));
    }

    public async Task<string> CreateFolderAsync(string accessToken, string driveId, string name, CancellationToken cancellationToken) =>
        Text(await JsonAsync(accessToken, HttpMethod.Post, $"{Api}/files?supportsAllDrives=true&fields=id", cancellationToken,
            () => JsonContent.Create(new { name, mimeType = FolderType, parents = new[] { driveId } })).ConfigureAwait(false), "id");

    public Task DeleteFolderAsync(string accessToken, string driveId, string folderId, CancellationToken cancellationToken) => DeleteItemAsync(accessToken, folderId, cancellationToken);

    public async Task<string> NewKeyAsync(string accessToken, CancellationToken cancellationToken)
    {
        var answer = await JsonAsync(accessToken, HttpMethod.Get, $"{Api}/files/generateIds?count=1&space=drive", cancellationToken).ConfigureAwait(false);
        return answer.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() > 0 && ids[0].GetString() is { Length: > 0 and <= 200 } id
            ? id : throw new DriveException(DriveFailure.Unavailable);
    }

    public async Task PutAsync(string accessToken, OrganizationFileStore store, string key, Stream content, long length, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(content);
        // The id was made for this file: "conflict" means an earlier attempt already stored it.
        using var session = await SendAsync(accessToken, HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&supportsAllDrives=true&fields=id", cancellationToken, () =>
        {
            var file = JsonContent.Create(new { id = key, name = key, mimeType = "application/octet-stream", parents = new[] { store.FolderId } });
            file.Headers.Add("X-Upload-Content-Type", "application/octet-stream");
            file.Headers.Add("X-Upload-Content-Length", length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return file;
        }, expected: HttpStatusCode.Conflict).ConfigureAwait(false);
        if (session.StatusCode == HttpStatusCode.Conflict)
        {
            return;
        }

        if (session.Headers.Location is not { IsAbsoluteUri: true } place || !place.AbsoluteUri.StartsWith("https://www.googleapis.com/", StringComparison.Ordinal))
        {
            throw new DriveException(DriveFailure.Unavailable);
        }

        using var _ = await SendAsync(accessToken, HttpMethod.Put, place.AbsoluteUri, cancellationToken, Upload(content, length), content.CanSeek).ConfigureAwait(false);
    }

    public async Task<Stream?> OpenAsync(string accessToken, OrganizationFileStore store, string key, CancellationToken cancellationToken)
    {
        var answer = await SendAsync(accessToken, HttpMethod.Get, $"{File(key)}?alt=media&supportsAllDrives=true", cancellationToken, expected: HttpStatusCode.NotFound).ConfigureAwait(false);
        if (answer.IsSuccessStatusCode)
        {
            return await ContentAsync(answer, cancellationToken).ConfigureAwait(false);
        }

        answer.Dispose();
        return null;
    }

    public Task DeleteAsync(string accessToken, OrganizationFileStore store, string key, CancellationToken cancellationToken) => DeleteItemAsync(accessToken, key, cancellationToken);

    protected override DriveFailure Classify(HttpStatusCode status, string? reason) => (status, reason) switch
    {
        (_, "invalid_grant" or "invalid_client" or "unauthorized_client" or "invalid_scope" or "accessNotConfigured") => DriveFailure.Registration,
        (_, "storageQuotaExceeded" or "teamDriveFileLimitExceeded" or "numChildrenInNonRootLimitExceeded") => DriveFailure.Full,
        (HttpStatusCode.Forbidden, "userRateLimitExceeded" or "rateLimitExceeded" or "dailyLimitExceeded") => DriveFailure.Busy,
        (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, _) => DriveFailure.SignIn,
        (HttpStatusCode.NotFound, _) => DriveFailure.NotFound,
        (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable, _) => DriveFailure.Busy,
        _ => DriveFailure.Unavailable,
    };

    /// <summary>Only a Manager of the shared drive may delete for good; a Content manager can move files to the trash.</summary>
    private async Task DeleteItemAsync(string accessToken, string id, CancellationToken cancellationToken)
    {
        using var forGood = await SendAsync(accessToken, HttpMethod.Delete, $"{File(id)}?supportsAllDrives=true", cancellationToken,
            expected: [HttpStatusCode.NotFound, HttpStatusCode.Forbidden]).ConfigureAwait(false);
        if (forGood.StatusCode == HttpStatusCode.Forbidden)
        {
            using var _ = await SendAsync(accessToken, HttpMethod.Patch, $"{File(id)}?supportsAllDrives=true&fields=id", cancellationToken,
                () => JsonContent.Create(new { trashed = true }), expected: HttpStatusCode.NotFound).ConfigureAwait(false);
        }
    }

    private static string File(string id) => $"{Api}/files/{Uri.EscapeDataString(id)}";

    private static string Encode(object part) => Encode(JsonSerializer.SerializeToUtf8Bytes(part));

    private static string Encode(byte[] part) => System.Buffers.Text.Base64Url.EncodeToString(part);
}
