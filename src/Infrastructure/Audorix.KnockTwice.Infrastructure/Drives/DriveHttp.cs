using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Drives;
using Microsoft.Extensions.Logging;

namespace Audorix.KnockTwice.Infrastructure.Drives;

/// <summary>What the company drives have in common: tokens for a code or a refresh token, and reading JSON as a person (Phase 82).</summary>
internal abstract class DriveHttp(IHttpClientFactory clients, string clientName, ILogger logger)
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    /// <summary>Every address the access token may be sent to starts with this.</summary>
    protected abstract string ApiRoot { get; }

    protected abstract DriveFailure Classify(HttpStatusCode status, JsonElement body);

    protected static Uri Address(string address, Dictionary<string, string> query) =>
        new(address + "?" + string.Join('&', query.Select(v => $"{v.Key}={Uri.EscapeDataString(v.Value)}")));

    /// <summary>The caller disposes the answer.</summary>
    protected async Task<JsonDocument> PostTokenAsync(string address, DriveRegistration registration, Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        values["client_id"] = registration.ClientId;
        values["client_secret"] = registration.ClientSecret;
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new FormUrlEncodedContent(values) };
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        var root = document?.RootElement ?? default;
        if (response.IsSuccessStatusCode && Text(root, "access_token") is not null)
        {
            return document!;
        }

        // The description can hold the account name: only the code is logged.
        var error = Text(root, "error");
        document?.Dispose();
        logger.LogWarning("{Client}: token request refused ({Status}, {Error}).", clientName, (int)response.StatusCode, error is { Length: <= 60 } ? error : "unknown");
        throw new DriveException(error switch
        {
            "invalid_grant" or "interaction_required" or "consent_required" or "login_required" => DriveFailure.SignIn,
            "invalid_client" or "unauthorized_client" or "invalid_request" or "invalid_scope" or "deleted_client" or "org_internal"
                or "redirect_uri_mismatch" or "admin_policy_enforced" => DriveFailure.Registration,
            _ => response.StatusCode == HttpStatusCode.TooManyRequests ? DriveFailure.Busy : DriveFailure.Unavailable,
        });
    }

    protected static DriveTokens Tokens(JsonElement root, string? account) => new(
        Text(root, "access_token")!,
        TimeSpan.FromSeconds(root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600),
        Text(root, "refresh_token"),
        account);

    protected bool IsApi(string address) => address.StartsWith(ApiRoot + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The token goes to the provider's API only, whatever the address says.</summary>
    protected async Task<JsonDocument> GetJsonAsync(string accessToken, string address, CancellationToken cancellationToken)
    {
        if (!IsApi(address))
        {
            throw new DriveException(DriveFailure.NotFound);
        }

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
            var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return document ?? throw new DriveException(DriveFailure.Unavailable);
            }

            var failure = Classify(response.StatusCode, document?.RootElement ?? default);
            document?.Dispose();

            // The provider can say how long to wait. A person is waiting too: only for a moment.
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1);
            if (failure != DriveFailure.Busy || attempt > 1 || wait > LongestWait)
            {
                throw new DriveException(failure);
            }

            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The content behind an API address (Phase 84). A redirect leads to a short-lived address that
    /// needs no token, so the token is not sent there. Closing the content closes the answer.
    /// </summary>
    protected async Task<Stream> GetContentAsync(string accessToken, string address, CancellationToken cancellationToken)
    {
        if (!IsApi(address))
        {
            throw new DriveException(DriveFailure.NotFound);
        }

        var response = await AskAsync(address, accessToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Found && response.Headers.Location is { IsAbsoluteUri: true } place && place.Scheme == Uri.UriSchemeHttps)
        {
            response.Dispose();
            response = await AskAsync(place.AbsoluteUri, null).ConfigureAwait(false);
        }

        if (response.StatusCode == HttpStatusCode.OK)
        {
            return await FileStoreHttp.ContentAsync(response, cancellationToken).ConfigureAwait(false);
        }

        using (response)
        {
            using var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
            throw new DriveException(Classify(response.StatusCode, document?.RootElement ?? default));
        }

        async Task<HttpResponseMessage> AskAsync(string url, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return await SendAsync(request, cancellationToken, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        }
    }

    protected static List<DriveItem> Items(JsonElement root, string list, Func<JsonElement, DriveItem?> read) =>
        root.TryGetProperty(list, out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray().Select(read).OfType<DriveItem>().ToList() : [];

    protected static string CleanName(string name)
    {
        var cleaned = new string(name.Where(c => !char.IsControl(c)).ToArray());
        return cleaned.Length > 400 ? cleaned[..400] : cleaned;
    }

    protected static DateTimeOffset? Time(string? value) =>
        DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var time) ? time : null;

    protected static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text : null;

    /// <summary>
    /// A claim of the id token in a token answer. It came straight from the token endpoint over TLS,
    /// so its signature adds nothing here (OpenID Connect Core 3.1.3.7).
    /// </summary>
    protected static string? Claim(JsonElement tokenAnswer, string name)
    {
        try
        {
            var part = Text(tokenAnswer, "id_token")?.Split('.') is { Length: 3 } parts ? parts[1].Replace('-', '+').Replace('_', '/') : null;
            if (part is null)
            {
                return null;
            }

            using var claims = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '='))));
            return Text(claims.RootElement, name);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        try
        {
            return await clients.CreateClient(clientName).SendAsync(request, completion, cancellationToken).ConfigureAwait(false);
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
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document;
            }

            document.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
