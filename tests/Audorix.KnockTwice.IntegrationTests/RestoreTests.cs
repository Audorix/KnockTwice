using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Application.Messaging;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 78: deleted messages and their files can be restored for a while, then they are erased.</summary>
public sealed class RestoreTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Whoever_deleted_a_message_restores_it_with_its_files_mentions_and_thread(string provider)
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
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Team", userIds = new[] { benId, carlId } }))).GetProperty("id").GetGuid();
        var path = $"/api/v1/conversations/{group}";
        var upload = await ben.UploadAsync($"{path}/attachments", "plan.pdf", TestFiles.Pdf(), "application/pdf");
        AssertStatus(HttpStatusCode.Created, upload);
        var file = (await JsonAsync(upload)).GetProperty("id").GetGuid();
        async Task<Guid> SendAsync(ApiSession from, object body)
        {
            var sent = await from.PostAsync($"{path}/messages", body);
            AssertStatus(HttpStatusCode.Created, sent, await sent.Content.ReadAsStringAsync(Ct));
            return (await JsonAsync(sent)).GetProperty("id").GetGuid();
        }

        async Task<JsonElement> EntryAsync(ApiSession session, Guid id) =>
            (await JsonAsync(await session.GetAsync($"{path}/history"))).GetProperty("items").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id);
        async Task<List<JsonElement>> DeletedAsync(ApiSession session)
        {
            var response = await JsonAsync(await session.GetAsync($"{path}/deleted-messages"));
            Assert.Equal(30, response.GetProperty("windowDays").GetInt32());
            return response.GetProperty("items").EnumerateArray().ToList();
        }

        var plan = await SendAsync(ben, new { clientMessageId = "b1", body = "@Carl secret plan", attachmentIds = new[] { file }, mentionUserIds = new[] { carlId } });
        var before = await EntryAsync(carl, plan);
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"{path}/messages/{plan}"));

        // Deleted for everyone at once: no text, no file, no mention. Only Ben sees what is kept.
        foreach (var session in new[] { ana, ben, carl })
        {
            Assert.DoesNotContain("secret plan", await (await session.GetAsync($"{path}/history")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.NotFound, (await session.GetAsync($"/api/v1/attachments/{file}/content")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await session.GetAsync($"/api/v1/attachments/{file}")).StatusCode);
        }

        Assert.Empty((await JsonAsync(await ana.GetAsync($"{path}/files"))).GetProperty("items").EnumerateArray());
        Assert.Empty(await DeletedAsync(ana));
        Assert.Empty(await DeletedAsync(carl));
        var kept = Assert.Single(await DeletedAsync(ben));
        Assert.Equal(("@Carl secret plan", "plan.pdf", "Ben"), (kept.GetProperty("body").GetString(),
            kept.GetProperty("attachments")[0].GetProperty("fileName").GetString(), kept.GetProperty("author").GetProperty("displayName").GetString()));
        Assert.Equal(30, (kept.GetProperty("restorableUntilUtc").GetDateTimeOffset() - kept.GetProperty("deletedAtUtc").GetDateTimeOffset()).TotalDays, 3);
        foreach (var session in new[] { ana, carl })
        {
            Assert.Equal("message_not_restorable", await ErrorCodeAsync(await session.PostAsync($"{path}/messages/{plan}/restore")));
            Assert.Equal("message_not_restorable", await ErrorCodeAsync(await session.SendAsync(HttpMethod.Delete, $"{path}/deleted-messages/{plan}")));
        }

        // Restored in place, for everyone, as a newer version.
        var restored = await ben.PostAsync($"{path}/messages/{plan}/restore");
        AssertStatus(HttpStatusCode.OK, restored);
        var after = await EntryAsync(carl, plan);
        Assert.Equal(("@Carl secret plan", before.GetProperty("sequence").GetInt64()), (after.GetProperty("body").GetString(), after.GetProperty("sequence").GetInt64()));
        Assert.Equal(before.GetProperty("version").GetInt32() + 2, after.GetProperty("version").GetInt32());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("deletedAtUtc").ValueKind);
        Assert.Equal(carlId, Assert.Single(after.GetProperty("mentions").GetProperty("userIds").EnumerateArray()).GetGuid());
        AssertStatus(HttpStatusCode.OK, await carl.GetAsync($"/api/v1/attachments/{file}/content"));
        Assert.Empty(await DeletedAsync(ben));
        Assert.Equal("message_not_restorable", await ErrorCodeAsync(await ben.PostAsync($"{path}/messages/{plan}/restore")));

        // A manager's removal: the manager restores it, the author cannot.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/messages/{plan}"));
        Assert.Empty(await DeletedAsync(ben));
        Assert.Equal("message_not_restorable", await ErrorCodeAsync(await ben.PostAsync($"{path}/messages/{plan}/restore")));
        Assert.Single(await DeletedAsync(ana));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{path}/messages/{plan}/restore"));

        // The thread's reply count follows.
        var reply = await SendAsync(ben, new { clientMessageId = "b2", body = "In the thread", threadRootId = plan });
        async Task<int> RepliesAsync() => (await EntryAsync(ana, plan)).GetProperty("thread") is { ValueKind: JsonValueKind.Object } t ? t.GetProperty("replyCount").GetInt32() : 0;
        Assert.Equal(1, await RepliesAsync());
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"{path}/messages/{reply}"));
        Assert.Equal(0, await RepliesAsync());
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"{path}/messages/{reply}/restore"));
        Assert.Equal(1, await RepliesAsync());

        // Erased for good on request: nothing to restore, and the bytes are gone.
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"{path}/messages/{plan}"));
        Assert.Single(Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories));
        AssertStatus(HttpStatusCode.NoContent, await ben.SendAsync(HttpMethod.Delete, $"{path}/deleted-messages/{plan}"));
        Assert.Empty(await DeletedAsync(ben));
        Assert.Equal("message_not_restorable", await ErrorCodeAsync(await ben.PostAsync($"{path}/messages/{plan}/restore")));
        Assert.Empty(Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories));

        // Someone who left the group cannot reach what they deleted there.
        var last = await SendAsync(carl, new { clientMessageId = "c1", body = "Bye" });
        AssertStatus(HttpStatusCode.NoContent, await carl.SendAsync(HttpMethod.Delete, $"{path}/messages/{last}"));
        AssertStatus(HttpStatusCode.NoContent, await carl.PostAsync($"{path}/leave"));
        Assert.Equal(HttpStatusCode.NotFound, (await carl.GetAsync($"{path}/deleted-messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await carl.PostAsync($"{path}/messages/{last}/restore")).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task After_the_window_or_with_the_account_the_text_and_files_are_erased(string provider)
    {
        var clock = new AdjustableTime();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new() { ["Attachments:CleanupInterval"] = "01:00:00" }, services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        async Task<Guid> DeleteOneAsync(ApiSession session, string name)
        {
            var file = (await JsonAsync(await session.UploadAsync($"/api/v1/conversations/{direct}/attachments", $"{name}.pdf", TestFiles.Pdf(), "application/pdf"))).GetProperty("id").GetGuid();
            var id = (await JsonAsync(await session.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = name, body = name, attachmentIds = new[] { file } }))).GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.NoContent, await session.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{direct}/messages/{id}"));
            return id;
        }

        var anas = await DeleteOneAsync(ana, "from-ana");
        await DeleteOneAsync(ben, "from-ben");
        async Task<(int Purged, int Kept, int Files)> CleanUpAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            var purged = await scope.ServiceProvider.GetRequiredService<MessagingService>().PurgeDeletedAsync(100, Ct);
            await scope.ServiceProvider.GetRequiredService<AttachmentService>().CleanUpAsync(100, Ct);
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            Assert.Equal(await data.DeletedMessages.CountAsync(Ct), await data.Attachments.CountAsync(a => a.Status == AttachmentStatus.Retained, Ct));
            return (purged, await data.DeletedMessages.CountAsync(Ct), Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories).Length);
        }

        Assert.Equal((0, 2, 2), await CleanUpAsync());

        // Ben deletes the account: what Ben deleted cannot be restored by anyone, so it goes at once.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAccountErasure>().EraseAsync(benId, clock.GetUtcNow(), Ct);
        }

        Assert.Equal((0, 1, 1), await CleanUpAsync());

        // On day 29 it is still kept; after day 30 it can neither be restored nor read again.
        clock.Offset = TimeSpan.FromDays(29);
        Assert.Equal((0, 1, 1), await CleanUpAsync());
        clock.Offset = TimeSpan.FromDays(30) + TimeSpan.FromMinutes(5);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var messaging = scope.ServiceProvider.GetRequiredService<MessagingService>();
            Assert.Empty(await messaging.ListDeletedAsync(anaId, direct, Ct));
            Assert.Equal("message_not_restorable", (await Assert.ThrowsAsync<ResourceNotFoundException>(() => messaging.RestoreAsync(anaId, direct, anas, Ct))).Code);
        }

        Assert.Equal((1, 0, 0), await CleanUpAsync());
        Assert.Equal((0, 0, 0), await CleanUpAsync());
    }
}
