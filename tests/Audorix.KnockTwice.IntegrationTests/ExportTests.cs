using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Audorix.KnockTwice.Application.Exports;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 79: exports of a conversation for its managers, which expire.</summary>
public sealed class ExportTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Dictionary<string, string?> Fast(params (string Key, string Value)[] more)
    {
        var settings = new Dictionary<string, string?> { ["Exports:PollInterval"] = "00:00:00.100" };
        foreach (var (key, value) in more)
        {
            settings[key] = value;
        }

        return settings;
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_manager_exports_what_they_can_read_and_only_they_can_download_it(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Fast());
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (eve, _) = await SignedInAsync(api, "eve@example.org", "Eve");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = eve;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Trip <b>", userIds = new[] { benId } }))).GetProperty("id").GetGuid();
        var path = $"/api/v1/conversations/{group}";
        var file = (await JsonAsync(await ben.UploadAsync($"{path}/attachments", "plan.pdf", TestFiles.Pdf(), "application/pdf"))).GetProperty("id").GetGuid();
        var plan = await SendAsync(ben, path, new { clientMessageId = "b1", body = "<script>alert(1)</script> the plan", attachmentIds = new[] { file } });
        await SendAsync(ana, path, new { clientMessageId = "a1", body = "Inside the thread", threadRootId = plan });
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{path}/messages/{plan}/reactions", new { emoji = "👍", reacted = true }));
        var secret = await SendAsync(ben, path, new { clientMessageId = "b2", body = "deleted secret" });
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"{path}/messages/{secret}"));

        // Members and strangers cannot export.
        Assert.False((await JsonAsync(await ben.GetAsync($"{path}/exports"))).GetProperty("canExport").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync($"{path}/exports", new { includeFiles = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.PostAsync($"{path}/exports", new { includeFiles = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.GetAsync($"{path}/exports")).StatusCode);
        Assert.Contains("time_zone_invalid", await (await ana.PostAsync($"{path}/exports", new { includeFiles = true, timeZone = "Mars/Base" })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("export_range_invalid", await ErrorCodeAsync(await ana.PostAsync($"{path}/exports",
            new { includeFiles = true, from = "2026-02-01T00:00:00Z", to = "2026-01-01T00:00:00Z" })));

        var id = await ExportAsync(ana, path, new { includeFiles = true, timeZone = "Europe/Madrid", language = "en" });
        var ready = await WaitAsync(ana, path, id, "ready");
        Assert.Equal((3, 1, 0), (ready.GetProperty("messages").GetInt32(), ready.GetProperty("files").GetInt32(), ready.GetProperty("skippedFiles").GetInt32()));
        Assert.Equal(7, (ready.GetProperty("expiresAtUtc").GetDateTimeOffset() - DateTimeOffset.UtcNow).TotalDays, 1);

        var download = await ana.GetAsync($"{path}/exports/{id}/content");
        AssertStatus(HttpStatusCode.OK, download);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(download.Headers.CacheControl?.NoStore);
        using var zip = new ZipArchive(new MemoryStream(await download.Content.ReadAsByteArrayAsync(Ct)));
        Assert.Equal(["conversation.html", "conversation.json", "files/0001-plan.pdf"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal(TestFiles.Pdf(), await BytesAsync(zip, "files/0001-plan.pdf"));
        var html = System.Text.Encoding.UTF8.GetString(await BytesAsync(zip, "conversation.html"));
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt; the plan", html, StringComparison.Ordinal);
        Assert.Contains("files/0001-plan.pdf", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("deleted secret", html, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(await BytesAsync(zip, "conversation.json"));
        Assert.DoesNotContain("deleted secret", json.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("@example.org", json.RootElement.GetRawText(), StringComparison.Ordinal);
        var entries = json.RootElement.GetProperty("entries").EnumerateArray().ToList();
        var exportedPlan = entries.Single(e => e.GetProperty("id").GetGuid() == plan);
        Assert.Equal(("Ben", "files/0001-plan.pdf", "Ana"), (exportedPlan.GetProperty("author").GetProperty("name").GetString(),
            exportedPlan.GetProperty("files")[0].GetProperty("path").GetString(), exportedPlan.GetProperty("reactions")[0].GetProperty("people")[0].GetProperty("name").GetString()));
        Assert.Contains(entries, e => e.TryGetProperty("threadRootId", out var root) && root.GetGuid() == plan);
        Assert.True(entries.Single(e => e.GetProperty("id").GetGuid() == secret).TryGetProperty("deletedAtUtc", out _));
        Assert.DoesNotContain(entries, e => e.GetProperty("kind").GetString() == "exported");

        // Everyone in the group sees that it was exported; nobody else gets the export.
        var history = (await JsonAsync(await ben.GetAsync($"{path}/history"))).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("Ana", history.Single(e => e.GetProperty("kind").GetString() == "exported").GetProperty("actor").GetProperty("displayName").GetString());
        Assert.Empty((await JsonAsync(await ben.GetAsync($"{path}/exports"))).GetProperty("items").EnumerateArray());
        Assert.Equal("export_not_found", await ErrorCodeAsync(await ben.GetAsync($"{path}/exports/{id}/content")));
        Assert.Equal(HttpStatusCode.NotFound, (await ben.SendAsync(HttpMethod.Delete, $"{path}/exports/{id}")).StatusCode);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().AuditEntries.CountAsync(a => a.Action == "conversation.exported" && a.ActorUserId == anaId, Ct));
        }

        // Without files they are listed, not included. A period without messages gives an empty export.
        var plain = await ExportAsync(ana, path, new { includeFiles = false });
        Assert.Equal(0, (await WaitAsync(ana, path, plain, "ready")).GetProperty("files").GetInt32());
        using (var small = await OpenAsync(ana, path, plain))
        {
            Assert.Equal(2, small.Entries.Count);
            Assert.Contains("not_requested", System.Text.Encoding.UTF8.GetString(await BytesAsync(small, "conversation.json")), StringComparison.Ordinal);
        }

        var old = await ExportAsync(ana, path, new { includeFiles = true, to = "2020-01-01T00:00:00Z" });
        Assert.Equal(0, (await WaitAsync(ana, path, old, "ready")).GetProperty("messages").GetInt32());

        // Erasing removes the stored copy (one original file is left).
        foreach (var export in new[] { id, plain, old })
        {
            AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/exports/{export}"));
        }

        Assert.Equal("export_not_found", await ErrorCodeAsync(await ana.GetAsync($"{path}/exports/{id}/content")));
        Assert.Single(StoredFiles(api));

        // Losing access to the conversation ends the download.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{path}/participants/{benId}", new { role = "owner" }));
        var last = await ExportAsync(ana, path, new { includeFiles = false });
        await WaitAsync(ana, path, last, "ready");
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"{path}/leave"));
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"{path}/exports/{last}/content")).StatusCode);
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/exports/{last}"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Exports_respect_the_join_the_period_and_the_size_limit_and_expire(string provider)
    {
        var clock = new AdjustableTime();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Fast(("Exports:MaxFileBytes", "3000")), services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        await BecomeContactsAsync(ana, anaId, carl, carlId);
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Team", userIds = new[] { benId } }))).GetProperty("id").GetGuid();
        var path = $"/api/v1/conversations/{group}";
        await SendAsync(ana, path, new { clientMessageId = "a1", body = "before Carl" });
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{path}/participants", new { userIds = new[] { carlId } }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{path}/participants/{carlId}", new { role = "administrator" }));
        var files = new List<Guid>();
        foreach (var name in new[] { "one.png", "two.png" })
        {
            files.Add((await JsonAsync(await ana.UploadAsync($"{path}/attachments", name, TestFiles.Png(2000), "image/png"))).GetProperty("id").GetGuid());
        }

        await SendAsync(ana, path, new { clientMessageId = "a2", body = "with pictures", attachmentIds = files });
        var middle = DateTimeOffset.UtcNow;
        clock.Offset = TimeSpan.FromHours(1);
        await SendAsync(ana, path, new { clientMessageId = "a3", body = "an hour later" });

        // Carl gets nothing from before joining; the second picture no longer fits.
        var carls = await ExportAsync(carl, path, new { includeFiles = true });
        var ready = await WaitAsync(carl, path, carls, "ready");
        Assert.Equal((2, 1, 1), (ready.GetProperty("messages").GetInt32(), ready.GetProperty("files").GetInt32(), ready.GetProperty("skippedFiles").GetInt32()));
        using (var zip = await OpenAsync(carl, path, carls))
        {
            var text = System.Text.Encoding.UTF8.GetString(await BytesAsync(zip, "conversation.json"));
            Assert.DoesNotContain("before Carl", text, StringComparison.Ordinal);
            Assert.Contains("size_limit", text, StringComparison.Ordinal);
        }

        var period = await ExportAsync(ana, path, new { includeFiles = false, from = middle.AddMinutes(30) });
        await WaitAsync(ana, path, period, "ready");
        using (var zip = await OpenAsync(ana, path, period))
        {
            var text = System.Text.Encoding.UTF8.GetString(await BytesAsync(zip, "conversation.json"));
            Assert.Contains("an hour later", text, StringComparison.Ordinal);
            Assert.DoesNotContain("with pictures", text, StringComparison.Ordinal);
        }

        // Carl deletes the account: that export goes at the next cleanup. Ana's goes after 7 days.
        Assert.Equal(4, StoredFiles(api).Length);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAccountErasure>().EraseAsync(carlId, clock.GetUtcNow(), Ct);
            await scope.ServiceProvider.GetRequiredService<ConversationExportService>().PurgeAsync(100, Ct);
        }

        Assert.Equal(3, StoredFiles(api).Length);
        clock.Offset = TimeSpan.FromDays(7) + TimeSpan.FromHours(2);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ConversationExportService>();
            Assert.Empty((await service.ListAsync(anaId, group, Ct)).Items);
            await service.PurgeAsync(100, Ct);
            Assert.False(await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().ConversationExports.AnyAsync(Ct));
        }

        Assert.Equal(2, StoredFiles(api).Length);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Support_agents_export_website_conversations_and_exports_go_with_the_organization(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Fast());
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var org = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        const string shop = "https://shop.example";
        var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}",
            new { title = "Chat", allowedOrigins = new[] { shop }, responderIds = new[] { anaId }, allowAnonymous = true, enabled = true }));
        using var visitor = api.CreateHttpsClient();
        var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = shop, language = "en" }, Ct));
        visitor.DefaultRequestHeaders.Authorization = new("Bearer", session.GetProperty("token").GetString());
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "q1", body = "Where is my order?" }, Ct));
        var id = (await JsonAsync(await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct))).GetProperty("conversationId").GetGuid();
        var path = $"/api/v1/conversations/{id}";
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/support/conversations/{id}/notes", new { body = "internal remark" }));

        // The visitor and members outside support cannot; the agent can, without the internal notes.
        Assert.False((await visitor.PostAsJsonAsync($"{path}/exports", new { includeFiles = true }, Ct)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.PostAsync($"{path}/exports", new { includeFiles = true })).StatusCode);
        Assert.True((await JsonAsync(await ana.GetAsync($"{path}/exports"))).GetProperty("canExport").GetBoolean());
        var export = await ExportAsync(ana, path, new { includeFiles = true, language = "es-ES" });
        await WaitAsync(ana, path, export, "ready");
        using (var zip = await OpenAsync(ana, path, export))
        {
            var text = System.Text.Encoding.UTF8.GetString(await BytesAsync(zip, "conversation.html"));
            Assert.Contains("Where is my order?", text, StringComparison.Ordinal);
            Assert.Contains("lang=\"es\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("internal remark", text + System.Text.Encoding.UTF8.GetString(await BytesAsync(zip, "conversation.json")), StringComparison.Ordinal);
        }

        Assert.Single(StoredFiles(api));
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{org}/delete", new { confirmName = "Acme" }));
        Assert.Empty(StoredFiles(api));
    }

    [Fact]
    public async Task One_export_per_conversation_at_a_time_and_ten_in_all()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new() { ["Exports:PollInterval"] = "01:00:00" });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        for (var i = 0; i < 10; i++)
        {
            var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = $"G{i}", userIds = new[] { benId } }))).GetProperty("id").GetGuid();
            await ExportAsync(ana, $"/api/v1/conversations/{group}", new { includeFiles = false });
            Assert.Equal("export_in_progress", await ErrorCodeAsync(await ana.PostAsync($"/api/v1/conversations/{group}/exports", new { includeFiles = false })));
        }

        // Either person may export a direct chat; Ana already has ten.
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        Assert.Equal("too_many_exports", await ErrorCodeAsync(await ana.PostAsync($"/api/v1/conversations/{direct}/exports", new { includeFiles = false })));
        var bens = await ExportAsync(ben, $"/api/v1/conversations/{direct}", new { includeFiles = false });
        Assert.Equal("export_not_ready", await ErrorCodeAsync(await ben.GetAsync($"/api/v1/conversations/{direct}/exports/{bens}/content")));
    }

    private static string[] StoredFiles(ChatXApiFactory api) => Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories);

    private static async Task<Guid> SendAsync(ApiSession session, string path, object body)
    {
        var sent = await session.PostAsync($"{path}/messages", body);
        AssertStatus(HttpStatusCode.Created, sent, await sent.Content.ReadAsStringAsync(Ct));
        return (await JsonAsync(sent)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> ExportAsync(ApiSession session, string path, object body)
    {
        var response = await session.PostAsync($"{path}/exports", body);
        AssertStatus(HttpStatusCode.Accepted, response, await response.Content.ReadAsStringAsync(Ct));
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> WaitAsync(ApiSession session, string path, Guid id, string status)
    {
        JsonElement export = default;
        for (var i = 0; i < 300; i++)
        {
            export = (await JsonAsync(await session.GetAsync($"{path}/exports"))).GetProperty("items").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id);
            if (export.GetProperty("status").GetString() == status)
            {
                return export;
            }

            await Task.Delay(100, Ct);
        }

        Assert.Fail($"The export is still {export.GetProperty("status").GetString()}.");
        return default;
    }

    private static async Task<ZipArchive> OpenAsync(ApiSession session, string path, Guid id)
    {
        var response = await session.GetAsync($"{path}/exports/{id}/content");
        AssertStatus(HttpStatusCode.OK, response);
        return new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Ct)));
    }

    private static async Task<byte[]> BytesAsync(ZipArchive zip, string name)
    {
        await using var stream = zip.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, Ct);
        return copy.ToArray();
    }
}
