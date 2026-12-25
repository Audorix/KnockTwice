using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Company drives (Phase 81).</summary>
public sealed class DriveRulesTests
{
    private const string App = "11111111-2222-3333-4444-555555555555";

    [Theory]
    [InlineData("contoso.onmicrosoft.com", true)]
    [InlineData("AAAAAAAA-2222-3333-4444-555555555555", true)]
    [InlineData("common", false)]
    [InlineData("organizations", false)]
    [InlineData("contoso.com/oauth2", false)]
    [InlineData("contoso.com?x=1", false)]
    [InlineData("", false)]
    public void Only_one_company_tenant_is_accepted(string tenant, bool valid)
    {
        var drive = OrganizationDrive.Create(Guid.NewGuid(), OrganizationDrive.Microsoft);
        if (valid)
        {
            Assert.True(drive.Configure(tenant, App, "secret"));
        }
        else
        {
            Assert.Equal("drive_tenant_invalid", Assert.Throws<DomainRuleException>(() => drive.Configure(tenant, App, "secret")).Code);
        }
    }

    [Fact]
    public void Another_app_needs_its_own_secret()
    {
        var drive = OrganizationDrive.Create(Guid.NewGuid(), OrganizationDrive.Microsoft);
        Assert.Equal("drive_secret_required", Assert.Throws<DomainRuleException>(() => drive.Configure("contoso.com", App, null)).Code);
        Assert.True(drive.Configure("contoso.com", App, "one"));
        Assert.False(drive.Configure("contoso.com", App, null));
        Assert.Equal("one", drive.ProtectedClientSecret);
        Assert.Equal("drive_secret_required", Assert.Throws<DomainRuleException>(() => drive.Configure("fabrikam.com", App, null)).Code);
        Assert.Equal("drive_client_invalid", Assert.Throws<DomainRuleException>(() => drive.Configure("contoso.com", "my-app", "x")).Code);
    }

    [Fact]
    public void A_company_storage_is_named_so_that_attachments_find_it_again()
    {
        for (var i = 0; i < 100; i++)
        {
            var store = OrganizationFileStore.Create(Guid.NewGuid(), Guid.NewGuid(), OrganizationDrive.Google);
            Assert.True(store.StorageProvider.Length <= 32);
            Assert.Equal(store.Id, OrganizationFileStore.IdOf(store.StorageProvider));
        }

        Assert.All(new[] { null, "", "Local", "S3", "drive:", "drive:x", "drive:??????????????????????" }, name => Assert.Null(OrganizationFileStore.IdOf(name)));
    }

    [Theory]
    [InlineData("example.com", "123-abc.apps.googleusercontent.com", null)]
    [InlineData("AAAAAAAA-2222-3333-4444-555555555555", "123-abc.apps.googleusercontent.com", "drive_tenant_invalid")]
    [InlineData("example.com", App, "drive_client_invalid")]
    [InlineData("example.com", "evil.example/.apps.googleusercontent.com", "drive_client_invalid")]
    public void Google_needs_a_domain_and_its_own_kind_of_client_id(string domain, string client, string? error)
    {
        var drive = OrganizationDrive.Create(Guid.NewGuid(), OrganizationDrive.Google);
        Assert.Equal(error, Record.Exception(() => drive.Configure(domain, client, "secret")) is DomainRuleException ex ? ex.Code : null);
    }

    [Theory]
    [InlineData("https://graph.microsoft.us", true)]
    [InlineData("http://graph.microsoft.com", false)]
    [InlineData("https://graph.microsoft.com/beta", false)]
    public void The_service_address_is_https_without_a_path(string url, bool valid) =>
        Assert.Equal(valid, new MicrosoftDriveSettings { GraphUrl = url }.Validate().Count == 0);
}
