namespace Audorix.KnockTwice.Contracts.V1.Admin;

/// <summary>
/// The branding removal key of this installation. <paramref name="Status"/>: <c>none</c>, <c>active</c> (the notice is
/// hidden), <c>invalid</c>, <c>expired</c>, <c>wrong_domain</c> (the key does not cover <paramref name="Host"/>) or
/// <c>no_public_url</c> (<c>App:PublicBaseUrl</c> is not set). The key text itself is never returned.
/// <paramref name="Source"/>: where the key is set (<c>database</c>, <c>file</c>, <c>environment</c>...); <paramref name="Locked"/>
/// when the environment or command line sets it, so it cannot be changed here.
/// </summary>
public sealed record AdminBrandingResponse(
    string Status,
    bool BrandingRemoved,
    string? KeyId,
    string? Licensee,
    IReadOnlyList<string> Domains,
    DateOnly? IssuedOn,
    DateOnly? ExpiresOn,
    string? Host,
    string Source,
    bool Locked);

/// <summary>A branding removal key from Audorix, as received (spaces and line breaks are ignored).</summary>
public sealed record AdminBrandingRequest(string? RemovalKey);
