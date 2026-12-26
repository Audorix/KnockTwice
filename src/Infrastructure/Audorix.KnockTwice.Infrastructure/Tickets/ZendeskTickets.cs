using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Audorix.KnockTwice.Application.Tickets;
using Audorix.KnockTwice.Domain.Tickets;
using Microsoft.AspNetCore.DataProtection;

namespace Audorix.KnockTwice.Infrastructure.Tickets;

/// <summary>
/// Zendesk Support (Phase 86) with an OAuth client of its own (client credentials), because Zendesk has
/// deprecated API tokens. The account is a subdomain of zendesk.com, so nothing else can be reached.
/// </summary>
internal sealed partial class ZendeskTickets(IHttpClientFactory clients, TimeProvider time) : ITicketProvider
{
    public const string HttpClientName = "zendesk";
    private const int TokenSeconds = 1800;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Until)> _tokens = new(StringComparer.Ordinal);

    public string Name => TicketConnection.Zendesk;

    public int MaxListed => 100;

    public string? ReadAccount(string? text)
    {
#pragma warning disable CA1308 // Host names are lower case.
        var value = (text ?? string.Empty).Trim().ToLowerInvariant();
#pragma warning restore CA1308
        if (Uri.TryCreate(value, UriKind.Absolute, out var address) && address.Host.Length > 0)
        {
            value = address.Host;
        }

        value = value.TrimEnd('/');
        if (value.EndsWith(".zendesk.com", StringComparison.Ordinal))
        {
            value = value[..^".zendesk.com".Length];
        }

        return Subdomain().IsMatch(value) ? value : null;
    }

    public string? ReadTicketId(string account, string? text)
    {
        var value = (text ?? string.Empty).Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var address))
        {
            var parts = address.AbsolutePath.Trim('/').Split('/');
            value = address.Host == $"{account}.zendesk.com" && Array.IndexOf(parts, "tickets") is >= 0 and var at && at + 1 < parts.Length ? parts[at + 1] : string.Empty;
        }

        value = value.TrimStart('#');
        return value.Length is > 0 and <= 18 && value.All(char.IsAsciiDigit) && value[0] != '0' ? value : null;
    }

    public Uri UrlOf(string account, string ticketId) => new($"https://{account}.zendesk.com/agent/tickets/{ticketId}");

    public string Write(TicketContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return JsonSerializer.Serialize(new
        {
            ticket = new
            {
                subject = content.Subject,
                // Written by the team for the team, so not public.
                comment = new { body = content.Text, @public = false },
                priority = content.Priority,
                // Zendesk separates tags by spaces.
                tags = content.Tags.Count > 0 ? content.Tags.Select(t => Spaces().Replace(t, "_")).Distinct().ToList() : null,
                external_id = ExternalId(content.RequestId),
                // Zendesk needs a name for a customer it does not know. Without an address the connection's user is the requester.
                requester = content.CustomerEmail is { } email ? new { name = content.CustomerName ?? email, email } : null,
            },
        }, Json);
    }

    public async Task CheckAsync(TicketAccess access, CancellationToken cancellationToken)
    {
        using var answer = await SendAsync(access, HttpMethod.Get, "tickets.json?page[size]=1", null, null, cancellationToken).ConfigureAwait(false);
        if (answer is null)
        {
            throw new TicketException(TicketErrors.SignIn); // There is no such account.
        }
    }

    public async Task<TicketState> CreateAsync(TicketAccess access, Guid requestId, string payload, CancellationToken cancellationToken)
    {
        using var answer = await SendAsync(access, HttpMethod.Post, "tickets.json", payload, requestId, cancellationToken).ConfigureAwait(false)
            ?? throw new TicketException(TicketErrors.Rejected);
        // Accepted, but not understood: whether there is a ticket is unknown.
        return One(answer) ?? throw new TicketException(TicketErrors.Unavailable);
    }

    public async Task<TicketState?> FindAsync(TicketAccess access, Guid requestId, CancellationToken cancellationToken)
    {
        using var answer = await SendAsync(access, HttpMethod.Get, $"tickets.json?external_id={Uri.EscapeDataString(ExternalId(requestId))}", null, null, cancellationToken).ConfigureAwait(false);
        return Many(answer).FirstOrDefault();
    }

    public async Task<TicketState?> GetAsync(TicketAccess access, string ticketId, CancellationToken cancellationToken)
    {
        using var answer = await SendAsync(access, HttpMethod.Get, $"tickets/{ticketId}.json", null, null, cancellationToken).ConfigureAwait(false);
        return answer is null ? null : One(answer);
    }

    public async Task<IReadOnlyList<TicketState>> ListAsync(TicketAccess access, IReadOnlyCollection<string> ticketIds, CancellationToken cancellationToken)
    {
        using var answer = await SendAsync(access, HttpMethod.Get, $"tickets/show_many.json?ids={string.Join(',', ticketIds)}", null, null, cancellationToken).ConfigureAwait(false);
        return Many(answer);
    }

    private static string ExternalId(Guid requestId) => $"knocktwice-{requestId:D}";

    /// <summary>Null for 404.</summary>
    private async Task<JsonDocument?> SendAsync(TicketAccess access, HttpMethod method, string path, string? body, Guid? requestId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, $"https://{access.Account}.zendesk.com/api/v2/{path}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(access, cancellationToken).ConfigureAwait(false));
            if (body is not null)
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                request.Headers.Add("Idempotency-Key", requestId!.Value.ToString("D"));
            }

            var (status, document) = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
            if ((int)status is >= 200 and < 300)
            {
                return document ?? throw new TicketException(TicketErrors.Unavailable);
            }

            document?.Dispose();
            if (status == HttpStatusCode.Unauthorized && attempt == 1)
            {
                _tokens.TryRemove(KeyOf(access), out _); // Withdrawn before its time.
                continue;
            }

            return status == HttpStatusCode.NotFound ? null : throw new TicketException(status switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => TicketErrors.SignIn,
                HttpStatusCode.TooManyRequests => TicketErrors.Busy,
                HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.RequestEntityTooLarge => TicketErrors.Rejected,
                _ => TicketErrors.Unavailable,
            });
        }
    }

    private async Task<string> TokenAsync(TicketAccess access, CancellationToken cancellationToken)
    {
        var key = KeyOf(access);
        if (_tokens.TryGetValue(key, out var known) && known.Until > time.GetUtcNow())
        {
            return known.Token;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{access.Account}.zendesk.com/oauth/tokens");
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            grant_type = "client_credentials",
            client_id = access.ClientId,
            client_secret = access.Secret,
            scope = "tickets:read tickets:write",
            expires_in = TokenSeconds,
        }), Encoding.UTF8, "application/json");
        HttpStatusCode status;
        JsonDocument? document;
        try
        {
            (status, document) = await ReadAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (TicketException)
        {
            throw new TicketException(TicketErrors.Busy); // Not asked for a ticket yet, so there is none.
        }

        using (document)
        {
            if (status == HttpStatusCode.OK && document?.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("access_token", out var token) && token.GetString() is { Length: > 0 } value)
            {
                _tokens[key] = (value, time.GetUtcNow().AddSeconds(TokenSeconds - 120));
                return value;
            }
        }

        throw new TicketException(status == HttpStatusCode.TooManyRequests || (int)status >= 500 ? TicketErrors.Busy : TicketErrors.SignIn);
    }

    private async Task<(HttpStatusCode Status, JsonDocument? Document)> ReadAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (response.StatusCode, null);
            }

            return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)));
        }
        catch (JsonException)
        {
            throw new TicketException(TicketErrors.Unavailable);
        }
        catch (HttpRequestException)
        {
            throw new TicketException(TicketErrors.Unavailable);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TicketException(TicketErrors.Unavailable);
        }
    }

    private static TicketState? One(JsonDocument document) =>
        document.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("ticket", out var ticket) ? Read(ticket) : null;

    private static List<TicketState> Many(JsonDocument? document) =>
        document?.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("tickets", out var tickets) && tickets.ValueKind == JsonValueKind.Array
            ? tickets.EnumerateArray().Select(Read).OfType<TicketState>().DistinctBy(t => t.Id).ToList() : [];

    private static TicketState? Read(JsonElement ticket)
    {
        if (ticket.ValueKind != JsonValueKind.Object || !ticket.TryGetProperty("id", out var id) || !id.TryGetInt64(out var number))
        {
            return null;
        }

        var status = ticket.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : string.Empty;
        // An account's own statuses belong to one of these; "deleted" and anything new count as gone or unknown.
        return new TicketState(number.ToString(System.Globalization.CultureInfo.InvariantCulture), status switch
        {
            "new" or "open" or "pending" or "hold" or "solved" or "closed" => status,
            "deleted" => ExternalTicket.Missing,
            _ => "unknown",
        });
    }

    private static string KeyOf(TicketAccess access) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{access.Account}\n{access.ClientId}\n{access.Secret}")));

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex Subdomain();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>Client secrets at rest, protected with the installation's Data Protection key ring.</summary>
internal sealed class TicketSecretProtector(IDataProtectionProvider provider) : ITicketSecretProtector
{
    // Never rename: stored secrets are protected with this purpose.
    private readonly IDataProtector _protector = provider.CreateProtector("Audorix.KnockTwice.Tickets.v1");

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
