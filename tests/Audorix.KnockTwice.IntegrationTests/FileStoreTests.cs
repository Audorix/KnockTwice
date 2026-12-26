using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 83: documents in an organization's own SharePoint library or Google shared drive, against simulated services.</summary>
public sealed partial class FileStoreTests
{
    private const string App = "11111111-2222-3333-4444-555555555555";
    private const string Library = "https://contoso.sharepoint.com/sites/Team/Chat%20files/Forms/AllItems.aspx";
    private const string SharedDrive = "https://drive.google.com/drive/folders/0ASharedDrive1";

    private static readonly RSA ServiceKey = RSA.Create(2048);

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Documents_go_to_SharePoint_and_follow_the_conversations_rules(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var drive = new FakeDrives();
        await using var api = await StartAsync(db, new() { ["Attachments:CleanupInterval"] = "01:00:00" }, drive.Use);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (eve, _) = await SignedInAsync(api, "eve@example.org", "Eve");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = eve;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var stores = $"/api/v1/organizations/{organization}/file-stores";
        var group = await GroupAsync(ana, organization, benId);
        var before = await UploadAsync(ana, group, "before.pdf", TestFiles.Pdf());

        // Only owners and administrators, only a place the app can really use, and no secret comes back.
        Assert.Equal(HttpStatusCode.Forbidden, (await SharePointAsync(ben, stores)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.GetAsync(stores)).StatusCode);
        Assert.Contains("file_store_address_invalid", await TextAsync(await SharePointAsync(ana, stores, "http://contoso.sharepoint.com/sites/Team/Chat")), StringComparison.Ordinal);
        Assert.Contains("file_store_address_invalid", await TextAsync(await SharePointAsync(ana, stores, "https://contoso.sharepoint.com/sites/Team")), StringComparison.Ordinal);
        Assert.Equal("file_store_not_found", await ErrorCodeAsync(await SharePointAsync(ana, stores, "https://contoso.sharepoint.com/sites/Other/Chat")));
        Assert.Contains("drive_secret_required", await TextAsync(await SharePointAsync(ana, stores, secret: null)), StringComparison.Ordinal);
        Assert.Equal("drive_setup_invalid", await ErrorCodeAsync(await SharePointAsync(ana, stores, secret: "wrong")));
        drive.ReadOnly = true;
        Assert.Equal("file_store_access_denied", await ErrorCodeAsync(await SharePointAsync(ana, stores)));
        drive.ReadOnly = false;
        Assert.Equal(0, (await JsonAsync(await ana.GetAsync(stores))).GetArrayLength());
        var chosen = await SharePointAsync(ana, stores);
        var text = await TextAsync(chosen);
        AssertStatus(HttpStatusCode.OK, chosen, text);
        Assert.DoesNotContain("app-secret", text, StringComparison.Ordinal);
        Assert.Contains("Chat files", text, StringComparison.Ordinal);
        Assert.Empty(drive.Files);

        // New documents go there under a name that says nothing; pictures and earlier files do not.
        var bytes = TestFiles.Pdf();
        var pdf = await UploadAsync(ana, group, "Salaries 2027.pdf", bytes);
        await UploadAsync(ana, group, "photo.png", TestFiles.Png());
        var stored = Assert.Single(drive.Files);
        Assert.Equal(bytes, stored.Value);
        Assert.Matches("^[0-9a-f]{32}$", stored.Key);
        await SendAsync(ana, group, "m1", pdf);
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"/api/v1/attachments/{before}/content"));

        // Access is the conversation's, whoever may open the library.
        var file = $"/api/v1/attachments/{pdf}/content";
        var opened = await ben.GetAsync(file);
        AssertStatus(HttpStatusCode.OK, opened);
        Assert.Equal(bytes, await opened.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await eve.GetAsync(file)));

        // Changed there, past our checks: not handed out.
        drive.Files[stored.Key] = Encoding.ASCII.GetBytes("%PDF-1.7 something else entirely, but quite harmless");
        Assert.Equal("attachment_changed", await ErrorCodeAsync(await ben.GetAsync(file)));
        drive.Files[stored.Key] = bytes[..^1];
        Assert.Equal("attachment_changed", await ErrorCodeAsync(await ben.GetAsync(file)));
        drive.Files[stored.Key] = bytes;

        // Unreachable or full: refused with the reason and nothing stored elsewhere. Pictures still work.
        drive.Expire();
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync(file));
        drive.Refuse(HttpStatusCode.TooManyRequests);
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync(file));
        drive.Down = true;
        var refused = await ana.UploadAsync($"/api/v1/conversations/{group}/attachments", "x.pdf", bytes);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "company_storage_unavailable"), (refused.StatusCode, await ErrorCodeAsync(refused)));
        Assert.Equal("company_storage_unavailable", await ErrorCodeAsync(await ben.GetAsync(file)));
        await UploadAsync(ana, group, "photo2.png", TestFiles.Png());
        drive.Down = false;
        drive.Refuse(HttpStatusCode.InsufficientStorage);
        Assert.Equal("company_storage_full", await ErrorCodeAsync(await ana.UploadAsync($"/api/v1/conversations/{group}/attachments", "x.pdf", bytes)));

        // Deleting the message keeps the file for the restore window; restoring needs no new upload.
        var message = (await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{group}/history"))).GetProperty("items").EnumerateArray()
            .Single(m => m.TryGetProperty("clientMessageId", out var c) && c.GetString() == "m1").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{group}/messages/{message}"));
        Assert.Contains(stored.Key, drive.Files.Keys);
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/conversations/{group}/messages/{message}/restore", new { }));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync(file));

        // Old messages expire with their files, also here. While the drive refuses, they stay.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IMessageRetentionStore>();
            var kept = Assert.Single(await store.ListAttachmentKeysAsync([message], Ct));
            Assert.StartsWith("drive:", kept.File.Provider, StringComparison.Ordinal);
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            Assert.DoesNotContain("app-secret", (await data.OrganizationFileStores.SingleAsync(Ct)).ProtectedCredential, StringComparison.Ordinal);

            // The failed uploads left nothing to clean up at the provider and do not block others.
            await scope.ServiceProvider.GetRequiredService<AttachmentService>().CleanUpAsync(100, Ct);
            Assert.False(await data.Attachments.AnyAsync(a => a.Status == AttachmentStatus.Deleted && !a.ContentRemoved, Ct));
        }

        // Stopping: new documents go to the normal storage, earlier ones stay readable.
        var id = (await JsonAsync(await ana.GetAsync(stores)))[0].GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{stores}/{id}"));
        var after = await UploadAsync(ana, group, "after.pdf", bytes);
        Assert.Single(drive.Files);
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync(file));
        var listed = Assert.Single((await JsonAsync(await ana.GetAsync(stores))).EnumerateArray());
        Assert.Equal((false, 1L), (listed.GetProperty("active").GetBoolean(), listed.GetProperty("files").GetInt64()));

        // Choosing it again needs no secret; the person who set it up can leave.
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, stores, secret: null));
        Assert.Single((await JsonAsync(await ana.GetAsync(stores))).EnumerateArray());
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"/api/v1/attachments/{after}/content"));

        // Deleting the organization removes the app's folder there, and a drive that refuses does not stop it.
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{organization}/delete", new { confirmName = await NameAsync(ana, organization) }));
        Assert.Empty(drive.Files);
        Assert.Empty(drive.Folders);
    }

    [Fact]
    public async Task Documents_go_to_a_shared_drive_and_to_the_trash_when_the_app_may_not_delete()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var drive = new FakeDrives();
        await using var api = await StartAsync(db, new() { ["Attachments:CleanupInterval"] = "01:00:00" }, drive.Use);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var other = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var stores = $"/api/v1/organizations/{organization}/file-stores";
        var group = await GroupAsync(ana, organization, benId);
        Task<HttpResponseMessage> Google(string address, string? key) => ana.SendAsync(HttpMethod.Put, stores, new { provider = "google", address, credential = key });
        var json = JsonSerializer.Serialize(new { type = "service_account", private_key_id = "k1", private_key = ServiceKey.ExportPkcs8PrivateKeyPem(), client_email = "app@demo.iam.gserviceaccount.com" });

        Assert.Contains("file_store_key_invalid", await TextAsync(await Google(SharedDrive, "{\"type\":\"service_account\"}")), StringComparison.Ordinal);
        Assert.Contains("file_store_address_invalid", await TextAsync(await Google("https://drive.example.com/drive/folders/0ASharedDrive1", json)), StringComparison.Ordinal);
        Assert.Equal("file_store_not_found", await ErrorCodeAsync(await Google("https://drive.google.com/drive/folders/1SomeFolderElse", json)));
        drive.MayDelete = false;
        var chosen = await Google(SharedDrive, json);
        var text = await TextAsync(chosen);
        AssertStatus(HttpStatusCode.OK, chosen, text);
        Assert.DoesNotContain("PRIVATE KEY", text, StringComparison.Ordinal);
        Assert.Single(drive.Trash);

        var bytes = TestFiles.Pdf();
        var pdf = await UploadAsync(ana, group, "plan.pdf", bytes);
        await SendAsync(ana, group, "g1", pdf);
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync($"/api/v1/attachments/{pdf}/content"));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var part = await scope.ServiceProvider.GetRequiredService<AttachmentService>().OpenAsync(benId, pdf, new ByteRange(5, 4), Ct);
            var read = new MemoryStream();
            await using (part.Content)
            {
                await part.Content.CopyToAsync(read, Ct);
            }

            Assert.Equal(bytes[5..9], read.ToArray());
        }

        // A forwarded copy goes where the other organization keeps its files.
        var elsewhere = await GroupAsync(ana, other, benId);
        var message = (await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{group}/history"))).GetProperty("items").EnumerateArray()
            .Single(m => m.TryGetProperty("clientMessageId", out var c) && c.GetString() == "g1").GetProperty("id").GetGuid();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var (anaId, data) = ((await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Attachments.SingleAsync(a => a.Id == pdf, Ct)).OwnerUserId, scope.ServiceProvider.GetRequiredService<ChatXDbContext>());
            var copy = Assert.Single(await scope.ServiceProvider.GetRequiredService<AttachmentService>().CopyForForwardAsync(anaId, message, elsewhere, Ct));
            Assert.Equal("Local", (await data.Attachments.SingleAsync(a => a.Id == copy, Ct)).StorageProvider);
            Assert.Single(drive.Files);
        }

        // An unsent upload that is removed goes to the trash of the shared drive.
        var unsent = await UploadAsync(ana, group, "draft.pdf", bytes);
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/attachments/{unsent}"));
        Assert.Equal(2, drive.Trash.Count);
        Assert.Single(drive.Files);

        // A refusing drive does not hold up deleting the organization.
        drive.Down = true;
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync($"/api/v1/organizations/{organization}/delete", new { confirmName = await NameAsync(ana, organization) }));
    }

    [Fact]
    public async Task Message_retention_waits_for_a_drive_that_refuses_and_clears_everything_else()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var drive = new FakeDrives();
        await using var api = await StartAsync(db, new() { ["Attachments:CleanupInterval"] = "01:00:00", ["Retention:MessageDays"] = "30" }, drive.Use);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, $"/api/v1/organizations/{organization}/file-stores"));
        var group = await GroupAsync(ana, organization, benId);
        await SendAsync(ana, group, "pdf", await UploadAsync(ana, group, "a.pdf", TestFiles.Pdf()));
        await SendAsync(ana, group, "png", await UploadAsync(ana, group, "a.png", TestFiles.Png()));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{group}/messages", new { clientMessageId = "text", body = "Hello" }));

        async Task<int> ApplyAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DataRetentionService>().ApplyAsync(DateTimeOffset.UtcNow.AddDays(31), Ct);
            return await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().ConversationEvents.CountAsync(e => e.Kind == Domain.Conversations.ConversationEventKind.Message, Ct);
        }

        drive.Down = true;
        Assert.Equal(1, await ApplyAsync());
        Assert.Single(drive.Files);
        drive.Down = false;
        Assert.Equal(0, await ApplyAsync());
        Assert.Empty(drive.Files);
    }

    [Fact]
    public async Task A_file_swapped_in_the_drive_does_not_pass_the_malware_scan_for_the_original()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var drive = new FakeDrives();
        var scanner = new FakeScanner { Verdict = ScanVerdict.Unavailable };
        await using var api = await StartAsync(db, new() { ["Attachments:CleanupInterval"] = "01:00:00" }, services =>
        {
            drive.Use(services);
            services.RemoveAll<IMalwareScanner>();
            services.AddSingleton<IMalwareScanner>(scanner);
        });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        AssertStatus(HttpStatusCode.OK, await SharePointAsync(ana, $"/api/v1/organizations/{organization}/file-stores"));
        await UploadAsync(ana, await GroupAsync(ana, organization, benId), "a.pdf", TestFiles.Pdf());
        var stored = Assert.Single(drive.Files);

        async Task<int> RescanAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<AttachmentService>().CleanUpAsync(100, Ct)).Rescanned;
        }

        scanner.Verdict = ScanVerdict.Clean;
        drive.Files[stored.Key] = Encoding.ASCII.GetBytes("harmless");
        Assert.Equal(0, await RescanAsync());
        drive.Files[stored.Key] = stored.Value;
        Assert.Equal(1, await RescanAsync());
    }

    private static Task<HttpResponseMessage> SharePointAsync(ApiSession session, string stores, string address = Library, string? secret = "app-secret") =>
        session.SendAsync(HttpMethod.Put, stores, new { provider = "microsoft", address, tenantId = "contoso.com", clientId = App, credential = secret });

    private static async Task<Guid> UploadAsync(ApiSession session, Guid conversation, string name, byte[] content)
    {
        var response = await session.UploadAsync($"/api/v1/conversations/{conversation}/attachments", name, content);
        AssertStatus(HttpStatusCode.Created, response, await TextAsync(response));
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static async Task SendAsync(ApiSession session, Guid conversation, string key, Guid attachment) =>
        AssertStatus(HttpStatusCode.Created, await session.PostAsync($"/api/v1/conversations/{conversation}/messages", new { clientMessageId = key, body = "", attachmentIds = new[] { attachment } }));

    private static async Task<string> NameAsync(ApiSession session, Guid organization) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/organizations/{organization}"))).GetProperty("name").GetString()!;

    private static async Task<Guid> GroupAsync(ApiSession owner, Guid organization, Guid member)
    {
        var response = await owner.PostAsync("/api/v1/conversations/groups", new { title = "Plans", userIds = new[] { member }, organizationId = organization });
        AssertStatus(HttpStatusCode.Created, response, await TextAsync(response));
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static Task<string> TextAsync(HttpResponseMessage response) => response.Content.ReadAsStringAsync(Ct);

    /// <summary>Answers like Microsoft Graph and Google Drive, as far as the app's own storage uses them.</summary>
    private sealed class FakeDrives : HttpMessageHandler
    {
        private readonly ConcurrentQueue<HttpStatusCode> _refusals = new();
        private volatile string _access = "none";
        private int _issued;

        public ConcurrentDictionary<string, byte[]> Files { get; } = new();

        public ConcurrentDictionary<string, string> Folders { get; } = new();

        public ConcurrentDictionary<string, bool> Trash { get; } = new();

        public bool Down { get; set; }

        public bool ReadOnly { get; set; }

        public bool MayDelete { get; set; } = true;

        /// <summary>Runs once, after the next file was stored.</summary>
        public Func<Task>? Stored { get; set; }

        public void Expire() => _access = "expired";

        /// <summary>The next request that stores or reads content is answered like this, once.</summary>
        public void Refuse(HttpStatusCode status) => _refusals.Enqueue(status);

        public void Use(IServiceCollection services) => services.AddHttpClient("company-storage").ConfigurePrimaryHttpMessageHandler(() => new Shared(SendAsync));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
            {
                throw new HttpRequestException("unreachable");
            }

            var url = request.RequestUri!;
            var path = Uri.UnescapeDataString(url.AbsolutePath);
            var (method, body) = (request.Method.Method, request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken));
            if (path.EndsWith("/token", StringComparison.Ordinal))
            {
                var form = QueryHelpers.ParseQuery(Encoding.UTF8.GetString(body));
                var valid = url.Host == "login.microsoftonline.com"
                    ? path == "/contoso.com/oauth2/v2.0/token" && form["grant_type"] == "client_credentials" && form["client_id"] == App && form["client_secret"] == "app-secret" && form["scope"] == "https://graph.microsoft.com/.default"
                    : url.Host == "oauth2.googleapis.com" && IsSigned(form["assertion"].ToString());
                _access = valid ? $"token-{Interlocked.Increment(ref _issued)}" : _access;
                return valid ? Json(new { access_token = _access, expires_in = 3599 }) : Json(new { error = "invalid_client" }, HttpStatusCode.BadRequest);
            }

            if (url.Host == "contoso-download.sharepoint.com")
            {
                Assert.Null(request.Headers.Authorization);
                return Content(Files[path[1..]]);
            }

            if (request.Headers.Authorization?.Parameter != _access)
            {
                return Json(new { error = new { code = "InvalidAuthenticationToken" } }, HttpStatusCode.Unauthorized);
            }

            if ((path.EndsWith(":/content", StringComparison.Ordinal) || path.StartsWith("/upload/", StringComparison.Ordinal)) && _refusals.TryDequeue(out var refusal))
            {
                return Json(new { error = new { code = "busy" } }, refusal);
            }

            var answer = url.Host == "graph.microsoft.com" ? Graph(method, path["/v1.0".Length..], url.Query, body) : Google(request, method, path, url.Query, body);
            if (method == "PUT" && Stored is { } then)
            {
                Stored = null;
                await then();
            }

            return answer;
        }

        private HttpResponseMessage Graph(string method, string path, string query, byte[] body)
        {
            if (path == "/sites/contoso.sharepoint.com:/sites/Team")
            {
                return Json(new { id = "contoso.sharepoint.com,1,2" });
            }

            if (path == "/sites/contoso.sharepoint.com,1,2/drives")
            {
                return Json(new
                {
                    value = new[]
                    {
                        new { id = "b!chat", name = "Chat", webUrl = "https://contoso.sharepoint.com/sites/Team/Chat" },
                        new { id = "b!files", name = "Chat files", webUrl = "https://contoso.sharepoint.com/sites/Team/Chat%20files" },
                    },
                });
            }

            if (method != "GET" && ReadOnly)
            {
                return Json(new { error = new { code = "accessDenied" } }, HttpStatusCode.Forbidden);
            }

            if (path == "/drives/b!files/root/children")
            {
                Folders["F1"] = JsonDocument.Parse(body).RootElement.GetProperty("name").GetString()!;
                return Json(new { id = "F1" }, HttpStatusCode.Created);
            }

            if (path.EndsWith("/permanentDelete", StringComparison.Ordinal) && path.Split('/')[4] is var item)
            {
                Remove(item == "F1" ? "F1" : item["ID-".Length..]);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            const string folder = "/drives/b!files/items/F1:/";
            if (!path.StartsWith(folder, StringComparison.Ordinal) || !Folders.ContainsKey("F1"))
            {
                return Json(new { error = new { code = "itemNotFound" } }, HttpStatusCode.NotFound);
            }

            var key = path[folder.Length..];
            if (method == "PUT" && key.EndsWith(":/content", StringComparison.Ordinal))
            {
                Files[key[..^":/content".Length]] = body;
                return Json(new { id = "ID-" + key }, HttpStatusCode.Created);
            }

            if (key.EndsWith(":/content", StringComparison.Ordinal))
            {
                key = key[..^":/content".Length];
                return Files.ContainsKey(key)
                    ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://contoso-download.sharepoint.com/" + key) } }
                    : Json(new { error = new { code = "itemNotFound" } }, HttpStatusCode.NotFound);
            }

            Assert.Equal("?$select=id", query);
            return Files.ContainsKey(key) ? Json(new { id = "ID-" + key }) : Json(new { error = new { code = "itemNotFound" } }, HttpStatusCode.NotFound);
        }

        private HttpResponseMessage Google(HttpRequestMessage request, string method, string path, string query, byte[] body)
        {
            if (path != "/drive/v3/files/generateIds" && !path.StartsWith("/drive/v3/drives/", StringComparison.Ordinal))
            {
                Assert.Contains("supportsAllDrives=true", query, StringComparison.Ordinal);
            }

            switch (method, path)
            {
                case ("GET", "/drive/v3/drives/0ASharedDrive1"):
                    return Json(new { id = "0ASharedDrive1", name = "Chat documents" });
                case ("GET", "/drive/v3/files/generateIds"):
                    return Json(new { ids = new[] { "gen" + Guid.NewGuid().ToString("N") } });
                case ("POST", "/drive/v3/files"):
                    Folders["GF"] = "folder";
                    return Json(new { id = "GF" });
                case ("POST", "/upload/drive/v3/files"):
                    var file = JsonDocument.Parse(body).RootElement;
                    Assert.Equal("GF", file.GetProperty("parents")[0].GetString());
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Headers = { Location = new Uri($"https://www.googleapis.com/upload/drive/v3/files?supportsAllDrives=true&upload_id={file.GetProperty("id").GetString()}") },
                    };
                case ("PUT", "/upload/drive/v3/files"):
                    Files[QueryHelpers.ParseQuery(query)["upload_id"].ToString()] = body;
                    return Json(new { id = "x" });
            }

            var id = path.Split('/')[^1];
            if (!path.StartsWith("/drive/v3/files/", StringComparison.Ordinal) || !Files.TryGetValue(id, out var content))
            {
                return Json(new { error = new { code = 404, errors = new[] { new { reason = "notFound" } } } }, HttpStatusCode.NotFound);
            }

            switch (method)
            {
                case "DELETE" when !MayDelete:
                    return Json(new { error = new { code = 403, errors = new[] { new { reason = "insufficientFilePermissions" } } } }, HttpStatusCode.Forbidden);
                case "DELETE":
                    Remove(id);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "PATCH":
                    Assert.True(JsonDocument.Parse(body).RootElement.GetProperty("trashed").GetBoolean());
                    Remove(id);
                    Trash[id] = true;
                    return Json(new { id });
                default:
                    Assert.Contains("alt=media", query, StringComparison.Ordinal);
                    return Content(content);
            }
        }

        private void Remove(string id)
        {
            if (Folders.TryRemove(id, out _))
            {
                Files.Clear();
            }

            Files.TryRemove(id, out _);
        }

        private static bool IsSigned(string assertion)
        {
            var parts = assertion.Split('.');
            var claims = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1])).RootElement;
            return ServiceKey.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), WebEncoders.Base64UrlDecode(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                && claims.GetProperty("iss").GetString() == "app@demo.iam.gserviceaccount.com" && claims.GetProperty("aud").GetString() == "https://oauth2.googleapis.com/token"
                && claims.GetProperty("exp").GetInt64() - claims.GetProperty("iat").GetInt64() == 3600;
        }

        private static HttpResponseMessage Content(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

        private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(value, value.GetType()) };

        private sealed class Shared(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request, cancellationToken);
        }
    }
}
