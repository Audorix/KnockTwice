using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.IntegrationTests.Support;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>The conversation list a page at a time (Phase 22), in the same order as the full list.</summary>
public sealed class ConversationListPageTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_personal_archive_is_reversible_and_messages_that_notify_bring_it_back(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Team", userIds = new[] { benId } }))).GetProperty("id").GetGuid();
        var n = 0;
        async Task<Guid> SendAsync(ApiSession from, Guid conversation, object? extra = null)
        {
            var body = new Dictionary<string, object?> { ["clientMessageId"] = $"m{++n}", ["body"] = $"Message {n}" };
            foreach (var p in extra?.GetType().GetProperties() ?? [])
            {
                body[p.Name] = p.GetValue(extra);
            }

            var sent = await from.PostAsync($"/api/v1/conversations/{conversation}/messages", body);
            AssertStatus(HttpStatusCode.Created, sent);
            return (await JsonAsync(sent)).GetProperty("id").GetGuid();
        }

        async Task ArchiveAsync(Guid conversation, bool archived = true) => Assert.Equal(archived,
            (await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{conversation}/archived", new { archived }))).GetProperty("personallyArchived").GetBoolean());
        async Task<(List<Guid> List, List<Guid> Archive, int Count)> ListsAsync(ApiSession session)
        {
            var list = await JsonAsync(await session.GetAsync("/api/v1/conversations/page"));
            var archive = await JsonAsync(await session.GetAsync("/api/v1/conversations/page?archived=true"));
            static List<Guid> Ids(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
            return (Ids(list), Ids(archive), list.GetProperty("archivedCount").GetInt32());
        }

        async Task AssertArchivedAsync(bool archived, Guid conversation) => Assert.Equal(archived, (await ListsAsync(ana)).Archive.Contains(conversation));

        // Archiving is personal, unpins, loses nothing and is undone.
        var hello = await SendAsync(ben, direct);
        Assert.Single((await JsonAsync(await ana.GetAsync("/api/v1/activity/needs-reply"))).EnumerateArray());
        await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/pinned", new { pinned = true });
        await ArchiveAsync(direct);
        var (list, archive, count) = await ListsAsync(ana);
        Assert.Equal([group], list);
        Assert.Equal([direct], archive);
        Assert.Equal(1, count);
        Assert.Equal((2, 0), ((await ListsAsync(ben)).List.Count, (await ListsAsync(ben)).Count));
        Assert.Empty((await JsonAsync(await ana.GetAsync("/api/v1/activity/needs-reply"))).EnumerateArray());
        var all = (await JsonAsync(await ana.GetAsync("/api/v1/conversations"))).EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == direct);
        Assert.Equal((true, false), (all.GetProperty("personallyArchived").GetBoolean(), all.GetProperty("pinned").GetBoolean()));
        Assert.Contains(hello.ToString(), await (await ana.GetAsync($"/api/v1/conversations/{direct}/history")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        await ArchiveAsync(direct, archived: false);
        Assert.Equal(2, (await ListsAsync(ana)).List.Count);

        // A new message brings it back, for the person it notifies and for whoever writes.
        await ArchiveAsync(direct);
        await SendAsync(ben, direct);
        await AssertArchivedAsync(false, direct);
        await ArchiveAsync(direct);
        await SendAsync(ana, direct);
        await AssertArchivedAsync(false, direct);

        // Mentions only: messages leave it archived, a mention does not. Nothing: it stays.
        async Task LevelAsync(string level) => AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/settings", new { notificationLevel = level }));
        await LevelAsync("mentions");
        await ArchiveAsync(group);
        await SendAsync(ben, group);
        await AssertArchivedAsync(true, group);
        await SendAsync(ben, group, new { mentionUserIds = new[] { anaId }, body = "@Ana please look" });
        await AssertArchivedAsync(false, group);
        await LevelAsync("nothing");
        await ArchiveAsync(group);
        await SendAsync(ben, group, new { mentionUserIds = new[] { anaId }, body = "@Ana please look" });
        await AssertArchivedAsync(true, group);

        // Replies kept in a thread bring it back only for people who follow the thread.
        await ArchiveAsync(group, archived: false);
        await LevelAsync("all");
        var bens = await SendAsync(ben, group);
        var anas = await SendAsync(ana, group);
        await ArchiveAsync(group);
        await SendAsync(ben, group, new { threadRootId = bens });
        await AssertArchivedAsync(true, group);
        await SendAsync(ben, group, new { threadRootId = anas });
        await AssertArchivedAsync(false, group);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Pages_cover_the_full_list_in_order(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _ = ana;
        foreach (var name in new[] { "Ben", "Carl", "Dana" })
        {
            var (other, otherId) = await SignedInAsync(api, $"{name.ToLowerInvariant()}@example.org", name);
            using var __ = other;
            await BecomeContactsAsync(ana, anaId, other, otherId);
            AssertStatus(HttpStatusCode.Created, await ana.PostAsync("/api/v1/conversations/direct", new { userId = otherId }));
        }

        var full = (await JsonAsync(await ana.GetAsync("/api/v1/conversations"))).EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(3, full.Count);

        var first = await JsonAsync(await ana.GetAsync("/api/v1/conversations/page?limit=2"));
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        var cursor = first.GetProperty("nextCursor").GetString()!;
        var second = await JsonAsync(await ana.GetAsync($"/api/v1/conversations/page?limit=2&after={Uri.EscapeDataString(cursor)}"));
        Assert.False(second.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, second.GetProperty("nextCursor").ValueKind);

        var paged = first.GetProperty("items").EnumerateArray().Concat(second.GetProperty("items").EnumerateArray())
            .Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(full, paged);

        // Redesign 2026-11: the newest message is in the list (plain text), and pins are personal.
        var dana = full[0];
        var sent = await JsonAsync(await ana.PostAsync($"/api/v1/conversations/{dana}/messages", new { clientMessageId = "p1", body = "**Ready** for review" }));
        var listed = (await JsonAsync(await ana.GetAsync("/api/v1/conversations/page"))).GetProperty("items").EnumerateArray().First(c => c.GetProperty("id").GetGuid() == dana);
        var last = listed.GetProperty("lastMessage");
        Assert.Equal(("Ready for review", "Ana", false), (last.GetProperty("excerpt").GetString(), last.GetProperty("author").GetProperty("displayName").GetString(), last.GetProperty("deleted").GetBoolean()));
        Assert.False(listed.GetProperty("pinned").GetBoolean());

        // A deleted newest message is shown as deleted, without its text.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete,$"/api/v1/conversations/{dana}/messages/{sent.GetProperty("id").GetGuid()}"));
        var afterDelete = (await JsonAsync(await ana.GetAsync("/api/v1/conversations/page"))).GetProperty("items").EnumerateArray()
            .First(c => c.GetProperty("id").GetGuid() == dana).GetProperty("lastMessage");
        Assert.Equal((true, JsonValueKind.Null), (afterDelete.GetProperty("deleted").GetBoolean(), afterDelete.GetProperty("excerpt").ValueKind));

        var pinned = await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{full[2]}/pinned", new { pinned = true }));
        Assert.True(pinned.GetProperty("pinned").GetBoolean());
        var afterPin = (await JsonAsync(await ana.GetAsync("/api/v1/conversations"))).EnumerateArray().ToDictionary(c => c.GetProperty("id").GetGuid(), c => c.GetProperty("pinned").GetBoolean());
        Assert.Equal([false, false, true], full.Select(id => afterPin[id]));
        Assert.False((await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{full[2]}/pinned", new { pinned = false }))).GetProperty("pinned").GetBoolean());

        // Shared files (redesign 2026-11): newest first, a page at a time; deleted messages' files are gone.
        var shared = full[1];
        var files = new List<Guid>();
        foreach (var (name, n) in new[] { ("plan.pdf", 1), ("chart.png", 2), ("notes.pdf", 3) })
        {
            var upload = await ana.UploadAsync($"/api/v1/conversations/{shared}/attachments", name, name.EndsWith(".png", StringComparison.Ordinal) ? TestFiles.Png(1024) : TestFiles.Pdf(),
                name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "application/pdf");
            AssertStatus(HttpStatusCode.Created, upload, await upload.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            files.Add((await JsonAsync(upload)).GetProperty("id").GetGuid());
            AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{shared}/messages", new { clientMessageId = $"f{n}", body = "", attachmentIds = new[] { files[^1] } }));
        }

        var firstPage = await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{shared}/files?limit=2"));
        Assert.Equal(["notes.pdf", "chart.png"], firstPage.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("file").GetProperty("fileName").GetString()));
        Assert.Equal("Ana", firstPage.GetProperty("items")[0].GetProperty("author").GetProperty("displayName").GetString());
        var older = await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{shared}/files?limit=2&before={Uri.EscapeDataString(firstPage.GetProperty("nextCursor").GetString()!)}"));
        Assert.Equal(["plan.pdf"], older.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("file").GetProperty("fileName").GetString()));
        Assert.False(older.GetProperty("hasMore").GetBoolean());

        var newestMessage = firstPage.GetProperty("items")[0].GetProperty("messageId").GetGuid();
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{shared}/messages/{newestMessage}"));
        Assert.Equal(2, (await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{shared}/files"))).GetProperty("items").GetArrayLength());

        // The default page holds everything here; nonsense cursors are refused.
        Assert.Equal(3, (await JsonAsync(await ana.GetAsync("/api/v1/conversations/page"))).GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await ana.GetAsync("/api/v1/conversations/page?after=nonsense")).StatusCode);
    }
}
