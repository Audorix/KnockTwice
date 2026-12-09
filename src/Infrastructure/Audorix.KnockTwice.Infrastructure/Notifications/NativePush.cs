using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Audorix.KnockTwice.Application.Notifications;
using Audorix.KnockTwice.Domain.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Infrastructure.Notifications;

/// <summary>
/// Push to the mobile app (Phase 74): Firebase Cloud Messaging HTTP v1 for Android (OAuth 2.0
/// access token from a service account, RS256) and the Apple Push Notification service for iOS
/// (token-based authentication, ES256, over HTTP/2). Uses only the platform's HTTP and crypto.
/// Access tokens are cached and renewed before they expire; credentials are read again when the
/// settings change.
/// </summary>
internal sealed class NativePushSender(
    IHttpClientFactory clients,
    IOptionsMonitor<NotificationSettings> settings,
    TimeProvider time,
    ILogger<NativePushSender> logger) : INativePushSender, IDisposable
{
    public const string FcmClientName = "fcm";
    public const string ApnsClientName = "apns";

    private const string FcmScope = "https://www.googleapis.com/auth/firebase.messaging";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly SemaphoreSlim gate = new(1, 1);
    private (string Source, string Token, DateTimeOffset RenewAt)? fcmToken;
    private (string Source, string Token, DateTimeOffset RenewAt)? apnsToken;

    public bool Supports(string platform) => platform switch
    {
        NativePushDevice.Android => settings.CurrentValue.Fcm.IsConfigured,
        NativePushDevice.Ios => settings.CurrentValue.Apns.IsConfigured,
        _ => false,
    };

    public async Task<PushOutcome> SendAsync(NativePushDevice device, PushPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(payload);
        try
        {
            return device.Platform == NativePushDevice.Ios
                ? await SendApnsAsync(device.Token, payload, cancellationToken).ConfigureAwait(false)
                : await SendFcmAsync(device.Token, payload, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return PushOutcome.Failed;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidOperationException or IOException or FormatException)
        {
            // Unusable credentials: every phone of the platform would fail the same way.
            logger.LogWarning("Push to {Platform} phones failed: the credentials could not be used ({ExceptionType}).", device.Platform, ex.GetType().Name);
            return PushOutcome.Failed;
        }
    }

    // ---- Firebase Cloud Messaging ----------------------------------------------------------------

    private async Task<PushOutcome> SendFcmAsync(string token, PushPayload payload, CancellationToken cancellationToken)
    {
        var options = settings.CurrentValue.Fcm;
        var account = ServiceAccount.Read(options);
        var message = new
        {
            message = new
            {
                token,
                notification = new { title = payload.Title, body = payload.Body },
                data = new Dictionary<string, string> { ["url"] = payload.Url, ["tag"] = payload.Tag },
                android = new
                {
                    priority = "HIGH",
                    collapse_key = Collapse(payload.Tag),
                    notification = new { tag = payload.Tag, channel_id = "messages" },
                },
            },
        };

        for (var attempt = 0; ; attempt++)
        {
            var access = await FcmAccessTokenAsync(account, attempt > 0, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.Endpoint.TrimEnd('/')}/v1/projects/{Uri.EscapeDataString(account.ProjectId)}/messages:send")
            {
                Content = JsonContent.Create(message, options: Json),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await clients.CreateClient(FcmClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return PushOutcome.Delivered;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                continue; // the access token was revoked or expired early: get a new one once
            }

            var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            // The app was uninstalled or the token replaced; a malformed token is also final.
            if (response.StatusCode == HttpStatusCode.NotFound || error.Contains("UNREGISTERED", StringComparison.Ordinal)
                || (response.StatusCode == HttpStatusCode.BadRequest && error.Contains("registration token", StringComparison.OrdinalIgnoreCase)))
            {
                return PushOutcome.Gone;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                logger.LogWarning("Firebase Cloud Messaging refused the server's credentials ({Status}). Check Notifications:Fcm.", (int)response.StatusCode);
            }

            return PushOutcome.Failed;
        }
    }

    /// <summary>Android collapse keys are limited to 64 characters; conversation ids fit.</summary>
    private static string Collapse(string tag) => tag.Length <= 64 ? tag : tag[..64];

    private async Task<string> FcmAccessTokenAsync(ServiceAccount account, bool renew, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            if (!renew && fcmToken is { } cached && cached.Source == account.ClientEmail + account.TokenUri && now < cached.RenewAt)
            {
                return cached.Token;
            }

            var assertion = account.Assertion(FcmScope, now);
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = assertion,
            });
            using var response = await clients.CreateClient(FcmClientName).PostAsync(account.TokenUri, form, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Google refused the Firebase service account ({Status}). Check Notifications:Fcm.", (int)response.StatusCode);
                throw new HttpRequestException("The access token request failed.", null, response.StatusCode);
            }

            var body = await response.Content.ReadFromJsonAsync<AccessTokenResponse>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new JsonException("Empty access token response.");
            var lifetime = TimeSpan.FromSeconds(Math.Clamp(body.ExpiresIn ?? 3600, 60, 3600));
            fcmToken = (account.ClientEmail + account.TokenUri, body.AccessToken ?? throw new JsonException("No access token."), now + lifetime - TimeSpan.FromMinutes(5));
            return fcmToken.Value.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    private sealed record AccessTokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int? ExpiresIn);

    /// <summary>The parts of a Google service account key file that are used.</summary>
    internal sealed record ServiceAccount(string ProjectId, string ClientEmail, string PrivateKey, string TokenUri)
    {
        public static ServiceAccount Read(FcmSettings options)
        {
            var text = !string.IsNullOrWhiteSpace(options.ServiceAccountFile) ? File.ReadAllText(options.ServiceAccountFile) : options.ServiceAccountJson
                ?? throw new InvalidOperationException("No Firebase service account is configured.");
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            string Get(string name) => root.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } s
                ? s
                : throw new InvalidOperationException($"The Firebase service account has no {name}.");
            var tokenUri = root.TryGetProperty("token_uri", out var uri) && uri.GetString() is { Length: > 0 } u ? u : "https://oauth2.googleapis.com/token";
            return new ServiceAccount(Get("project_id"), Get("client_email"), Get("private_key"), tokenUri);
        }

        /// <summary>The signed JWT exchanged for an access token (RFC 7523), valid for an hour.</summary>
        public string Assertion(string scope, DateTimeOffset now)
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(PrivateKey);
            var header = WebPushCrypto.Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
            var claims = WebPushCrypto.Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
            {
                iss = ClientEmail,
                scope,
                aud = TokenUri,
                iat = now.ToUnixTimeSeconds(),
                exp = now.AddHours(1).ToUnixTimeSeconds(),
            }));
            var signature = rsa.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return $"{header}.{claims}.{WebPushCrypto.Base64Url(signature)}";
        }
    }

    // ---- Apple Push Notification service ---------------------------------------------------------

    private async Task<PushOutcome> SendApnsAsync(string token, PushPayload payload, CancellationToken cancellationToken)
    {
        var options = settings.CurrentValue.Apns;
        var body = new Dictionary<string, object>
        {
            ["aps"] = new Dictionary<string, object>
            {
                ["alert"] = new { title = payload.Title, body = payload.Body },
                ["sound"] = "default",
                ["thread-id"] = payload.Tag,
            },
            ["url"] = payload.Url,
            ["tag"] = payload.Tag,
        };
        for (var attempt = 0; ; attempt++)
        {
            var jwt = await ApnsTokenAsync(options, attempt > 0, cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.ServiceUrl}/3/device/{token}")
            {
                Content = JsonContent.Create(body, options: Json),
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("bearer", jwt);
            request.Headers.Add("apns-topic", options.BundleId);
            request.Headers.Add("apns-push-type", "alert");
            request.Headers.Add("apns-priority", "10");
            request.Headers.Add("apns-collapse-id", payload.Tag.Length <= 64 ? payload.Tag : payload.Tag[..64]);
            using var response = await clients.CreateClient(ApnsClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return PushOutcome.Delivered;
            }

            var reason = await ReasonAsync(response, cancellationToken).ConfigureAwait(false);
            if (reason == "ExpiredProviderToken" && attempt == 0)
            {
                continue;
            }

            if (response.StatusCode == HttpStatusCode.Gone || reason is "BadDeviceToken" or "Unregistered" or "DeviceTokenNotForTopic")
            {
                return PushOutcome.Gone;
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                logger.LogWarning("Apple refused the server's push credentials ({Reason}). Check Notifications:Apns.", reason);
            }

            return PushOutcome.Failed;
        }
    }

    private static async Task<string?> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return document.RootElement.TryGetProperty("reason", out var reason) ? reason.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The provider token: an ES256 JWT, renewed every 50 minutes (Apple accepts 20 to 60).</summary>
    private async Task<string> ApnsTokenAsync(ApnsSettings options, bool renew, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            var source = $"{options.TeamId}|{options.KeyId}|{options.KeyFile}|{options.Key?.Length}";
            if (!renew && apnsToken is { } cached && cached.Source == source && now < cached.RenewAt)
            {
                return cached.Token;
            }

            var pem = !string.IsNullOrWhiteSpace(options.KeyFile) ? await File.ReadAllTextAsync(options.KeyFile, cancellationToken).ConfigureAwait(false) : options.Key!;
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            var header = WebPushCrypto.Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "ES256", kid = options.KeyId }));
            var claims = WebPushCrypto.Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { iss = options.TeamId, iat = now.ToUnixTimeSeconds() }));
            var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            apnsToken = (source, $"{header}.{claims}.{WebPushCrypto.Base64Url(signature)}", now + TimeSpan.FromMinutes(50));
            return apnsToken.Value.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();
}
