using System.Net;
using Audorix.KnockTwice.Application.Integrations;
using Audorix.KnockTwice.Infrastructure.Integrations;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Phase 85: where webhooks may go, how they are signed and when they are repeated.</summary>
public sealed class IntegrationRulesTests
{
    [Theory]
    [InlineData("10.1.2.3")]
    [InlineData("100.64.0.1")]
    [InlineData("127.0.0.2")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::10.0.0.1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("2002:a00:1::")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("ff02::1")]
    public void Private_and_special_addresses_are_not_public(string address) => Assert.False(PublicAddresses.Contains(IPAddress.Parse(address)));

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    public void Public_addresses_are_allowed(string address) => Assert.True(PublicAddresses.Contains(IPAddress.Parse(address)));

    /// <summary>The published example of the Standard Webhooks specification.</summary>
    [Fact]
    public void Signatures_follow_standard_webhooks() =>
        Assert.Equal("v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=",
            WebhookSender.Sign("whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw", "msg_p5jXN8AQM9LWM0D4loKWxJek", "1614265330", "{\"test\": 2432232314}"));

    [Fact]
    public void Attempts_become_rarer()
    {
        var delays = Enumerable.Range(1, 10).Select(WebhookDispatcher.RetryDelay).ToList();
        Assert.Equal(delays.Order(), delays);
        Assert.Equal((TimeSpan.FromSeconds(30), TimeSpan.FromHours(6)), (delays[0], delays[^1]));
    }
}
