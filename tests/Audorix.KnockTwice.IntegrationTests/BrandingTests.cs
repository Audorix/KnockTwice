using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Audorix.KnockTwice.Api.Administration;
using Audorix.KnockTwice.Application.Branding;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>
/// Branding removal (LICENSE, "Attribution"): a key signed by Audorix for this installation's domain hides the
/// copyright notice; any other key is refused and the notice stays. Keys here are signed with a test key the API
/// is told to trust, as the real signing key is never in the repository.
/// </summary>
public sealed class BrandingTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ECDsa _signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ECDsa _stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose()
    {
        _signing.Dispose();
        _stranger.Dispose();
    }

    private Task<ChatXApiFactory> StartTrustingTestKeyAsync(TestDatabase db, string publicBaseUrl) =>
        // Accounts are confirmed at once: the fake mailbox only reads links to the default test address.
        StartAsync(db, new() { ["App:PublicBaseUrl"] = publicBaseUrl, ["Identity:AutoConfirmEmail"] = "true" }, services =>
        {
            services.RemoveAll<BrandingSigningKeys>();
            services.AddSingleton(new BrandingSigningKeys([Convert.ToBase64String(_signing.ExportSubjectPublicKeyInfo())]));
        });

    private static string Key(ECDsa signer, string id, IReadOnlyList<string> domains, DateOnly? expiresOn = null) =>
        BrandingKeyFormat.Sign(new BrandingKeyPayload(1, id, "Acme Ltd", domains, new DateOnly(2026, 12, 7), expiresOn), signer);

    private static async Task<(ApiSession Session, Guid Id)> RegisteredAsync(ChatXApiFactory api, string email)
    {
        var session = new ApiSession(api.CreateHttpsClient());
        AssertStatus(HttpStatusCode.Accepted, await session.PostAsync("/api/v1/auth/register", new { email, password = Password, displayName = "Branding", captchaToken = "t" }));
        var signedIn = await session.LoginAsync(email, Password);
        AssertStatus(HttpStatusCode.OK, signedIn);
        return (session, (await JsonAsync(signedIn)).GetProperty("id").GetGuid());
    }

    private static async Task<string?> FieldErrorAsync(HttpResponseMessage response)
    {
        AssertStatus(HttpStatusCode.BadRequest, response);
        return (await JsonAsync(response)).GetProperty("errors").GetProperty("removalKey")[0].GetString();
    }

    private static async Task<bool> PublicFlagAsync(ChatXApiFactory api)
    {
        using var anonymous = api.CreateHttpsClient();
        return (await JsonAsync(await anonymous.GetAsync("/api/v1/auth/config", Ct))).GetProperty("brandingRemoved").GetBoolean();
    }

    [Fact]
    public async Task A_key_for_this_domain_hides_the_notice_and_other_keys_are_refused()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartTrustingTestKeyAsync(db, "https://chat.acme.example");
        var (admin, adminId) = await RegisteredAsync(api, "branding-admin@example.org");
        var (member, _) = await RegisteredAsync(api, "branding-member@example.org");
        using var _1 = admin; using var _2 = member;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(adminId, Roles.InstallationAdministrator, Ct)).Succeeded);
        }

        // Without a key the notice shows, and only administrators see or change the key.
        Assert.False(await PublicFlagAsync(api));
        var state = await JsonAsync(await admin.GetAsync("/api/v1/admin/branding"));
        Assert.Equal(("none", false, "chat.acme.example"), (state.GetProperty("status").GetString(), state.GetProperty("brandingRemoved").GetBoolean(), state.GetProperty("host").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/v1/admin/branding")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.SendAsync(HttpMethod.Put, "/api/v1/admin/branding", new { removalKey = Key(_signing, "k0", ["chat.acme.example"]) })).StatusCode);

        // Refused: not a key, signed by someone else, for another domain, expired. Nothing is saved.
        Assert.Equal("branding_key_invalid", await FieldErrorAsync(await admin.SendAsync(HttpMethod.Put, "/api/v1/admin/branding", new { removalKey = "KT1.not-a-key" })));
        Assert.Equal("branding_key_invalid", await FieldErrorAsync(await admin.SendAsync(HttpMethod.Put, "/api/v1/admin/branding", new { removalKey = Key(_stranger, "k1", ["chat.acme.example"]) })));
        Assert.Equal("branding_key_wrong_domain", await FieldErrorAsync(await admin.SendAsync(HttpMethod.Put, "/api/v1/admin/branding", new { removalKey = Key(_signing, "k2", ["chat.other.example"]) })));
        Assert.Equal("branding_key_expired", await FieldErrorAsync(await admin.SendAsync(HttpMethod.Put, "/api/v1/admin/branding", new { removalKey = Key(_signing, "k3", ["chat.acme.example"], new DateOnly(2020, 1, 1)) })));
        Assert.Equal("required", await FieldErrorAsync(await admin.SendAsync(HttpMethod.Put, "/api/v1/admin/branding", new { removalKey = "  " })));
        Assert.False(await PublicFlagAsync(api));

        // A wildcard key for the domain, pasted with line breaks: saved, the notice is hidden, the key text is never returned.
        var key = Key(_signing, "acme-1", ["*.acme.example"], new DateOnly(2099, 12, 31));
        var saved = await admin.SendAsync(HttpMethod.Put, "/api/v1/admin/branding", new { removalKey = key[..20] + "\r\n  " + key[20..] });
        AssertStatus(HttpStatusCode.OK, saved);
        state = await JsonAsync(saved);
        Assert.Equal(("active", true, "acme-1", "Acme Ltd", "2099-12-31", "database"),
            (state.GetProperty("status").GetString(), state.GetProperty("brandingRemoved").GetBoolean(), state.GetProperty("keyId").GetString(),
             state.GetProperty("licensee").GetString(), state.GetProperty("expiresOn").GetString(), state.GetProperty("source").GetString()));
        Assert.DoesNotContain(key[^20..], state.GetRawText(), StringComparison.Ordinal);
        Assert.True(await PublicFlagAsync(api));

        // Removing it brings the notice back; both changes are audited.
        state = await JsonAsync(await admin.SendAsync(HttpMethod.Delete, "/api/v1/admin/branding"));
        Assert.Equal("none", state.GetProperty("status").GetString());
        Assert.False(await PublicFlagAsync(api));
        var actions = (await JsonAsync(await admin.GetAsync("/api/v1/admin/audit?limit=50"))).GetProperty("items").EnumerateArray()
            .Select(e => (Action: e.GetProperty("action").GetString(), Target: e.GetProperty("targetId").GetString())).ToList();
        Assert.Contains(("admin.branding.key_added", "acme-1"), actions);
        Assert.Contains(("admin.branding.key_removed", "acme-1"), actions);
    }

    [Fact]
    public async Task A_key_set_by_the_environment_is_locked_and_test_hosts_accept_any_valid_key()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var key = Key(_signing, "acme-2", ["chat.acme.example"]);
        // chat.test (the tests' public address) is a test host: a key for another domain still applies there.
        await using var api = await StartAsync(db, new() { [BrandingLicense.SettingKey] = key }, services =>
        {
            services.RemoveAll<BrandingSigningKeys>();
            services.AddSingleton(new BrandingSigningKeys([Convert.ToBase64String(_signing.ExportSubjectPublicKeyInfo())]));
        });
        var (admin, adminId) = await SignedInAsync(api, "branding-admin2@example.org", "Admin");
        using var _1 = admin;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(adminId, Roles.InstallationAdministrator, Ct)).Succeeded);
        }

        Assert.True(await PublicFlagAsync(api));
        var state = await JsonAsync(await admin.GetAsync("/api/v1/admin/branding"));
        Assert.Equal(("active", true), (state.GetProperty("status").GetString(), state.GetProperty("locked").GetBoolean()));
        Assert.Equal("setting_locked", await FieldErrorAsync(await admin.SendAsync(HttpMethod.Delete, "/api/v1/admin/branding")));
    }

    [Fact]
    public async Task The_installation_trusts_the_Audorix_signing_keys()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var keys = api.Services.GetRequiredService<BrandingSigningKeys>().Keys;
        Assert.Equal(BrandingSigningKeys.AudorixPublicKeys.Count, keys.Count);
        Assert.Equal(BrandingSigningKeys.AudorixPublicKeys[0], Convert.ToBase64String(keys[0].ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void Keys_are_read_only_when_signed_by_a_trusted_key_and_cover_listed_hosts()
    {
        var key = Key(_signing, "acme-3", ["acme.example", "*.acme.example"]);
        Assert.True(BrandingKeyFormat.TryRead(" " + key.Replace(".", ".\n", StringComparison.Ordinal) + " ", [_signing], out var payload, out _));
        Assert.True(BrandingKeyFormat.Covers(payload!, "acme.example"));
        Assert.True(BrandingKeyFormat.Covers(payload!, "chat.eu.acme.example"));
        Assert.False(BrandingKeyFormat.Covers(payload!, "notacme.example"));
        Assert.False(BrandingKeyFormat.Covers(payload!, "acme.example.org"));
        Assert.True(BrandingKeyFormat.Covers(payload!, "localhost"));
        Assert.True(BrandingKeyFormat.Covers(payload!, "staging.test"));

        Assert.False(BrandingKeyFormat.TryRead(key, [_stranger], out _, out var error));
        Assert.Equal(BrandingKeyFormat.SignatureInvalid, error);
        var tampered = key.Split('.');
        tampered[1] = System.Buffers.Text.Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { version = 1, id = "x", licensee = "Mallory", domains = new[] { "evil.example" }, issuedOn = "2026-12-07" }));
        Assert.False(BrandingKeyFormat.TryRead(string.Join('.', tampered), [_signing], out _, out error));
        Assert.Equal(BrandingKeyFormat.SignatureInvalid, error);

        // The real Audorix public key loads.
        Assert.NotEmpty(new BrandingSigningKeys().Keys);
    }
}
