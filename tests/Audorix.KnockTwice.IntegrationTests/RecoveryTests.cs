using System.Net;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Recovery;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 87: reported backups, the warning about them, and checking a restored copy.</summary>
public sealed class RecoveryTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Administrators_see_backups_and_are_warned_once_until_a_good_one_comes(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new AdjustableTime();
        await using var api = await StartAsync(db, new() { ["Identity:SessionLifetime"] = "90.00:00:00", ["Backup:MaxAge"] = "1.00:00:00" }, services =>
        {
            services.Remove(services.Single(s => s.ImplementationType?.Name == "BackupWarningWorker")); // The test decides when.
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
        var (admin, adminId) = await SignedInAsync(api, "admin@example.org", "Admin");
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = admin;
        using var _2 = ana;
        await AdministrationTests.GrantAsync(api, adminId, Roles.InstallationAdministrator);
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.GetAsync("/api/v1/admin/recovery")).StatusCode);

        // Before the first report nothing is expected.
        Assert.Equal(("unknown", "unknown"), await StatesAsync(admin));
        clock.Offset = TimeSpan.FromDays(3);
        Assert.Equal(0, await WarnAsync(api));

        await RunAsync(api, s => s.ReportBackupAsync(true, database: true, files: true, "nightly\njob", Ct));
        Assert.Equal(("good", "good"), await StatesAsync(admin));
        Assert.Equal(0, await WarnAsync(api));

        // Only the database is backed up from now on. The files' backup is overdue after a day.
        clock.Offset += TimeSpan.FromHours(20);
        await RunAsync(api, s => s.ReportBackupAsync(true, database: true, files: false, null, Ct));
        clock.Offset += TimeSpan.FromHours(5);
        Assert.Equal(("good", "overdue"), await StatesAsync(admin));
        api.Emails.Fail = true;
        Assert.Equal(1, await WarnAsync(api)); // Email does not work: tried again.
        api.Emails.Fail = false;
        Assert.Equal(1, await WarnAsync(api));
        Assert.Equal(0, await WarnAsync(api));
        Assert.Contains("stored files", Assert.Single(api.Emails.To("admin@example.org", "backup-warning")).TextBody, StringComparison.Ordinal);
        Assert.Empty(api.Emails.To("ana@example.org", "backup-warning"));

        // Every night fails: still one email for each part.
        for (var night = 0; night < 3; night++)
        {
            await RunAsync(api, s => s.ReportBackupAsync(false, database: true, files: true, "disk full", Ct));
            await WarnAsync(api);
            clock.Offset += TimeSpan.FromDays(1);
        }

        Assert.Equal(2, api.Emails.To("admin@example.org", "backup-warning").Count);
        var body = await JsonAsync(await admin.GetAsync("/api/v1/admin/recovery"));
        Assert.Equal(("failed", "disk full"), (body.GetProperty("database").GetProperty("state").GetString(), body.GetProperty("database").GetProperty("note").GetString()));
        Assert.True(body.GetProperty("database").GetProperty("lastGoodAtUtc").GetDateTimeOffset() < body.GetProperty("database").GetProperty("lastReportAtUtc").GetDateTimeOffset());

        await RunAsync(api, s => s.ReportBackupAsync(true, database: true, files: true, null, Ct));
        Assert.Equal(("good", "good"), await StatesAsync(admin));
        clock.Offset += TimeSpan.FromDays(2);
        Assert.Equal(2, await WarnAsync(api)); // A new problem.
        Assert.Equal(4, api.Emails.To("admin@example.org", "backup-warning").Count);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_restored_copy_is_checked_completely_and_not_changed(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var organization = await FillAsync(api);

        var good = await VerifyAsync(api);
        Assert.True(good.Succeeded, JsonSerializer.Serialize(good.Problems));
        Assert.Empty(good.Problems);
        Assert.Equal((2, 1, 2), (good.Accounts, good.Organizations, good.Files));
        Assert.True(good.DataUntilUtc > DateTimeOffset.UtcNow.AddMinutes(-5));

        // A lost file, a changed one, access without membership, and a secret whose key is gone.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            var keys = await context.Attachments.OrderBy(a => a.FileName).Select(a => a.StorageKey).ToListAsync(Ct);
            File.Delete(Path.Combine(api.StorageRoot, keys[0]));
            var changed = Path.Combine(api.StorageRoot, keys[1]);
            var bytes = await File.ReadAllBytesAsync(changed, Ct);
            bytes[^1] ^= 1;
            await File.WriteAllBytesAsync(changed, bytes, Ct);
            var ben = await context.Users.Where(u => u.Email == "ben@example.org").Select(u => u.Id).SingleAsync(Ct);
            Assert.Equal(1, await context.OrganizationMembers.Where(m => m.OrganizationId == organization && m.UserId == ben)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, Domain.Organizations.MembershipStatus.Revoked), Ct));
            await context.DataProtectionKeys.ExecuteDeleteAsync(Ct);
            if (provider == "PostgreSql")
            {
                await context.Database.ExecuteSqlRawAsync(
                    "ALTER TABLE organization_members DROP CONSTRAINT fk_organization_members_organizations_organization_id; DROP INDEX ix_attachments_storage_key;", Ct);
            }
        }

        var bad = await VerifyAsync(api);
        Assert.False(bad.Succeeded);
        var problems = bad.Problems.ToDictionary(p => p.Code, p => p.Count);
        Assert.Equal((1, 1, 1, 1), (problems[RestoreProblems.FilesMissing], problems[RestoreProblems.FilesChanged],
            problems[RestoreProblems.WorkspaceAccessWithoutMembership], problems[RestoreProblems.SecretsUnreadable]));
        Assert.Equal(provider == "PostgreSql" ? 2 : 0, problems.GetValueOrDefault(RestoreProblems.SchemaIncomplete));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().DataProtectionKeys.CountAsync(Ct)); // It made no new key.
        }

        // Without the files at all.
        Directory.Delete(api.StorageRoot, recursive: true);
        Assert.Equal(2, (await VerifyAsync(api)).Problems.Single(p => p.Code == RestoreProblems.FilesMissing).Count);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Operator_commands_report_backups_and_check_a_copy(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var other = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        await FillAsync(api);
        var file = Path.Combine(api.StorageRoot, "..", $"restore-{Guid.NewGuid():N}.json");
        Dictionary<string, string?> Environment(TestDatabase target) => new()
        {
            ["Database__Provider"] = provider,
            ["Database__ConnectionString"] = target.ConnectionString,
            ["Storage__Local__Path"] = api.StorageRoot,
        };

        try
        {
            foreach (var wrong in new[] { new[] { "report-backup" }, ["report-backup", "maybe"], ["report-backup", "ok", "photos"], ["report-restore"] })
            {
                Assert.Equal(64, (await CommandLineTests.RunApiAsync(wrong, Environment(db))).ExitCode);
            }

            Assert.Equal(0, (await CommandLineTests.RunApiAsync(["report-backup", "failed", "files", "disk full"], Environment(db))).ExitCode);
            var checkedCopy = await CommandLineTests.RunApiAsync(["verify-restore", file], Environment(db));
            Assert.True(checkedCopy.ExitCode == 0, checkedCopy.Output);
            Assert.Contains("The restored copy is complete", checkedCopy.Output, StringComparison.Ordinal);

            // A result belongs to its installation. An empty database is not a restored copy.
            Assert.Equal(3, (await CommandLineTests.RunApiAsync(["verify-restore"], Environment(other))).ExitCode);
            Assert.Equal(0, (await CommandLineTests.RunApiAsync(["migrate"], Environment(other))).ExitCode);
            Assert.Equal(3, (await CommandLineTests.RunApiAsync(["report-restore", file], Environment(other))).ExitCode);
            Assert.Equal(3, (await CommandLineTests.RunApiAsync(["report-restore", file + ".missing"], Environment(db))).ExitCode);
            Assert.Equal(0, (await CommandLineTests.RunApiAsync(["report-restore", file], Environment(db))).ExitCode);
        }
        finally
        {
            File.Delete(file);
        }

        await using var scope = api.Services.CreateAsyncScope();
        var status = await scope.ServiceProvider.GetRequiredService<RecoveryService>().GetAsync(Ct);
        Assert.Equal((BackupState.Unknown, BackupState.Failed, "disk full"), (status.Database.State, status.Files.State, status.Files.Last!.Note));
        Assert.True(status.LastRestoreCheck!.Succeeded);
    }

    // ---- Helpers ---

    /// <summary>An organization with a workspace, two people, two files and a stored secret.</summary>
    private static async Task<Guid> FillAsync(ChatXApiFactory api)
    {
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await AdministrationTests.GrantAsync(api, anaId, Roles.InstallationAdministrator);
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var workspaceResponse = await ana.PostAsync($"/api/v1/organizations/{organization}/workspaces", new { name = "Team" });
        AssertStatus(HttpStatusCode.Created, workspaceResponse);
        var workspace = (await JsonAsync(workspaceResponse)).GetProperty("id").GetGuid();
        var added = await ana.PostAsync($"/api/v1/organizations/{organization}/workspaces/{workspace}/members", new { userId = benId });
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync(Ct));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/organizations/{organization}/webhooks", new { name = "CRM", url = "https://receiver.example/hook", events = new[] { "case.created" } }));
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var conversation = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        foreach (var name in new[] { "a.txt", "b.txt" })
        {
            var upload = await ana.UploadAsync($"/api/v1/conversations/{conversation}/attachments", name, Encoding.UTF8.GetBytes("Content of " + name), "text/plain");
            Assert.True(upload.IsSuccessStatusCode, await upload.Content.ReadAsStringAsync(Ct));
        }

        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{conversation}/messages", new { clientMessageId = "1", body = "Hello" }));
        return organization;
    }

    private static async Task<(string?, string?)> StatesAsync(ApiSession admin)
    {
        var body = await JsonAsync(await admin.GetAsync("/api/v1/admin/recovery"));
        return (body.GetProperty("database").GetProperty("state").GetString(), body.GetProperty("files").GetProperty("state").GetString());
    }

    private static async Task RunAsync(ChatXApiFactory api, Func<RecoveryService, Task> action)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<RecoveryService>());
    }

    private static async Task<int> WarnAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<RecoveryService>().WarnAsync(Ct)).Count;
    }

    private static async Task<RestoreResult> VerifyAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRestoreVerifier>().VerifyAsync(new Progress<long>(), Ct);
    }
}
