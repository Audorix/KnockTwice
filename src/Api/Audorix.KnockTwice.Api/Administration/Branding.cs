using System.Security.Cryptography;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Branding;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Contracts.V1.Admin;

namespace Audorix.KnockTwice.Api.Administration;

/// <summary>The public keys whose branding removal keys this build accepts.</summary>
internal sealed class BrandingSigningKeys
{
    /// <summary>Audorix signing keys (SubjectPublicKeyInfo, base64). Add a new key before retiring an old one.</summary>
    public static readonly IReadOnlyList<string> AudorixPublicKeys =
    [
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAExchv2NRm+wS5EecI7k+DGzaqNWXfW3GjMfpVZYUBJHwLiSUh26Wem4tVnsPi8sJErnZ48vUtVqyTc0ql3/ysHg==",
    ];

    public BrandingSigningKeys()
        : this(AudorixPublicKeys)
    {
    }

    public BrandingSigningKeys(IEnumerable<string> publicKeys)
    {
        Keys = publicKeys.Select(spki =>
        {
            var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spki), out _);
            return key;
        }).ToList();
    }

    public IReadOnlyList<ECDsa> Keys { get; }
}

internal static class BrandingStatuses
{
    public const string None = "none";
    public const string Active = "active";
    public const string Invalid = "invalid";
    public const string Expired = "expired";
    public const string WrongDomain = "wrong_domain";
    public const string NoPublicUrl = "no_public_url";
}

internal sealed record BrandingState(string Status, BrandingKeyPayload? Key, string? Host)
{
    /// <summary>Only a valid key for this installation's address hides the notice; anything else shows it, and nothing else changes.</summary>
    public bool Removed => Status == BrandingStatuses.Active;
}

/// <summary>
/// Whether this installation may hide the copyright notice (LICENSE, "Attribution"): a branding removal key in
/// <c>Branding:RemovalKey</c> (live setting, settings file or environment), signed by Audorix, not expired and covering
/// the host of <c>App:PublicBaseUrl</c>. Checked offline on every read; the last key read is cached.
/// </summary>
internal sealed class BrandingLicense(IConfiguration configuration, BrandingSigningKeys signingKeys, TimeProvider time)
{
    public const string SettingKey = "Branding:RemovalKey";

    // One immutable object, so concurrent requests never see one key's text with another key's payload.
    private CachedKey? _last;

    public BrandingState Evaluate() => Evaluate(configuration[SettingKey]);

    public BrandingState Evaluate(string? key)
    {
        var host = Uri.TryCreate(configuration["App:PublicBaseUrl"], UriKind.Absolute, out var url) ? url.Host : null;
        var normalized = BrandingKeyFormat.Normalize(key);
        if (normalized.Length == 0)
        {
            return new BrandingState(BrandingStatuses.None, null, host);
        }

        var payload = Read(normalized);
        if (payload is null)
        {
            return new BrandingState(BrandingStatuses.Invalid, null, host);
        }

        if (payload.ExpiresOn is { } expires && DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime) > expires)
        {
            return new BrandingState(BrandingStatuses.Expired, payload, host);
        }

        if (host is null)
        {
            return new BrandingState(BrandingStatuses.NoPublicUrl, payload, host);
        }

        return new BrandingState(BrandingKeyFormat.Covers(payload, host) ? BrandingStatuses.Active : BrandingStatuses.WrongDomain, payload, host);
    }

    private BrandingKeyPayload? Read(string key)
    {
        var last = Volatile.Read(ref _last);
        if (last is not null && last.Key == key)
        {
            return last.Payload;
        }

        var payload = BrandingKeyFormat.TryRead(key, signingKeys.Keys, out var read, out _) ? read : null;
        Volatile.Write(ref _last, new CachedKey(key, payload));
        return payload;
    }

    private sealed record CachedKey(string Key, BrandingKeyPayload? Payload);
}

/// <summary>Adds and removes the key (Administration, Branding). Stored as a live setting; audited.</summary>
internal sealed class BrandingManager(
    BrandingLicense license,
    ConfigurationSources sources,
    IInstallationSettingsStore store,
    RuntimeSettingsLoaderAccessor loader,
    AuditService audit,
    TimeProvider time)
{
    public AdminBrandingResponse Describe()
    {
        var state = license.Evaluate();
        var source = sources.Describe(BrandingLicense.SettingKey);
        return new AdminBrandingResponse(state.Status, state.Removed, state.Key?.Id, state.Key?.Licensee, state.Key?.Domains ?? [],
            state.Key?.IssuedOn, state.Key?.ExpiresOn, state.Host, source.Source, source.Locked);
    }

    /// <summary>Saves a key only when it would hide the notice here; otherwise says why (field <c>removalKey</c>).</summary>
    public async Task<AdminBrandingResponse> SaveAsync(Guid actorId, string? removalKey, CancellationToken cancellationToken)
    {
        RequireUnlocked();
        var key = BrandingKeyFormat.Normalize(removalKey);
        if (key.Length == 0)
        {
            throw new RequestValidationException("removalKey", "required");
        }

        var state = license.Evaluate(key);
        if (!state.Removed)
        {
            throw new RequestValidationException("removalKey", "branding_key_" + state.Status);
        }

        await store.SaveAsync(new Dictionary<string, string?> { [BrandingLicense.SettingKey] = key }, actorId, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        await loader.ReloadAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.BrandingKeyAdded, actorId, "branding", state.Key!.Id, Details(state.Key), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Describe();
    }

    /// <summary>Removes the key saved here; the notice shows again (unless the settings file also holds a key).</summary>
    public async Task<AdminBrandingResponse> RemoveAsync(Guid actorId, CancellationToken cancellationToken)
    {
        RequireUnlocked();
        var removed = license.Evaluate().Key;
        await store.SaveAsync(new Dictionary<string, string?> { [BrandingLicense.SettingKey] = null }, actorId, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        await loader.ReloadAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(AuditActions.BrandingKeyRemoved, actorId, "branding", removed?.Id, removed is null ? null : Details(removed), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Describe();
    }

    private void RequireUnlocked()
    {
        if (sources.Describe(BrandingLicense.SettingKey).Locked)
        {
            throw new RequestValidationException("removalKey", "setting_locked");
        }
    }

    private static Dictionary<string, object?> Details(BrandingKeyPayload key) => new()
    {
        ["licensee"] = key.Licensee,
        ["domains"] = key.Domains,
        ["expiresOn"] = key.ExpiresOn?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
    };
}
