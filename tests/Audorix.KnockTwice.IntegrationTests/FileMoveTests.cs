using System.Net;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 84: existing documents follow to the company drive and back.</summary>
public sealed partial class FileStoreTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Existing_documents_move_to_the_drive_and_back(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var drive = new FakeDrives();
        var clock = new AdjustableTime();
        await using var api = await StartMoveAsync(db, drive, clock);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var stores = $"/api/v1/organizations/{organization}/file-stores";
        var move = stores + "/move";
        var group = await GroupAsync(ana, organization, benId);
        var elsewhere = await GroupAsync(ana, await CreateOrganizationAsync(ana, (ben, "ben@example.org")), benId);
        byte[] Text(int i) => Encoding.ASCII.GetBytes($"%PDF-1.7 document {i}");

        var sent = await UploadAsync(ana, group, "sent.pdf", Text(1));
        await SendAsync(ana, group, "m1", sent);
        var deleted = await UploadAsync(ana, group, "deleted.pdf", Text(2));
        await SendAsync(ana, group, "m2", deleted);
        var message = await MessageAsync(ana, group, "m2");
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{group}/messages/{message}"));
        var unsent = await UploadAsync(ana, group, "unsent.pdf", Text(3));
        await UploadAsync(ana, group, "photo.png", TestFiles.Png());
        await UploadAsync(ana, elsewhere, "other.pdf", Text(4));

        // Nothing to move while there is no drive. Then only this organization's documents.
        Assert.Equal("file_move_nothing", await ErrorCodeAsync(await ana.PostAsync(move, new { })));
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, stores));
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(move)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync(move, new { })).StatusCode);
        var plan = await JsonAsync(await ana.GetAsync(move));
        Assert.Equal(("Chat files", 3L, 0L), (plan.GetProperty("target").GetString(), plan.GetProperty("files").GetInt64(), plan.GetProperty("tooLarge").GetInt64()));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        Assert.Equal("file_move_running", await ErrorCodeAsync(await ana.PostAsync(move, new { })));
        var store = (await JsonAsync(await ana.GetAsync(stores)))[0].GetProperty("id").GetGuid();
        Assert.Equal("file_move_running", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Delete, $"{stores}/{store}")));
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, stores)); // renewing the secret is fine

        // Unreachable: waits and says why, then goes on where it was.
        drive.Down = true;
        Assert.True(await MoveOnAsync(api));
        Assert.False(await MoveOnAsync(api));
        var latest = (await JsonAsync(await ana.GetAsync(move))).GetProperty("latest");
        Assert.Equal(("running", "company_storage_unavailable"), (latest.GetProperty("state").GetString(), latest.GetProperty("error").GetString()));
        drive.Down = false;
        clock.Offset += TimeSpan.FromMinutes(1);
        Assert.True(await MoveOnAsync(api));
        latest = (await JsonAsync(await ana.GetAsync(move))).GetProperty("latest");
        Assert.Equal(("done", 3L, 0), (latest.GetProperty("state").GetString(), latest.GetProperty("movedFiles").GetInt64(), latest.GetProperty("skipped").GetInt32()));
        Assert.Equal(JsonValueKind.Null, latest.GetProperty("error").ValueKind);
        Assert.Equal(3, drive.Files.Count);
        Assert.Equal(2, Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories).Length); // the picture and the other organization's
        Assert.Equal(Text(1), await (await ben.GetAsync($"/api/v1/attachments/{sent}/content")).Content.ReadAsByteArrayAsync(Ct));

        // The deleted message comes back with its file from the new place.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/conversations/{group}/messages/{message}/restore", new { }));
        Assert.Equal(Text(2), await (await ben.GetAsync($"/api/v1/attachments/{deleted}/content")).Content.ReadAsByteArrayAsync(Ct));

        // Back: a file changed there stays. Originals the drive does not let go are tried again.
        var changed = drive.Files.Single(f => f.Value.SequenceEqual(Text(3))).Key;
        drive.Files[changed] = Text(9);
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{stores}/{store}"));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        drive.ReadOnly = true;
        Assert.True(await MoveOnAsync(api));
        plan = await JsonAsync(await ana.GetAsync(move));
        latest = plan.GetProperty("latest");
        Assert.Equal((JsonValueKind.Null, 1L), (plan.GetProperty("target").ValueKind, plan.GetProperty("files").GetInt64()));
        Assert.Equal(("done", 2L, 1), (latest.GetProperty("state").GetString(), latest.GetProperty("movedFiles").GetInt64(), latest.GetProperty("skipped").GetInt32()));
        Assert.Equal(3, drive.Files.Count);
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync($"/api/v1/attachments/{sent}/content"));
        drive.ReadOnly = false;
        clock.Offset += TimeSpan.FromMinutes(2);
        Assert.Equal(3, await CleanUpAsync(api)); // also the copy that was planned while the drive was unreachable
        Assert.Equal(changed, Assert.Single(drive.Files).Key);
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await ben.GetAsync($"/api/v1/attachments/{unsent}/content")));
        await using var scope = api.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().StoredFileRemovals.AnyAsync(Ct));
    }

    [Fact]
    public async Task Whatever_happens_during_a_move_leaves_exactly_one_copy_or_none()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var drive = new FakeDrives();
        var clock = new AdjustableTime();
        await using var api = await StartMoveAsync(db, drive, clock, new() { ["Retention:DeletedMessageDays"] = "0", ["Retention:MessageDays"] = "30" });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var stores = $"/api/v1/organizations/{organization}/file-stores";
        var move = stores + "/move";
        var group = await GroupAsync(ana, organization, benId);
        for (var i = 0; i < 4; i++)
        {
            await SendAsync(ana, group, $"m{i}", await UploadAsync(ana, group, $"{i}.pdf", TestFiles.Pdf()));
        }

        int Local() => Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories).Length;
        async Task<string?> StateAsync() => (await JsonAsync(await ana.GetAsync(move))).GetProperty("latest").GetProperty("state").GetString();
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, stores));

        // Full: it ends with the reason.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        drive.Refuse(HttpStatusCode.InsufficientStorage);
        Assert.True(await MoveOnAsync(api));
        Assert.Equal("failed", await StateAsync());
        Assert.Equal((4, 0), (Local(), drive.Files.Count));

        // Stopped while a file is on its way: it stays where it was, and the copy goes.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        drive.Stored = async () => AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, move));
        Assert.True(await MoveOnAsync(api));
        Assert.Equal("stopped", await StateAsync());
        Assert.Equal((4, 0), (Local(), drive.Files.Count));

        // Deleted while on its way: gone in both places. The others move.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        var first = await MessageAsync(ana, group, "m0");
        drive.Stored = async () => AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{group}/messages/{first}"));
        Assert.True(await MoveOnAsync(api));
        Assert.Equal("done", await StateAsync());
        Assert.Equal((0, 3), (Local(), drive.Files.Count));

        // An emptied drive is not forgotten while originals still have to be deleted there.
        async Task<Guid> StoreAsync() => (await JsonAsync(await ana.GetAsync(stores)))[0].GetProperty("id").GetGuid();
        var store = await StoreAsync();
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{stores}/{store}"));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        drive.ReadOnly = true;
        Assert.True(await MoveOnAsync(api));
        Assert.Equal((3, 3), (Local(), drive.Files.Count));
        Assert.Equal("company_storage_unavailable", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Delete, $"{stores}/{store}")));
        Assert.Equal(store, await StoreAsync());
        drive.ReadOnly = false;
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{stores}/{store}"));
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync(stores))).GetArrayLength());
        Assert.Empty(drive.Files);
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, stores));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        Assert.True(await MoveOnAsync(api));

        // Deleting an organization ends its move.
        var other = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var otherStores = $"/api/v1/organizations/{other}/file-stores";
        await UploadAsync(ana, await GroupAsync(ana, other, benId), "last.pdf", TestFiles.Pdf());
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, otherStores));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(otherStores + "/move", new { }));
        var name = await NameAsync(ana, other);
        var kept = drive.Files.ToArray();
        drive.Stored = async () =>
        {
            AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{other}/delete", new { confirmName = name }));
            foreach (var file in kept)
            {
                drive.Files[file.Key] = file.Value; // The simulated library has one folder for everyone.
            }

            drive.Folders["F1"] = "folder";
        };
        Assert.True(await MoveOnAsync(api));
        Assert.Equal((0, 3), (Local(), drive.Files.Count));
        Assert.False(await MoveOnAsync(api));

        // Erased by retention while on its way back.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{stores}/{(await JsonAsync(await ana.GetAsync(stores)))[0].GetProperty("id").GetGuid()}"));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(move, new { }));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DataRetentionService>().ApplyAsync(DateTimeOffset.UtcNow.AddDays(31), Ct);
        }

        Assert.True(await MoveOnAsync(api));
        clock.Offset += TimeSpan.FromMinutes(1);
        await CleanUpAsync(api);
        Assert.Equal((0, 0), (Local(), drive.Files.Count));
    }

    private static Task<ChatXApiFactory> StartMoveAsync(TestDatabase db, FakeDrives drive, AdjustableTime clock, Dictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?>(extra ?? []) { ["Attachments:CleanupInterval"] = "01:00:00" };
        return StartAsync(db, settings, services =>
        {
            drive.Use(services);
            services.Remove(services.Single(s => s.ImplementationType?.Name == "FileMoveWorker")); // The test decides when.
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
    }

    private static async Task<bool> MoveOnAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FileMover>().RunAsync(Ct);
    }

    private static async Task<int> CleanUpAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<FileMover>().CleanUpAsync(100, Ct);
    }

    private static async Task<Guid> MessageAsync(ApiSession session, Guid conversation, string key) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/conversations/{conversation}/history"))).GetProperty("items").EnumerateArray()
            .Single(m => m.TryGetProperty("clientMessageId", out var c) && c.GetString() == key).GetProperty("id").GetGuid();
}
