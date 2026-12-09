using Audorix.KnockTwice.Application.Notifications;
using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Notifications;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Phase 74: phone tokens and the FCM/APNs settings.</summary>
public sealed class NativePushRulesTests
{
    private static readonly string Hex64 = new('a', 64);

    [Theory]
    [InlineData("android", "android")]
    [InlineData(" Android ", "android")]
    [InlineData("IOS", "ios")]
    public void Platforms_are_normalized(string platform, string expected) => Assert.Equal(expected, NativePushDevice.NormalizePlatform(platform));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("web")]
    public void Unknown_platforms_are_refused(string? platform) =>
        Assert.Equal("push_platform_invalid", Assert.Throws<DomainRuleException>(() => NativePushDevice.NormalizePlatform(platform)).Code);

    [Fact]
    public void Apns_tokens_are_kept_as_lower_case_hex()
    {
        Assert.Equal(Hex64, NativePushDevice.ValidToken("ios", $"<{Hex64.ToUpperInvariant()[..32]} {Hex64[32..]}>"));
    }

    [Theory]
    [InlineData("ios", "abc")]
    [InlineData("ios", "zz")]
    [InlineData("android", "short")]
    [InlineData("android", "has a space in the middle of the token")]
    [InlineData("android", null)]
    public void Bad_tokens_are_refused(string platform, string? token) =>
        Assert.Equal("push_token_invalid", Assert.Throws<DomainRuleException>(() => NativePushDevice.ValidToken(platform, token)).Code);

    [Fact]
    public void Odd_length_or_non_hex_apns_tokens_are_refused()
    {
        Assert.Throws<DomainRuleException>(() => NativePushDevice.ValidToken("ios", Hex64 + "a"));
        Assert.Throws<DomainRuleException>(() => NativePushDevice.ValidToken("ios", new string('g', 64)));
    }

    [Fact]
    public void Nothing_configured_is_valid_and_sends_to_no_phones()
    {
        var settings = new NotificationSettings();
        Assert.Empty(settings.Fcm.Validate());
        Assert.Empty(settings.Apns.Validate());
        Assert.False(settings.Fcm.IsConfigured);
        Assert.False(settings.Apns.IsConfigured);
        Assert.Equal("https://api.push.apple.com", settings.Apns.ServiceUrl);
    }

    [Fact]
    public void Apns_needs_key_key_id_and_team_together()
    {
        var apns = new ApnsSettings { Key = "-----BEGIN PRIVATE KEY-----", KeyId = "KEY123" };
        Assert.Contains(apns.Validate(), e => e.Contains("together", StringComparison.Ordinal));
        apns.TeamId = "TEAM123";
        Assert.Empty(apns.Validate());
        Assert.True(apns.IsConfigured);
        apns.Sandbox = true;
        Assert.Equal("https://api.sandbox.push.apple.com", apns.ServiceUrl);
    }

    [Fact]
    public void Missing_files_and_plain_http_endpoints_are_refused()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        Assert.Contains(new FcmSettings { ServiceAccountFile = missing }.Validate(), e => e.Contains("does not exist", StringComparison.Ordinal));
        Assert.Contains(new FcmSettings { Endpoint = "http://fcm.example" }.Validate(), e => e.Contains("https", StringComparison.Ordinal));
        Assert.Contains(new ApnsSettings { KeyFile = missing, KeyId = "K", TeamId = "T" }.Validate(), e => e.Contains("does not exist", StringComparison.Ordinal));
        Assert.Contains(new ApnsSettings { Endpoint = "http://apns.example" }.Validate(), e => e.Contains("https", StringComparison.Ordinal));
    }
}
