using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Audorix.KnockTwice.Application.Integrations;
using Microsoft.AspNetCore.DataProtection;

namespace Audorix.KnockTwice.Infrastructure.Integrations;

/// <summary>
/// Posts a delivery, signed as described by Standard Webhooks (standardwebhooks.com), so receivers can
/// use an existing library. The answer's content is never read or stored.
/// </summary>
internal sealed class WebhookSender(IHttpClientFactory clients, TimeProvider time) : IWebhookSender
{
    public const string HttpClientName = "webhooks";

    public async Task<WebhookResult> SendAsync(Uri address, Guid eventId, string payload, IReadOnlyList<string> secrets, CancellationToken cancellationToken)
    {
        var id = eventId.ToString("D");
        var timestamp = time.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, address);
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(payload));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Headers.TryAddWithoutValidation("User-Agent", "KnockTwice-Webhooks/1");
        request.Headers.TryAddWithoutValidation("webhook-id", id);
        request.Headers.TryAddWithoutValidation("webhook-timestamp", timestamp);
        request.Headers.TryAddWithoutValidation("webhook-signature", string.Join(' ', secrets.Select(s => Sign(s, id, timestamp, payload))));
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            return new WebhookResult((int)response.StatusCode, response.IsSuccessStatusCode ? null : WebhookErrors.Refused);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebhookResult(null, WebhookErrors.Timeout);
        }
        catch (HttpRequestException ex)
        {
            return new WebhookResult(null, ex.InnerException is AddressNotAllowedException ? WebhookErrors.AddressNotAllowed : WebhookErrors.Unreachable);
        }
    }

    internal static string Sign(string secret, string id, string timestamp, string payload) =>
        "v1," + Convert.ToBase64String(HMACSHA256.HashData(
            Convert.FromBase64String(secret[IntegrationService.SecretPrefix.Length..]), Encoding.UTF8.GetBytes($"{id}.{timestamp}.{payload}")));
}

internal sealed class AddressNotAllowedException() : IOException("The address is not public.");

/// <summary>
/// Organizations choose where webhooks go, so they must not lead into the server's own network. The
/// check is made on the address the connection is opened to, not on the name, which could change.
/// </summary>
internal static class PublicAddresses
{
    private static readonly IPNetwork[] NotPublic = new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24",
        "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
        // Within the public IPv6 range: special purposes, documentation, and 6to4, which contains an IPv4 address.
        "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20",
    }.Select(n => IPNetwork.Parse(n)).ToArray();

    private static readonly IPNetwork PublicV6 = IPNetwork.Parse("2000::/3");

    public static bool Contains(IPAddress address)
    {
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return (ip.AddressFamily == AddressFamily.InterNetwork || PublicV6.Contains(ip)) && !NotPublic.Any(n => n.Contains(ip));
    }

    public static async ValueTask<Stream> ConnectAsync(DnsEndPoint target, bool allowPrivate, CancellationToken cancellationToken)
    {
        var addresses = IPAddress.TryParse(target.Host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(target.Host, cancellationToken).ConfigureAwait(false);
        var allowed = allowPrivate ? addresses : addresses.Where(Contains).ToArray();
        if (allowed.Length == 0)
        {
            throw addresses.Length > 0 ? new AddressNotAllowedException() : new SocketException((int)SocketError.HostNotFound);
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, target.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

/// <summary>Webhook secrets at rest, protected with the installation's Data Protection key ring.</summary>
internal sealed class WebhookSecretProtector(IDataProtectionProvider provider) : IWebhookSecretProtector
{
    // Never rename: stored secrets are protected with this purpose.
    private readonly IDataProtector _protector = provider.CreateProtector("Audorix.KnockTwice.Webhooks.v1");

    public string Protect(string value) => _protector.Protect(value);

    public string? Unprotect(string value)
    {
        try
        {
            return _protector.Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
