using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Audorix.KnockTwice.Application.Branding;

/// <summary>
/// What a branding removal key grants: removing the "Copyright 2026 KnockTwice by audorix.com" notice
/// (LICENSE, "Attribution") on the listed domains. <paramref name="Domains"/> are host names; <c>*.example.com</c>
/// covers every subdomain of example.com (list example.com itself separately). <paramref name="ExpiresOn"/> null:
/// the key does not expire.
/// </summary>
public sealed record BrandingKeyPayload(int Version, string Id, string Licensee, IReadOnlyList<string> Domains, DateOnly IssuedOn, DateOnly? ExpiresOn);

/// <summary>
/// The key text: <c>KT1.&lt;payload&gt;.&lt;signature&gt;</c>, both parts base64url. The payload is JSON; the signature is
/// ECDSA P-256 / SHA-256 (IEEE P1363) over <c>KT1.&lt;payload&gt;</c>, made by Audorix with a private key that is never
/// in this repository. Checked offline: nothing is sent anywhere. The check proves permission; the license is what
/// protects the notice, so it is kept simple on purpose.
/// </summary>
public static class BrandingKeyFormat
{
    public const string Prefix = "KT1";
    public const int CurrentVersion = 1;

    public const string Malformed = "branding_key_malformed";
    public const string SignatureInvalid = "branding_key_signature_invalid";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Sign(BrandingKeyPayload payload, ECDsa privateKey)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(privateKey);
        var signed = Prefix + "." + Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload, Json));
        var signature = privateKey.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return signed + "." + Base64Url.EncodeToString(signature);
    }

    /// <summary>Removes the spaces and line breaks a key picks up when pasted from an email or a PDF.</summary>
    public static string Normalize(string? key) =>
        string.Concat((key ?? string.Empty).Where(c => !char.IsWhiteSpace(c)));

    /// <summary>Reads a key signed by one of <paramref name="trustedKeys"/>; <paramref name="error"/> is a stable code otherwise.</summary>
    public static bool TryRead(string? key, IReadOnlyList<ECDsa> trustedKeys, out BrandingKeyPayload? payload, out string? error)
    {
        ArgumentNullException.ThrowIfNull(trustedKeys);
        payload = null;
        var parts = Normalize(key).Split('.');
        if (parts.Length != 3 || parts[0] != Prefix)
        {
            error = Malformed;
            return false;
        }

        byte[] body, signature;
        try
        {
            body = Base64Url.DecodeFromChars(parts[1]);
            signature = Base64Url.DecodeFromChars(parts[2]);
        }
        catch (FormatException)
        {
            error = Malformed;
            return false;
        }

        var signed = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);
        if (!trustedKeys.Any(k => k.VerifyData(signed, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)))
        {
            error = SignatureInvalid;
            return false;
        }

        try
        {
            payload = JsonSerializer.Deserialize<BrandingKeyPayload>(body, Json);
        }
        catch (JsonException)
        {
            payload = null;
        }

        if (payload is null || payload.Version != CurrentVersion || string.IsNullOrWhiteSpace(payload.Id) || string.IsNullOrWhiteSpace(payload.Licensee)
            || payload.Domains is not { Count: > 0 } || payload.Domains.Any(string.IsNullOrWhiteSpace))
        {
            payload = null;
            error = Malformed;
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Local and test hosts accept any valid key, so a staging or development copy can be tried before go-live.</summary>
    public static bool IsTestHost(string host)
    {
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        return host is "localhost" or "127.0.0.1" or "::1" or "[::1]"
            || host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith(".test", StringComparison.Ordinal);
    }

    /// <summary>Whether the key covers <paramref name="host"/> (the host of the installation's public address).</summary>
    public static bool Covers(BrandingKeyPayload payload, string host)
    {
        ArgumentNullException.ThrowIfNull(payload);
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        return IsTestHost(host) || payload.Domains.Any(domain => Matches(domain.Trim().TrimEnd('.').ToLowerInvariant(), host));
    }

    private static bool Matches(string domain, string host) =>
        domain.StartsWith("*.", StringComparison.Ordinal)
            ? host.Length > domain.Length - 1 && host.EndsWith(domain[1..], StringComparison.Ordinal)
            : host == domain;
}
