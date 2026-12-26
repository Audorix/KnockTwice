using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phases 81 and 82: linking documents on company drives, against a simulated Microsoft and Google.</summary>
public sealed class DriveTests
{
    private const string App = "11111111-2222-3333-4444-555555555555";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Members_link_documents_they_can_see_and_nobody_can_forge_one(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var microsoft = new FakeMicrosoft();
        await using var api = await StartAsync(db, services: microsoft.Use);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (eve, eveId) = await SignedInAsync(api, "eve@example.org", "Eve");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = eve;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var drive = $"/api/v1/organizations/{organization}/drives/microsoft";
        var group = await GroupAsync(ana, organization, benId);

        // Owners set it up; the secret never comes back and is not stored in the clear.
        Assert.False((await StatusAsync(ben, drive)).GetProperty("available").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await SetupAsync(ben, drive)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.GetAsync(drive[..drive.LastIndexOf('/')])).StatusCode);
        Assert.Equal("drive_tenant_invalid", await ErrorCodeAsync(await SetupAsync(ana, drive, tenant: "common")));
        var saved = await SetupAsync(ana, drive);
        var text = await saved.Content.ReadAsStringAsync(Ct);
        AssertStatus(HttpStatusCode.OK, saved, text);
        Assert.DoesNotContain("app-secret", text, StringComparison.Ordinal);
        Assert.EndsWith("/api/v1/drives/microsoft/callback", JsonDocument.Parse(text).RootElement.GetProperty("redirectUri").GetString(), StringComparison.Ordinal);

        Assert.Equal("drive_not_connected", await ErrorCodeAsync(await ana.GetAsync($"{drive}/items")));
        await ConnectAsync(ana, drive, microsoft);
        var status = await StatusAsync(ana, drive);
        Assert.Equal((true, "ana@contoso.com"), (status.GetProperty("connected").GetBoolean(), status.GetProperty("account").GetString()));
        Assert.False((await StatusAsync(ben, drive)).GetProperty("connected").GetBoolean());
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            Assert.DoesNotContain("app-secret", (await data.OrganizationDrives.SingleAsync(Ct)).ProtectedClientSecret, StringComparison.Ordinal);
            Assert.DoesNotContain("refresh", (await data.DriveConnections.SingleAsync(Ct)).ProtectedRefreshToken, StringComparison.Ordinal);
        }

        // Browsing: own files with pages, sites, libraries, search.
        var first = await JsonAsync(await ana.GetAsync($"{drive}/items"));
        Assert.Equal(["Plans", "Budget.xlsx"], first.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()));
        var cursor = first.GetProperty("nextCursor").GetString()!;
        Assert.DoesNotContain("graph", cursor, StringComparison.OrdinalIgnoreCase);
        var second = await JsonAsync(await ana.GetAsync($"{drive}/items?cursor={Uri.EscapeDataString(cursor)}"));
        Assert.Equal("Later.docx", second.GetProperty("items")[0].GetProperty("name").GetString());
        await ConnectAsync(ben, drive, microsoft);
        Assert.Contains("cursor_invalid", await (await ben.GetAsync($"{drive}/items?cursor={Uri.EscapeDataString(cursor)}")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("Marketing", (await JsonAsync(await ana.GetAsync($"{drive}/sites?query=mark"))).GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal("library", (await JsonAsync(await ana.GetAsync($"{drive}/libraries?siteId=contoso.sharepoint.com,1,2"))).GetProperty("items")[0].GetProperty("kind").GetString());
        await ana.GetAsync($"{drive}/items?driveId=b!lib&query={Uri.EscapeDataString("it's / here")}");
        Assert.Contains(microsoft.Requests, r => r.Contains("/drives/b%21lib/root/search(q='it%27%27s%20%2F%20here')", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"{drive}/items?driveId=..%2F..%2Fme")).StatusCode);

        // Linking: name and address come from Microsoft, not from the request.
        var path = $"/api/v1/conversations/{group}/messages";
        var message = await JsonAsync(await ana.PostAsync(path, new { clientMessageId = "d1", body = "", documents = new[] { new { provider = "microsoft", driveId = "b!me", itemId = "F1", name = "Forged", url = "https://evil.example" } } }));
        var document = message.GetProperty("documents")[0];
        Assert.Equal(("microsoft", "Budget.xlsx", "https://contoso-my.sharepoint.com/budget"),
            (document.GetProperty("provider").GetString(), document.GetProperty("name").GetString(), document.GetProperty("url").GetString()));
        var again = await ana.PostAsync(path, new { clientMessageId = "d1", body = "", documents = new[] { new { provider = "microsoft", driveId = "b!me", itemId = "F1" } } });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("idempotency_conflict", await ErrorCodeAsync(await ana.PostAsync(path, new { clientMessageId = "d1", body = "", documents = new[] { new { provider = "microsoft", driveId = "b!me", itemId = "F2" } } })));
        Assert.Equal("drive_item_not_found", await ErrorCodeAsync(await ana.PostAsync(path, new { clientMessageId = "d2", body = "x", documents = new[] { new { provider = "microsoft", driveId = "b!me", itemId = "HIDDEN" } } })));
        Assert.Contains("document_not_linkable", await (await ana.PostAsync(path, new { clientMessageId = "d3", body = "x", documents = new[] { new { provider = "microsoft", driveId = "b!me", itemId = "D1" } } })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Contains("too_many_documents", await (await ana.PostAsync(path, new { clientMessageId = "d4", body = "x", documents = Enumerable.Range(0, 11).Select(i => new { provider = "microsoft", driveId = "b!me", itemId = $"F{i}" }) })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // Everyone in the conversation sees it, connected or not. Nothing at Microsoft was changed.
        Assert.Equal("Budget.xlsx", Documents(await HistoryAsync(ben, group), "d1")!.Value[0].GetProperty("name").GetString());
        Assert.DoesNotContain(microsoft.Requests, r => r.StartsWith("POST", StringComparison.Ordinal) && !r.Contains("/oauth2/v2.0/token", StringComparison.Ordinal));

        // Company names stay in the company.
        await BecomeContactsAsync(ana, (await JsonAsync(await ana.GetAsync("/api/v1/users/me"))).GetProperty("id").GetGuid(), eve, eveId);
        var personal = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Friends", userIds = new[] { eveId } }))).GetProperty("id").GetGuid();
        Assert.Contains("documents_unavailable", await (await ana.PostAsync($"/api/v1/conversations/{personal}/messages",
            new { clientMessageId = "p1", body = "x", documents = new[] { new { provider = "microsoft", driveId = "b!me", itemId = "F1" } } })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var id = message.GetProperty("id").GetGuid();
        Assert.Contains("forward_documents_unavailable", await (await ana.PostAsync($"{path}/{id}/forward", new { targetConversationId = personal, clientMessageId = "f1" })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var other = await GroupAsync(ana, organization, benId);
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"{path}/{id}/forward", new { targetConversationId = other, clientMessageId = "f2" }));
        Assert.NotNull(Documents(await HistoryAsync(ben, other), "f2"));

        // Deleted and restored with the message.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/{id}"));
        Assert.DoesNotContain("Budget", (await HistoryAsync(ben, group)).GetRawText(), StringComparison.Ordinal);
        Assert.Contains("Budget.xlsx", await (await ana.GetAsync($"/api/v1/conversations/{group}/deleted-messages")).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{path}/{id}/restore"));
        Assert.NotNull(Documents(await HistoryAsync(ben, group), "d1"));

        // Leaving ends the connection; removing the setup ends all, but links stay.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{organization}/members/{benId}"));
        Assert.Equal(1, await ConnectionsAsync(api));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{drive}/settings"));
        Assert.Equal(0, await ConnectionsAsync(api));
        Assert.Equal("drive_not_configured", await ErrorCodeAsync(await ana.GetAsync($"{drive}/items")));
        Assert.NotNull(Documents(await HistoryAsync(ana, group), "d1"));
    }

    [Fact]
    public async Task A_sign_in_counts_only_for_the_browser_and_person_that_started_it()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var microsoft = new FakeMicrosoft();
        await using var api = await StartAsync(db, services: microsoft.Use);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var drive = $"/api/v1/organizations/{organization}/drives/microsoft";
        AssertStatus(HttpStatusCode.OK, await SetupAsync(ana, drive));

        var start = await ana.GetAsync($"{drive}/connect");
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        Assert.Equal("login.microsoftonline.com", start.Headers.Location.Host);
        Assert.StartsWith("/contoso.com/", start.Headers.Location.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(("S256", App), (query["code_challenge_method"].ToString(), query["client_id"].ToString()));
        Assert.DoesNotContain("Write", query["scope"].ToString(), StringComparison.Ordinal);

        // Someone else's answer, or one with a wrong state, connects nothing.
        var callback = $"/api/v1/drives/microsoft/callback?code=c&state={Uri.EscapeDataString(query["state"].ToString())}";
        Assert.Contains("error=drive_connect_failed", (await ben.GetAsync(callback)).Headers.Location!.Query, StringComparison.Ordinal);
        Assert.Contains("error=drive_connect_failed", (await ana.GetAsync("/api/v1/drives/microsoft/callback?code=c&state=x")).Headers.Location!.Query, StringComparison.Ordinal);
        Assert.Contains("error=drive_connect_failed", (await ana.GetAsync(callback)).Headers.Location!.Query, StringComparison.Ordinal); // used up
        Assert.Contains("error=drive_connect_declined", (await ana.GetAsync("/api/v1/drives/microsoft/callback?error=access_denied")).Headers.Location!.Query, StringComparison.Ordinal);
        Assert.Equal(0, await ConnectionsAsync(api));
        await ConnectAsync(ana, drive, microsoft);

        // An expired access token is renewed quietly, with the new refresh token kept.
        microsoft.Expire();
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"{drive}/items"));
        microsoft.Expire();
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"{drive}/items"));

        // Busy for a moment: tried again. For long: said so.
        microsoft.Busy = 1;
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"{drive}/items"));
        microsoft.Busy = 2;
        Assert.Equal("drive_busy", await ErrorCodeAsync(await ana.GetAsync($"{drive}/items")));
        microsoft.Busy = 0;

        // Access withdrawn at Microsoft: connect again.
        microsoft.Revoked = true;
        microsoft.Expire();
        Assert.Equal("drive_not_connected", await ErrorCodeAsync(await ana.GetAsync($"{drive}/items")));
        Assert.False((await StatusAsync(ana, drive)).GetProperty("connected").GetBoolean());
        microsoft.Revoked = false;
        await ConnectAsync(ana, drive, microsoft);
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{drive}/connection"));
        Assert.Equal(0, await ConnectionsAsync(api));

        // Another app: the old connections are useless.
        await ConnectAsync(ana, drive, microsoft);
        AssertStatus(HttpStatusCode.OK, await SetupAsync(ana, drive, tenant: "fabrikam.com"));
        Assert.Equal(0, await ConnectionsAsync(api));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Google_documents_come_from_My_Drive_and_shared_drives_of_the_company(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var google = new FakeGoogle();
        await using var api = await StartAsync(db, services: google.Use);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
        var drive = $"/api/v1/organizations/{organization}/drives/google";
        var group = await GroupAsync(ana, organization, benId);
        const string client = "123456789012-abcdefghijklmnopqrstuvwxyz012345.apps.googleusercontent.com";
        Task<HttpResponseMessage> Setup(string domain, string id) => ana.SendAsync(HttpMethod.Put, $"{drive}/settings", new { tenantId = domain, clientId = id, clientSecret = "google-secret" });

        // A Workspace domain and a Google client id; the drives are independent of each other.
        Assert.Equal("drive_tenant_invalid", await ErrorCodeAsync(await Setup(App, client)));
        Assert.Equal("drive_client_invalid", await ErrorCodeAsync(await Setup("example.com", App)));
        AssertStatus(HttpStatusCode.OK, await Setup("example.com", client));
        Assert.True((await StatusAsync(ana, drive)).GetProperty("available").GetBoolean());
        Assert.False((await StatusAsync(ana, drive.Replace("google", "microsoft", StringComparison.Ordinal))).GetProperty("available").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/v1/organizations/{organization}/drives/dropbox/settings")).StatusCode);

        async Task<string> ConnectGoogleAsync()
        {
            var query = QueryHelpers.ParseQuery((await ana.GetAsync($"{drive}/connect")).Headers.Location!.Query);
            Assert.Equal(("offline", "example.com", "S256"), (query["access_type"].ToString(), query["hd"].ToString(), query["code_challenge_method"].ToString()));
            return (await ana.GetAsync($"/api/v1/drives/google/callback?code=c&state={Uri.EscapeDataString(query["state"].ToString())}")).Headers.Location!.Query;
        }

        // Private accounts, other companies and an unticked permission connect nothing.
        google.Company = null;
        Assert.Contains("error=drive_account_not_allowed", await ConnectGoogleAsync(), StringComparison.Ordinal);
        google.Company = "other.example";
        Assert.Contains("error=drive_account_not_allowed", await ConnectGoogleAsync(), StringComparison.Ordinal);
        (google.Company, google.Granted) = ("example.com", "openid email");
        Assert.Contains("error=drive_connect_declined", await ConnectGoogleAsync(), StringComparison.Ordinal);
        Assert.Equal(0, await ConnectionsAsync(api));
        google.Granted = "openid email https://www.googleapis.com/auth/drive.readonly";
        Assert.Equal("?provider=google", await ConnectGoogleAsync());
        Assert.Equal("ana@example.com", (await StatusAsync(ana, drive)).GetProperty("account").GetString());

        // A sign-in started for one drive does not count for the other.
        var started = QueryHelpers.ParseQuery((await ana.GetAsync($"{drive}/connect")).Headers.Location!.Query);
        Assert.Contains("error=drive_connect_failed", (await ana.GetAsync($"/api/v1/drives/microsoft/callback?code=c&state={Uri.EscapeDataString(started["state"].ToString())}")).Headers.Location!.Query, StringComparison.Ordinal);

        // My Drive with a second page, shortcuts, shared drives, search.
        var first = await JsonAsync(await ana.GetAsync($"{drive}/items"));
        Assert.Equal(["file G1 Budget", "file G5 Shortcut to file", "folder F7 Shortcut to folder"], Names(first));
        Assert.Contains("'root' in parents and trashed = false", google.LastQuery["q"].ToString(), StringComparison.Ordinal);
        var second = await JsonAsync(await ana.GetAsync($"{drive}/items?cursor={Uri.EscapeDataString(first.GetProperty("nextCursor").GetString()!)}"));
        Assert.Equal(["file G2 Later"], Names(second));
        Assert.Equal(("p2", "50"), (google.LastQuery["pageToken"].ToString(), google.LastQuery["pageSize"].ToString()));
        await ana.GetAsync($"{drive}/items?driveId=shortcut&itemId=F7");
        Assert.Equal(("drive", "0ASD", "'F7' in parents and trashed = false"), (google.LastQuery["corpora"].ToString(), google.LastQuery["driveId"].ToString(), google.LastQuery["q"].ToString()));
        Assert.Equal(["library 0ASD Marketing"], Names(await JsonAsync(await ana.GetAsync($"{drive}/libraries"))));
        await ana.GetAsync($"{drive}/items?driveId=0ASD");
        Assert.Equal("'0ASD' in parents and trashed = false", google.LastQuery["q"].ToString());
        await ana.GetAsync($"{drive}/items?query={Uri.EscapeDataString("it's \\ here")}");
        Assert.Equal("name contains 'it\\'s \\\\ here' and trashed = false", google.LastQuery["q"].ToString());
        Assert.Equal("drive_item_not_found", await ErrorCodeAsync(await ana.GetAsync($"{drive}/sites?query=x")));

        // Linking, shown to everyone. Shortcuts, folders and files in the bin cannot be linked.
        var path = $"/api/v1/conversations/{group}/messages";
        object Link(string key, string id) => new { clientMessageId = key, body = "", documents = new[] { new { provider = "google", driveId = "my-drive", itemId = id } } };
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync(path, Link("g1", "G1")));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(path, Link("g1", "G1")));
        var document = Documents(await HistoryAsync(ben, group), "g1")!.Value[0];
        Assert.Equal(("google", "Budget", "https://docs.google.com/spreadsheets/d/G1"), (document.GetProperty("provider").GetString(), document.GetProperty("name").GetString(), document.GetProperty("url").GetString()));
        Assert.Contains("document_not_linkable", await (await ana.PostAsync(path, Link("g2", "F1"))).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("drive_item_not_found", await ErrorCodeAsync(await ana.PostAsync(path, Link("g3", "S1"))));
        Assert.Equal("drive_item_not_found", await ErrorCodeAsync(await ana.PostAsync(path, Link("g4", "BIN"))));
        Assert.Equal("drive_not_configured", await ErrorCodeAsync(await ana.PostAsync(path, new { clientMessageId = "g5", body = "", documents = new[] { new { provider = "microsoft", driveId = "x", itemId = "G1" } } })));

        // Phase 84: whoever linked it saves a copy for everyone, a Google document as an Office file.
        var linked = (await HistoryAsync(ana, group)).EnumerateArray().Single(e => e.TryGetProperty("clientMessageId", out var c) && c.GetString() == "g1").GetProperty("id").GetGuid();
        var copy = $"{path}/{linked}/documents/0/copy";
        Assert.Equal(HttpStatusCode.Forbidden, (await ben.PostAsync(copy, new { })).StatusCode);
        Assert.Equal("document_not_found", await ErrorCodeAsync(await ana.PostAsync($"{path}/{linked}/documents/1/copy", new { })));
        google.Refusals.Enqueue("cannotDownloadFile");
        Assert.Equal("document_not_downloadable", await ErrorCodeAsync(await ana.PostAsync(copy, new { })));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(copy, new { }));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync(copy, new { }));
        var entry = (await HistoryAsync(ben, group)).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == linked);
        Assert.True(entry.GetProperty("documents")[0].GetProperty("copied").GetBoolean());
        var saved = Assert.Single(entry.GetProperty("attachments").EnumerateArray());
        Assert.Equal("Budget.xlsx", saved.GetProperty("fileName").GetString());
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync($"/api/v1/attachments/{saved.GetProperty("id").GetGuid()}/content"));

        // Google keeps the refresh token; problems are told apart by their reason.
        google.Expire();
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"{drive}/items"));
        google.Expire();
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"{drive}/items"));
        google.Refusals.Enqueue("userRateLimitExceeded");
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"{drive}/items"));
        google.Refusals.Enqueue("accessNotConfigured");
        Assert.Equal("drive_setup_invalid", await ErrorCodeAsync(await ana.GetAsync($"{drive}/items")));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{organization}/members/{benId}"));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{drive}/settings"));
        Assert.Equal(0, await ConnectionsAsync(api));

        static IEnumerable<string> Names(JsonElement page) =>
            page.GetProperty("items").EnumerateArray().Select(i => $"{i.GetProperty("kind").GetString()} {i.GetProperty("id").GetString()} {i.GetProperty("name").GetString()}");
    }

    private static async Task<JsonElement> StatusAsync(ApiSession session, string drive) =>
        (await JsonAsync(await session.GetAsync(drive[..drive.LastIndexOf('/')]))).EnumerateArray().Single(d => drive.EndsWith("/" + d.GetProperty("provider").GetString(), StringComparison.Ordinal));

    private static Task<HttpResponseMessage> SetupAsync(ApiSession session, string drive, string tenant = "contoso.com") =>
        session.SendAsync(HttpMethod.Put, $"{drive}/settings", new { tenantId = tenant, clientId = App, clientSecret = "app-secret" });

    private static async Task ConnectAsync(ApiSession session, string drive, FakeMicrosoft microsoft)
    {
        var provider = drive[(drive.LastIndexOf('/') + 1)..];
        var start = await session.GetAsync($"{drive}/connect");
        var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
        microsoft.Challenge = query["code_challenge"].ToString();
        var done = await session.GetAsync($"/api/v1/drives/{provider}/callback?code=c&state={Uri.EscapeDataString(query["state"].ToString())}");
        Assert.EndsWith("/drive-connected?provider=" + provider, done.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
    }

    private static async Task<Guid> GroupAsync(ApiSession owner, Guid organization, Guid member) =>
        (await JsonAsync(await owner.PostAsync("/api/v1/conversations/groups", new { title = "Work", userIds = new[] { member }, organizationId = organization }))).GetProperty("id").GetGuid();

    private static async Task<JsonElement> HistoryAsync(ApiSession session, Guid conversation) =>
        (await JsonAsync(await session.GetAsync($"/api/v1/conversations/{conversation}/history"))).GetProperty("items");

    private static JsonElement? Documents(JsonElement history, string clientMessageId) =>
        history.EnumerateArray().Single(e => e.TryGetProperty("clientMessageId", out var c) && c.GetString() == clientMessageId).TryGetProperty("documents", out var d)
        && d.ValueKind == JsonValueKind.Array ? d : null;

    private static async Task<int> ConnectionsAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().DriveConnections.CountAsync(Ct);
    }

    /// <summary>Answers like Microsoft's sign-in and Graph, as far as the connector uses them.</summary>
    private sealed class FakeMicrosoft : HttpMessageHandler
    {
        private const string Graph = "https://graph.microsoft.com/v1.0";
        private int _issued;
        private volatile string _refresh = string.Empty;
        private volatile string _access = string.Empty;

        public ConcurrentQueue<string> Requests { get; } = new();

        public string Challenge { get; set; } = string.Empty;

        public bool Revoked { get; set; }

        public int Busy { get; set; }

        public void Expire() => _access = "expired";

        public void Use(IServiceCollection services) => services.AddHttpClient("microsoft-drive").ConfigurePrimaryHttpMessageHandler(() => new Shared(SendAsync));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Enqueue($"{request.Method} {url}");
            if (url.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal))
            {
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                var valid = form["client_secret"] == "app-secret" && !Revoked && (form["grant_type"] == "authorization_code"
                    ? Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))).TrimEnd('=').Replace('+', '-').Replace('/', '_') == Challenge
                    : form["refresh_token"].ToString().Length > 0);
                if (!valid)
                {
                    return Json(HttpStatusCode.BadRequest, new { error = "invalid_grant" });
                }

                var number = Interlocked.Increment(ref _issued);
                (_access, _refresh) = ($"access-{number}", $"refresh-{number}");
                var claims = Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"preferred_username":"ana@contoso.com"}""")).TrimEnd('=');
                return Json(HttpStatusCode.OK, new { access_token = _access, refresh_token = _refresh, expires_in = 3600, id_token = $"h.{claims}.s" });
            }

            if (url == "https://contoso-download.sharepoint.com/F1")
            {
                Assert.Null(request.Headers.Authorization);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(TestFiles.OfficePackage("xl/workbook.xml")) };
            }

            if (request.Headers.Authorization is not { Scheme: "Bearer" } bearer || (bearer.Parameter != _access && _access == "expired"))
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (Busy > 0)
            {
                Busy--;
                var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                busy.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                return busy;
            }

            object File(string id, string name, string address) => new
            {
                id, name, size = 10, file = new { mimeType = "application/x-test" }, webUrl = $"https://contoso-my.sharepoint.com/{address}", parentReference = new { provider = "microsoft", driveId = "b!me" },
            };
            var folder = new { id = "D1", name = "Plans", folder = new { childCount = 1 }, webUrl = "https://contoso-my.sharepoint.com/plans", parentReference = new { provider = "microsoft", driveId = "b!me" } };
            var path = request.RequestUri.AbsolutePath;
            return path switch
            {
                _ when url.Contains("skip=2", StringComparison.Ordinal) => Json(HttpStatusCode.OK, new { value = new[] { File("F2", "Later.docx", "later") } }),
                "/v1.0/me/drive/root/children" => Json(HttpStatusCode.OK, new Dictionary<string, object>
                {
                    ["value"] = new[] { folder, File("F1", "Budget.xlsx", "budget") },
                    ["@odata.nextLink"] = $"{Graph}/me/drive/root/children?skip=2",
                }),
                "/v1.0/sites" => Json(HttpStatusCode.OK, new { value = new[] { new { id = "contoso.sharepoint.com,1,2", displayName = "Marketing" } } }),
                _ when path.EndsWith("/drives", StringComparison.Ordinal) => Json(HttpStatusCode.OK, new { value = new[] { new { id = "b!lib", name = "Documents" } } }),
                _ when path.Contains("/search(", StringComparison.Ordinal) => Json(HttpStatusCode.OK, new { value = Array.Empty<object>() }),
                _ when path.EndsWith("/items/F1/content", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://contoso-download.sharepoint.com/F1") } },
                _ when path.EndsWith("/items/F1", StringComparison.Ordinal) => Json(HttpStatusCode.OK, File("F1", "Budget.xlsx", "budget")),
                _ when path.EndsWith("/items/D1", StringComparison.Ordinal) => Json(HttpStatusCode.OK, folder),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }

    }

    /// <summary>Answers like Google's sign-in and Drive API, as far as the connector uses them.</summary>
    private sealed class FakeGoogle : HttpMessageHandler
    {
        private int _issued;
        private volatile string _access = string.Empty;

        public string? Company { get; set; }

        public string Granted { get; set; } = "openid email https://www.googleapis.com/auth/drive.readonly";

        public Dictionary<string, Microsoft.Extensions.Primitives.StringValues> LastQuery { get; private set; } = [];

        public ConcurrentQueue<string> Refusals { get; } = new();

        public void Expire() => _access = "expired";

        public void Use(IServiceCollection services) => services.AddHttpClient("google-drive").ConfigurePrimaryHttpMessageHandler(() => new Shared(SendAsync));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!;
            if (url.AbsoluteUri == "https://oauth2.googleapis.com/token")
            {
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                if (form["client_secret"] != "google-secret")
                {
                    return Json(HttpStatusCode.Unauthorized, new { error = "invalid_client" });
                }

                _access = $"access-{Interlocked.Increment(ref _issued)}";
                if (form["grant_type"] == "refresh_token")
                {
                    return form["refresh_token"] == "google-refresh"
                        ? Json(HttpStatusCode.OK, new { access_token = _access, expires_in = 3599, scope = Granted })
                        : Json(HttpStatusCode.BadRequest, new { error = "invalid_grant" });
                }

                var claims = JsonSerializer.Serialize(Company is null ? new { email = "ana@gmail.example" } : (object)new { email = "ana@example.com", hd = Company });
                return Json(HttpStatusCode.OK, new
                {
                    access_token = _access, refresh_token = "google-refresh", expires_in = 3599, scope = Granted,
                    id_token = $"h.{Convert.ToBase64String(Encoding.UTF8.GetBytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_')}.s",
                });
            }

            Assert.StartsWith("https://www.googleapis.com/drive/v3/", url.AbsoluteUri, StringComparison.Ordinal);
            Assert.Equal(HttpMethod.Get, request.Method);
            if (request.Headers.Authorization?.Parameter != _access)
            {
                return Json(HttpStatusCode.Unauthorized, new { error = new { code = 401, errors = new[] { new { reason = "authError" } } } });
            }

            if (Refusals.TryDequeue(out var reason))
            {
                return Json(HttpStatusCode.Forbidden, new { error = new { code = 403, errors = new[] { new { reason } } } });
            }

            LastQuery = QueryHelpers.ParseQuery(url.Query);
            object File(string id, string name) => new
            {
                id, name, mimeType = "application/vnd.google-apps.spreadsheet", modifiedTime = "2026-12-01T10:00:00.000Z", webViewLink = $"https://docs.google.com/spreadsheets/d/{id}",
            };
            object Shortcut(string id, string name, string target, string type) => new
            {
                id, name, mimeType = "application/vnd.google-apps.shortcut", webViewLink = "https://drive.google.com/x", shortcutDetails = new { targetId = target, targetMimeType = type },
            };
            const string folder = "application/vnd.google-apps.folder";
            return url.AbsolutePath["/drive/v3/".Length..] switch
            {
                "files" when LastQuery.ContainsKey("pageToken") => Json(HttpStatusCode.OK, new { files = new[] { File("G2", "Later") } }),
                "files" => Json(HttpStatusCode.OK, new
                {
                    nextPageToken = "p2",
                    files = new[] { File("G1", "Budget"), Shortcut("S1", "Shortcut to file", "G5", "application/pdf"), Shortcut("S2", "Shortcut to folder", "F7", folder) },
                }),
                "drives" => Json(HttpStatusCode.OK, new { drives = new[] { new { id = "0ASD", name = "Marketing" } } }),
                "files/G1/export" when LastQuery["mimeType"] == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" =>
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(TestFiles.OfficePackage("xl/workbook.xml")) },
                "files/G1" => Json(HttpStatusCode.OK, File("G1", "Budget")),
                "files/F1" => Json(HttpStatusCode.OK, new { id = "F1", name = "Folder", mimeType = folder, webViewLink = "https://drive.google.com/f" }),
                "files/F7" => Json(HttpStatusCode.OK, new { driveId = "0ASD" }),
                "files/S1" => Json(HttpStatusCode.OK, Shortcut("S1", "Shortcut to file", "G5", "application/pdf")),
                "files/BIN" => Json(HttpStatusCode.OK, new { id = "BIN", name = "Old", mimeType = "application/pdf", trashed = true, webViewLink = "https://drive.google.com/b" }),
                _ => Json(HttpStatusCode.NotFound, new { error = new { code = 404, errors = new[] { new { reason = "notFound" } } } }),
            };
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object value) => new(status) { Content = JsonContent.Create(value, value.GetType()) };

    /// <summary>The client factory disposes its handlers; the simulated service lives as long as the test.</summary>
    private sealed class Shared(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request, cancellationToken);
    }
}
