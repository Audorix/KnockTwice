using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.Application.Widgets;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 80: importing a Slack export: dry run, report, matching, retries without duplicates.</summary>
public sealed class ImportTests
{
    private const long Start = 1_600_000_000;

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Dictionary<string, string?> Fast(params (string Key, string Value)[] more)
    {
        var settings = new Dictionary<string, string?> { ["Imports:PollInterval"] = "00:00:00.100" };
        foreach (var (key, value) in more)
        {
            settings[key] = value;
        }

        return settings;
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_owner_checks_an_export_and_imports_it_once(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Fast());
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (eve, _) = await SignedInAsync(api, "eve@example.org", "Eve");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = eve;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var path = $"/api/v1/organizations/{organization}/imports";
        var workspace = await WorkspaceAsync(ana, organization);
        await ana.PostAsync($"/api/v1/organizations/{organization}/workspaces/{workspace}/members", new { userId = benId });
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/organizations/{organization}/workspaces/{workspace}/channels", new { name = "general", visibility = "public" }));

        // Eve has an account here, but not in this organization: she is a stranger to the import.
        var zip = Zip(
            ("users.json", """
            [{"id":"U1","profile":{"display_name":"ana.s","email":"ANA@example.org"}},{"id":"U2","profile":{"display_name":"ben.s","email":"ben@example.org"}},
             {"id":"U3","profile":{"display_name":"Eve S","email":"eve@example.org"}}]
            """),
            ("channels.json", """[{"id":"C1","name":"general","created":1599999000,"members":["U1","U2","U3"]},{"id":"C2","name":"old-stuff","is_archived":true,"members":["U1"]}]"""),
            ("groups.json", """[{"id":"G1","name":"secret","members":["U1"]}]"""),
            ("dms.json", """[{"id":"D1"}]"""),
            ("D1/2020-09-13.json", Day((1, "U1", "private words", null))),
            ("general/2020-09-13.json", $$"""
            [{"type":"message","user":"U2","text":"Hello <@U3>","ts":"{{Start + 1}}.000100"},
             {"type":"message","user":"U3","text":"*Hi* Ben","ts":"{{Start + 2}}.000100","files":[{"name":"plan.pdf"}]},
             {"type":"message","user":"U1","text":"In the thread","ts":"{{Start + 3}}.000100","thread_ts":"{{Start + 1}}.000100"},
             {"type":"message","subtype":"channel_join","user":"U3","text":"joined","ts":"{{Start + 4}}.000100"},
             {"type":"message","subtype":"tombstone","ts":"{{Start + 5}}.000100"},
             {"type":"message","user":"U2","text":"{{new string('x', 20500)}}","ts":"{{Start + 6}}.000100"}]
            """),
            ("old-stuff/2020-09-13.json", Day((7, "U1", "Old", null))),
            ("secret/2020-09-13.json", Day((8, "U1", "Secret", null))));

        // Only owners; strangers do not learn that the organization exists.
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.UploadAsync(path, "slack.zip", zip)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.UploadAsync(path, "slack.zip", zip)).StatusCode);
        Assert.Contains("import_not_slack_export", await (await ana.UploadAsync(path, "x.zip", TestFiles.Pdf())).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var conversations = await CountAsync(api, d => d.Conversations);
        var events = await CountAsync(api, d => d.ConversationEvents);
        var accounts = await CountAsync(api, d => d.Users);
        var id = await UploadedAsync(ana, path, zip);
        var item = await WaitAsync(ana, path, id, "checked");
        var report = item.GetProperty("report");

        // The dry run changes nothing but says everything.
        Assert.Equal((conversations, events, accounts), (await CountAsync(api, d => d.Conversations), await CountAsync(api, d => d.ConversationEvents), await CountAsync(api, d => d.Users)));
        Assert.Equal((3, 2, 1, "Eve S"), (report.GetProperty("people").GetInt32(), report.GetProperty("matchedPeople").GetInt32(),
            report.GetProperty("directConversations").GetInt32(), report.GetProperty("unmatched")[0].GetString()));
        var general = report.GetProperty("channels").EnumerateArray().Single(c => c.GetProperty("id").GetString() == "C1");
        Assert.Equal((4, "new", 1, 1, 1), (general.GetProperty("messages").GetInt32(), general.GetProperty("state").GetString(),
            general.GetProperty("skipped").GetProperty("deleted").GetInt32(), general.GetProperty("skipped").GetProperty("file").GetInt32(),
            general.GetProperty("skipped").GetProperty("system").GetInt32()));
        Assert.Contains(report.GetProperty("skipped").EnumerateArray(), s => s.GetProperty("detail").GetString() == "plan.pdf");

        Assert.Contains("import_channels_invalid", await (await ana.PostAsync($"{path}/{id}/start", new { workspaceId = workspace, channelIds = new[] { "D1" } })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync($"{path}/{id}/start", new { workspaceId = workspace, channelIds = new[] { "C1" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.PostAsync($"{path}/{id}/start", new { workspaceId = Guid.NewGuid(), channelIds = new[] { "C1" } })).StatusCode);
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{path}/{id}/start", new { workspaceId = workspace, channelIds = new[] { "C1", "C2", "G1" } }));
        var completed = await WaitAsync(ana, path, id, "completed");
        Assert.Equal((6, 6), (completed.GetProperty("doneMessages").GetInt32(), completed.GetProperty("totalMessages").GetInt32()));
        Guid Here(string source) => completed.GetProperty("report").GetProperty("channels").EnumerateArray().Single(c => c.GetProperty("id").GetString() == source)
            .GetProperty("conversationId").GetGuid();

        // Ben was in the Slack channel: he sees all of it, with nothing unread, under real and old names.
        var channel = $"/api/v1/conversations/{Here("C1")}";
        var history = (await JsonAsync(await ben.GetAsync($"{channel}/history"))).GetProperty("items").EnumerateArray().OrderBy(e => e.GetProperty("sequence").GetInt64()).ToList();
        var hello = history.Single(e => Body(e) == "Hello @Eve S");
        Assert.Equal((benId, "slack", DateTimeOffset.FromUnixTimeSeconds(Start + 1)), (hello.GetProperty("actor").GetProperty("id").GetGuid(),
            hello.GetProperty("importedFrom").GetString(), hello.GetProperty("createdAtUtc").GetDateTimeOffset().AddMicroseconds(-100)));
        Assert.Equal("Eve S", history.Single(e => Body(e) == "**Hi** Ben\n📎 plan.pdf").GetProperty("actor").GetProperty("displayName").GetString());
        Assert.Equal(2, history.Count(e => Body(e)?.StartsWith("xxx", StringComparison.Ordinal) == true));
        Assert.Equal("Ana", history.Single(e => e.GetProperty("kind").GetString() == "imported").GetProperty("actor").GetProperty("displayName").GetString());
        var thread = await JsonAsync(await ben.GetAsync($"{channel}/messages/{hello.GetProperty("id").GetGuid()}/thread"));
        Assert.Equal("In the thread", Body(thread.GetProperty("items").EnumerateArray().Single()));

        var (generalId, oldId) = (Here("C1"), Here("C2"));

        // Private stays private, archived stays archived, direct messages stay out.
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/v1/conversations/{Here("G1")}/history")).StatusCode);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            Assert.Equal("general-2", (await data.Conversations.SingleAsync(c => c.Id == generalId, Ct)).Title);
            Assert.NotNull((await data.Conversations.SingleAsync(c => c.Id == oldId, Ct)).ArchivedAtUtc);
            Assert.False(await data.ConversationEvents.AnyAsync(e => e.Body!.Contains("private words"), Ct));
            Assert.Equal(accounts + 1, await data.Users.CountAsync(Ct));
            Assert.All(await data.ConversationParticipants.Where(p => p.ConversationId == generalId).ToListAsync(Ct), p => Assert.Contains(p.UserId, new[] { anaId, benId }));
            Assert.Equal(1, await data.AuditEntries.CountAsync(a => a.Action == "organization.import_completed" && a.ActorUserId == anaId, Ct));
        }

        // The same file again: nothing is left to import.
        var again = await UploadedAsync(ana, path, zip);
        var second = await WaitAsync(ana, path, again, "checked");
        Assert.All(second.GetProperty("report").GetProperty("channels").EnumerateArray(), c => Assert.Equal("imported", c.GetProperty("state").GetString()));
        Assert.Contains("import_channels_invalid", await (await ana.PostAsync($"{path}/{again}/start", new { workspaceId = workspace, channelIds = new[] { "C1" } })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Deleting imports keeps finished channels; files are gone.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/{again}"));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/{id}"));
        Assert.Equal("import_not_found", await ErrorCodeAsync(await ana.GetAsync($"{path}/{id}")));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync($"{channel}/history"));

        // The organization takes everything with it, stand-ins included.
        await UploadedAsync(ana, path, zip);
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{organization}/delete", new { confirmName = "Acme" }));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            Assert.Equal((0, 0, 0), (await data.WorkspaceImports.CountAsync(Ct), await data.ImportedChannels.CountAsync(Ct), await data.ImportedPeople.CountAsync(Ct)));
            Assert.False(await data.UserProfiles.AnyAsync(p => p.DisplayName == "Eve S", Ct));
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_failed_import_continues_without_duplicates(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var broken = new Switch();
        await using var api = await StartAsync(db, Fast(), services =>
        {
            var original = services.Last(s => s.ServiceType == typeof(IVisitorAccounts)).ImplementationType!;
            services.RemoveAll<IVisitorAccounts>();
            services.AddScoped<IVisitorAccounts>(p => new Failing((IVisitorAccounts)ActivatorUtilities.CreateInstance(p, original), broken));
        });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var organization = await CreateOrganizationAsync(ana);
        var path = $"/api/v1/organizations/{organization}/imports";
        var workspace = await WorkspaceAsync(ana, organization);

        // The first 200 are saved; the author of the last ones cannot be created.
        var zip = Zip(
            ("users.json", """[{"id":"U1","profile":{"display_name":"Ana","email":"ana@example.org"}},{"id":"U2","profile":{"display_name":"Late"}}]"""),
            ("channels.json", """[{"id":"C1","name":"long","members":["U1"]}]"""),
            ("long/2020-09-13.json", Day(Enumerable.Range(1, 450).Select(i => (i, i > 300 ? "U2" : "U1", $"message {i}", i == 350 ? (int?)5 : null)).ToArray())));
        var id = await UploadedAsync(ana, path, zip);
        await WaitAsync(ana, path, id, "checked");
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{path}/{id}/start", new { workspaceId = workspace, channelIds = new[] { "C1" } }));
        var elsewhere = await CreateOrganizationAsync(ana);
        Assert.Equal("import_unfinished", await ErrorCodeAsync(await ana.UploadAsync($"/api/v1/organizations/{elsewhere}/imports", "slack.zip", zip)));
        Assert.Equal("import_in_progress", await ErrorCodeAsync(await ana.UploadAsync(path, "slack.zip", zip)));
        var failed = await WaitAsync(ana, path, id, "failed");
        Assert.Equal(("import_failed", 200, "partial"), (failed.GetProperty("errorCode").GetString(), failed.GetProperty("doneMessages").GetInt32(),
            failed.GetProperty("report").GetProperty("channels")[0].GetProperty("state").GetString()));
        Assert.Equal(200, await CountAsync(api, d => d.ConversationEvents.Where(e => e.ImportedFrom == "slack")));
        Assert.Equal(0, await CountAsync(api, d => d.ConversationParticipants.Where(p => d.ImportedChannels.Any(c => c.ConversationId == p.ConversationId))));

        broken.Off = true;
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{path}/{id}/retry"));
        var completed = await WaitAsync(ana, path, id, "completed");
        Assert.Equal(450, completed.GetProperty("doneMessages").GetInt32());
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            var bodies = await data.ConversationEvents.Where(e => e.ImportedFrom == "slack").OrderBy(e => e.Sequence).Select(e => e.Body).ToListAsync(Ct);
            Assert.Equal(Enumerable.Range(1, 450).Select(i => $"message {i}"), bodies);

            // A reply in a later batch finds the thread of an earlier one.
            var root = await data.ConversationEvents.SingleAsync(e => e.Body == "message 5", Ct);
            Assert.Equal(root.Id, (await data.ConversationEvents.SingleAsync(e => e.Body == "message 350", Ct)).ThreadRootId);
            Assert.Equal(1, await data.ImportedPeople.CountAsync(Ct));
        }

        // Finished: the file is erased soon.
        await UntilAsync(async () => await CountAsync(api, d => d.WorkspaceImports.Where(i => i.StorageKey != null)) == 0);
        Assert.Equal("import_not_ready", await ErrorCodeAsync(await ana.PostAsync($"{path}/{id}/retry")));
    }

    [Fact]
    public async Task Deleting_a_failed_import_removes_what_it_left_and_the_limits_hold()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, Fast(("Imports:MaxFileBytes", "60000")), services =>
        {
            services.RemoveAll<IVisitorAccounts>();
            services.AddScoped<IVisitorAccounts>(_ => new Failing(null, new Switch()));
        });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var organization = await CreateOrganizationAsync(ana);
        var path = $"/api/v1/organizations/{organization}/imports";
        var noise = new byte[70000];
        new Random(1).NextBytes(noise);
        Assert.Equal("import_too_large", await ErrorCodeAsync(await ana.UploadAsync(path, "slack.zip", noise)));

        var id = await UploadedAsync(ana, path, Zip(
            ("users.json", """[{"id":"U1","profile":{"email":"ana@example.org"}}]"""), ("channels.json", """[{"id":"C1","name":"general"}]"""),
            ("general/2020-09-13.json", Day(Enumerable.Range(1, 250).Select(i => (i, i > 200 ? "U2" : "U1", $"m {i}", (int?)null)).ToArray()))));
        await WaitAsync(ana, path, id, "checked");
        AssertStatus(HttpStatusCode.Accepted, await ana.PostAsync($"{path}/{id}/start", new { workspaceId = await WorkspaceAsync(ana, organization), channelIds = new[] { "C1" } }));
        await WaitAsync(ana, path, id, "failed");
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/{id}"));
        Assert.Equal(0, await CountAsync(api, d => d.ConversationEvents.Where(e => e.ImportedFrom != null)));
        Assert.Equal((0, 0), (await CountAsync(api, d => d.ImportedChannels), await CountAsync(api, d => d.WorkspaceImports)));
        Assert.Equal(0, await CountAsync(api, d => d.Conversations.Where(c => c.Title == "general")));
    }

    private sealed class Switch
    {
        public volatile bool Off;
    }

    private sealed class Failing(IVisitorAccounts? inner, Switch broken) : IVisitorAccounts
    {
        public Task CreateAsync(Guid userId, string displayName, string language, CancellationToken cancellationToken) =>
            broken.Off ? inner!.CreateAsync(userId, displayName, language, cancellationToken) : throw new InvalidOperationException("Not now.");

        public Task RenameAsync(Guid userId, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static string? Body(JsonElement entry) => Find(entry, "body");

    private static string? Find(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Day(params (int At, string User, string Text, int? Thread)[] messages) => JsonSerializer.Serialize(messages.Select(m => new Dictionary<string, string?>
    {
        ["type"] = "message",
        ["user"] = m.User,
        ["text"] = m.Text,
        ["ts"] = $"{Start + m.At}.000100",
        ["thread_ts"] = m.Thread is { } t ? $"{Start + t}.000100" : null,
    }));

    private static byte[] Zip(params (string Name, string Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static async Task<Guid> WorkspaceAsync(ApiSession session, Guid organization) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/organizations/{organization}/workspaces")))[0].GetProperty("id").GetGuid();

    private static async Task<Guid> UploadedAsync(ApiSession session, string path, byte[] zip)
    {
        var response = await session.UploadAsync(path, "slack.zip", zip, "application/zip");
        AssertStatus(HttpStatusCode.Accepted, response, await response.Content.ReadAsStringAsync(Ct));
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> WaitAsync(ApiSession session, string path, Guid id, string status)
    {
        JsonElement item = default;
        await UntilAsync(async () =>
        {
            item = await JsonAsync(await session.GetAsync($"{path}/{id}"));
            return item.GetProperty("status").GetString() == status;
        });
        return item;
    }

    private static async Task UntilAsync(Func<Task<bool>> done)
    {
        for (var i = 0; i < 300; i++)
        {
            if (await done())
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        Assert.Fail("The import did not get there in time.");
    }

    private static async Task<int> CountAsync<T>(ChatXApiFactory api, Func<ChatXDbContext, IQueryable<T>> what)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await what(scope.ServiceProvider.GetRequiredService<ChatXDbContext>()).CountAsync(Ct);
    }
}
