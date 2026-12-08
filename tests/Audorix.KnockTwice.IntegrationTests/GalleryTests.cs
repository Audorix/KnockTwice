using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.IntegrationTests.Support;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 68: the conversation gallery lists media or other files and leads back to the source message.</summary>
public sealed class GalleryTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Gallery_filters_media_and_files_and_points_back_to_the_message(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var conversation = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        var messages = $"/api/v1/conversations/{conversation}/messages";

        async Task<Guid> ShareAsync(string name, byte[] content, string type, Guid? threadRootId = null)
        {
            var upload = await ana.UploadAsync($"/api/v1/conversations/{conversation}/attachments", name, content, type);
            AssertStatus(HttpStatusCode.Created, upload, await upload.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            var id = (await JsonAsync(upload)).GetProperty("id").GetGuid();
            var sent = await JsonAsync(await ana.PostAsync(messages, new { clientMessageId = name, body = "", attachmentIds = new[] { id }, threadRootId }));
            return sent.GetProperty("id").GetGuid();
        }

        var root = (await JsonAsync(await ana.PostAsync(messages, new { clientMessageId = "root", body = "Photos from Friday" }))).GetProperty("id").GetGuid();
        var planMessage = await ShareAsync("plan.pdf", TestFiles.Pdf(), "application/pdf");
        var photoMessage = await ShareAsync("photo.png", TestFiles.Png(1024), "image/png");
        var clipMessage = await ShareAsync("clip.mp4", TestFiles.Mp4(), "video/mp4", threadRootId: root);

        static IEnumerable<string?> Names(JsonElement page) =>
            page.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("file").GetProperty("fileName").GetString());

        var all = await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{conversation}/files"));
        Assert.Equal(["clip.mp4", "photo.png", "plan.pdf"], Names(all));

        var media = await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{conversation}/files?kind=media"));
        Assert.Equal(["clip.mp4", "photo.png"], Names(media));
        Assert.Equal(["video", "image"], media.GetProperty("items").EnumerateArray().Select(f => f.GetProperty("file").GetProperty("kind").GetString()));

        // Each item leads back to its message; a thread reply kept out of the conversation names its thread.
        var clip = media.GetProperty("items")[0];
        Assert.Equal((clipMessage, root), (clip.GetProperty("messageId").GetGuid(), clip.GetProperty("threadRootId").GetGuid()));
        var photo = media.GetProperty("items")[1];
        Assert.Equal((photoMessage, JsonValueKind.Null), (photo.GetProperty("messageId").GetGuid(), photo.GetProperty("threadRootId").ValueKind));

        var files = await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{conversation}/files?kind=FILES"));
        Assert.Equal(["plan.pdf"], Names(files));
        Assert.Equal(planMessage, files.GetProperty("items")[0].GetProperty("messageId").GetGuid());

        // Paging keeps the filter: one media item per page.
        var firstMedia = await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{conversation}/files?kind=media&limit=1"));
        Assert.Equal(["clip.mp4"], Names(firstMedia));
        var cursor = Uri.EscapeDataString(firstMedia.GetProperty("nextCursor").GetString()!);
        var secondMedia = await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{conversation}/files?kind=media&limit=1&before={cursor}"));
        Assert.Equal(["photo.png"], Names(secondMedia));
        Assert.False(secondMedia.GetProperty("hasMore").GetBoolean());

        // A deleted message's file leaves the gallery.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{messages}/{photoMessage}"));
        Assert.Equal(["clip.mp4"], Names(await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{conversation}/files?kind=media"))));

        var invalid = await ben.GetAsync($"/api/v1/conversations/{conversation}/files?kind=pictures");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("file_kind_invalid", await invalid.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }
}
