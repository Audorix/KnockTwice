using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.IntegrationTests.Support;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>
/// Phase 71: shared pins for files, and the Release 3 gate check that deleted or revoked content
/// leaves search, the gallery and pins.
/// </summary>
public sealed class SharedPinsTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Dictionary<string, string?> FastIndexing = new() { ["Search:IndexInterval"] = "00:00:00.100" };

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Files_are_pinned_for_everyone_under_the_pin_rules(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        await BecomeContactsAsync(ana, anaId, carl, carlId);
        var direct = await DirectAsync(ana, benId);
        var (photo, _) = await ShareAsync(ana, direct, "photo.png", TestFiles.Png(1024), "image/png");
        var (plan, planMessage) = await ShareAsync(ana, direct, "plan.pdf", TestFiles.Pdf(), "application/pdf");

        // In a direct conversation either person pins; everyone sees it, with who pinned it.
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/files/{photo}/pin", new { pinned = true }));
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/files/{photo}/pin", new { pinned = true })); // again: no change
        var pins = (await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{direct}/pins/files"))).EnumerateArray().ToList();
        var pin = Assert.Single(pins);
        Assert.Equal((photo, "Ben", true), (pin.GetProperty("file").GetProperty("file").GetProperty("id").GetGuid(),
            pin.GetProperty("pinnedBy").GetProperty("displayName").GetString(), pin.GetProperty("file").GetProperty("pinned").GetBoolean()));

        // The gallery marks pinned files.
        var files = (await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{direct}/files"))).GetProperty("items").EnumerateArray()
            .ToDictionary(f => f.GetProperty("file").GetProperty("id").GetGuid(), f => f.GetProperty("pinned").GetBoolean());
        Assert.Equal((true, false), (files[photo], files[plan]));

        // Message pins and file pins are separate: pinning the message does not pin its file.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/messages/{planMessage}/pin", new { pinned = true }));
        Assert.Single((await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{direct}/pins/files"))).EnumerateArray());

        // A file from another conversation, or one that does not exist, cannot be pinned here.
        var withCarl = await DirectAsync(ana, carlId);
        var (elsewhere, _) = await ShareAsync(ana, withCarl, "secret.pdf", TestFiles.Pdf(), "application/pdf");
        Assert.Equal(HttpStatusCode.NotFound, (await ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/files/{elsewhere}/pin", new { pinned = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/files/{Guid.NewGuid()}/pin", new { pinned = true })).StatusCode);
        // Someone outside the conversation sees nothing.
        Assert.Equal(HttpStatusCode.NotFound, (await carl.GetAsync($"/api/v1/conversations/{direct}/pins/files")).StatusCode);

        // In a group only owners and administrators pin.
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Team", userIds = new[] { benId } }))).GetProperty("id").GetGuid();
        var (groupFile, _) = await ShareAsync(ana, group, "notes.pdf", TestFiles.Pdf(), "application/pdf");
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/files/{groupFile}/pin", new { pinned = true })).StatusCode);
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/files/{groupFile}/pin", new { pinned = true }));
        Assert.Single((await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{group}/pins/files"))).EnumerateArray());

        // Unpinning.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/files/{photo}/pin", new { pinned = false }));
        Assert.Empty((await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{direct}/pins/files"))).EnumerateArray());
    }

    [Fact]
    public async Task Message_and_file_pins_share_one_limit()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);
        var messages = $"/api/v1/conversations/{direct}/messages";
        for (var i = 0; i < 50; i++)
        {
            var id = (await JsonAsync(await ana.PostAsync(messages, new { clientMessageId = $"m{i}", body = $"Note {i}" }))).GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"{messages}/{id}/pin", new { pinned = true }));
        }

        var (file, _) = await ShareAsync(ana, direct, "plan.pdf", TestFiles.Pdf(), "application/pdf");
        var refused = await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/files/{file}/pin", new { pinned = true });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("too_many_pins", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>
    /// Release 3 gate: when a message is deleted, its text and file names leave search, its files leave
    /// the gallery and its pins go; someone removed from a conversation no longer finds or sees
    /// anything of it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Deleted_and_revoked_content_leaves_search_gallery_and_pins(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new(FastIndexing));
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Finance", userIds = new[] { benId } }))).GetProperty("id").GetGuid();

        var (report, reportMessage) = await ShareAsync(ana, group, "Quarterly-report.png", TestFiles.Png(1024), "image/png", "Quarterly numbers");
        var (budget, budgetMessage) = await ShareAsync(ana, group, "Budget-forecast.pdf", TestFiles.Pdf(), "application/pdf", "Budget forecast");
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/files/{report}/pin", new { pinned = true }));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/messages/{reportMessage}/pin", new { pinned = true }));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/files/{budget}/pin", new { pinned = true }));
        Assert.Equal(1, await WaitForSearchAsync(ben, "quarterly", 1));
        Assert.Equal(1, await WaitForSearchAsync(ben, "forecast", 1));

        // Deleting the message: search (text and file name), gallery, file pin, message pin and the file itself.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{group}/messages/{reportMessage}"));
        Assert.Equal(0, await WaitForSearchAsync(ben, "quarterly", 0));
        Assert.Equal(0, await WaitForSearchAsync(ben, "quarterly report png", 0));
        var gallery = (await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{group}/files?kind=media"))).GetProperty("items");
        Assert.Equal(0, gallery.GetArrayLength());
        Assert.Equal([budget], (await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{group}/pins/files"))).EnumerateArray()
            .Select(p => p.GetProperty("file").GetProperty("file").GetProperty("id").GetGuid()));
        Assert.Empty((await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{group}/pins"))).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/v1/attachments/{report}/content")).StatusCode);

        // Removing Ben from the group: he no longer finds its messages, nor sees its files or pins.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{group}/participants/{benId}"));
        Assert.Equal(0, await WaitForSearchAsync(ben, "forecast", 0));
        Assert.Equal(1, await WaitForSearchAsync(ana, "forecast", 1));
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/v1/conversations/{group}/files")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/v1/conversations/{group}/pins/files")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/v1/attachments/{budget}/content")).StatusCode);
        Assert.Equal(budgetMessage, (await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{group}/pins/files")))[0].GetProperty("file").GetProperty("messageId").GetGuid());
    }

    private static async Task<Guid> DirectAsync(ApiSession session, Guid otherId) =>
        (await JsonAsync(await session.PostAsync("/api/v1/conversations/direct", new { userId = otherId }))).GetProperty("id").GetGuid();

    private static async Task<(Guid Attachment, Guid Message)> ShareAsync(ApiSession session, Guid conversationId, string name, byte[] content, string type, string body = "")
    {
        var upload = await session.UploadAsync($"/api/v1/conversations/{conversationId}/attachments", name, content, type);
        AssertStatus(HttpStatusCode.Created, upload, await upload.Content.ReadAsStringAsync(Ct));
        var id = (await JsonAsync(upload)).GetProperty("id").GetGuid();
        var sent = await session.PostAsync($"/api/v1/conversations/{conversationId}/messages", new { clientMessageId = name, body, attachmentIds = new[] { id } });
        AssertStatus(HttpStatusCode.Created, sent, await sent.Content.ReadAsStringAsync(Ct));
        return (id, (await JsonAsync(sent)).GetProperty("id").GetGuid());
    }

    /// <summary>Indexing is asynchronous: waits until the search returns <paramref name="count"/> results, and returns the last count.</summary>
    private static async Task<int> WaitForSearchAsync(ApiSession session, string query, int count)
    {
        var found = -1;
        for (var i = 0; i < 100; i++)
        {
            var response = await session.GetAsync($"/api/v1/search?q={Uri.EscapeDataString(query)}");
            AssertStatus(HttpStatusCode.OK, response, await response.Content.ReadAsStringAsync(Ct));
            found = (await JsonAsync(response)).GetProperty("items").GetArrayLength();
            if (found == count)
            {
                return found;
            }

            await Task.Delay(100, Ct);
        }

        return found;
    }
}
