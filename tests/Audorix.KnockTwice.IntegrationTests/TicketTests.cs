using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Tickets;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 86: tickets for support cases in an organization's (simulated) Zendesk.</summary>
public sealed class TicketTests
{
    private const string Secret = "zendesk-client-secret";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Only_administrators_connect_and_a_connection_is_checked_first(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var zendesk = new FakeZendesk();
        await using var api = await StartManualAsync(db, zendesk, new AdjustableTime());
        using var desk = await Desk.OpenAsync(api);
        var conversation = await desk.AskAsync("Where is my order?");

        Assert.Equal(HttpStatusCode.Forbidden, (await desk.Ben.GetAsync(desk.System)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.Ben.SendAsync(HttpMethod.Put, desk.System, Connection())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.Ben.SendAsync(HttpMethod.Delete, desk.System)).StatusCode);
        var before = await JsonAsync(await desk.Ana.GetAsync(Ticket(conversation)));
        Assert.False(before.GetProperty("available").GetBoolean());
        Assert.Equal("ticket_system_missing", await ErrorCodeAsync(await desk.Ana.PostAsync(Ticket(conversation), new { subject = "S", summary = "T" })));

        // Only names of Zendesk accounts: no other host can be reached.
        foreach (var account in new[] { "", "evil.example", "https://evil.example/acme.zendesk.com", "a/b", "acme.zendesk.com.evil.example", "-a", "acme:81" })
        {
            await AssertFieldAsync("ticket_account_invalid", await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection(account)));
        }

        await AssertFieldAsync("ticket_secret_required", await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection(secret: null)));
        await AssertFieldAsync("value_invalid", await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection(fields: "transcript")));
        Assert.Empty(zendesk.Requests);
        Assert.Equal("ticket_system_sign_in", await ErrorCodeAsync(await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection(secret: "wrong"))));
        zendesk.Failure = HttpStatusCode.ServiceUnavailable;
        var unavailable = await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        zendesk.Failure = null;
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await desk.Ana.GetAsync(desk.System))).GetProperty("account").ValueKind);

        var saved = await JsonAsync(await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection("https://ACME.zendesk.com/agent")));
        Assert.Equal("acme", saved.GetProperty("account").GetString());
        Assert.Equal(0, saved.GetProperty("fields").GetArrayLength());
        Assert.DoesNotContain(Secret, saved.GetRawText(), StringComparison.Ordinal);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().TicketConnections.AsNoTracking().SingleAsync(Ct);
            Assert.DoesNotContain(Secret, stored.ProtectedSecret, StringComparison.Ordinal);
        }

        // The secret is kept for the same account and client only.
        var changed = await JsonAsync(await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection(secret: null, fields: ["tags", "priority"])));
        Assert.Equal(["priority", "tags"], changed.GetProperty("fields").EnumerateArray().Select(f => f.GetString()));
        await AssertFieldAsync("ticket_secret_required", await desk.Ana.SendAsync(HttpMethod.Put, desk.System, Connection("other", secret: null)));

        Assert.True((await JsonAsync(await desk.Ana.GetAsync(Ticket(conversation)))).GetProperty("available").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await desk.Ben.GetAsync(Ticket(conversation))).StatusCode); // Not on the support team.
        Assert.Equal(HttpStatusCode.NotFound, (await desk.Ben.PostAsync(Ticket(conversation), new { subject = "S", summary = "T" })).StatusCode);
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.SendAsync(HttpMethod.Delete, desk.System));
        Assert.False((await JsonAsync(await desk.Ana.GetAsync(Ticket(conversation)))).GetProperty("available").GetBoolean());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_ticket_contains_the_edited_summary_and_approved_fields_only(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var zendesk = new FakeZendesk();
        await using var api = await StartManualAsync(db, zendesk, new AdjustableTime());
        using var desk = await Desk.OpenAsync(api);
        await desk.ConnectAsync();
        var first = await desk.AskAsync("My parcel is late.\nMy card ends in 4242.");
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync($"/api/v1/support/conversations/{first}/claim"));
        AssertStatus(HttpStatusCode.Created, await desk.Ana.PostAsync($"/api/v1/support/conversations/{first}/notes", new { body = "Secret note" }));
        AssertStatus(HttpStatusCode.Created, await desk.Ana.PostAsync($"/api/v1/conversations/{first}/messages", new { clientMessageId = "a1", body = "Team answer" }));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{first}/priority", new { priority = "high" }));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{first}/tags", new { tags = new[] { "late parcel" } }));
        await desk.SetReplyEmailAsync(first, "cara@example.org");

        // The draft shows everything that is sent; nothing has been sent yet.
        var draft = await JsonAsync(await desk.Ana.GetAsync(Ticket(first) + "/draft"));
        Assert.Equal(("My parcel is late.", "My parcel is late.\nMy card ends in 4242."), (draft.GetProperty("subject").GetString(), draft.GetProperty("summary").GetString()));
        Assert.Equal(["source"], draft.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("name").GetString()));
        Assert.Empty(zendesk.Tickets);
        await AssertFieldAsync("ticket_subject_invalid", await desk.Ana.PostAsync(Ticket(first), new { subject = " ", summary = "T" }));
        await AssertFieldAsync("ticket_summary_invalid", await desk.Ana.PostAsync(Ticket(first), new { subject = "S", summary = new string('x', 10_001) }));

        var created = await JsonAsync(await desk.Ana.PostAsync(Ticket(first), new { subject = "Parcel is late", summary = "Please check with the carrier." }));
        var ticket = created.GetProperty("ticket");
        Assert.Equal(("linked", "new", "https://acme.zendesk.com/agent/tickets/1"),
            (ticket.GetProperty("state").GetString(), ticket.GetProperty("status").GetString(), ticket.GetProperty("url").GetString()));
        var sent = Assert.Single(zendesk.Bodies);
        foreach (var kept in new[] { "4242", "Secret note", "Team answer", "cara@example.org", "high" })
        {
            Assert.DoesNotContain(kept, sent, StringComparison.Ordinal);
        }

        var body = JsonDocument.Parse(sent).RootElement.GetProperty("ticket");
        Assert.Equal(["subject", "comment", "external_id"], body.EnumerateObject().Select(p => p.Name));
        Assert.False(body.GetProperty("comment").GetProperty("public").GetBoolean());
        var text = body.GetProperty("comment").GetProperty("body").GetString()!;
        Assert.StartsWith("Please check with the carrier.", text, StringComparison.Ordinal);
        Assert.Contains("Ana", text, StringComparison.Ordinal);
        Assert.Contains($"/support?org={desk.Organization}&id={first}", text, StringComparison.Ordinal);
        Assert.Equal("ticket_exists", await ErrorCodeAsync(await desk.Ana.PostAsync(Ticket(first), new { subject = "Again", summary = "Again" })));

        // What administrators approve is shown and sent.
        await desk.ConnectAsync("priority", "tags", "customerName", "customerEmail");
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.SendAsync(HttpMethod.Delete, Ticket(first)));
        draft = await JsonAsync(await desk.Ana.GetAsync(Ticket(first) + "/draft"));
        Assert.Equal(["source", "priority", "tags", "customerName", "customerEmail"], draft.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("name").GetString()));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync(Ticket(first), new { subject = "Parcel is late", summary = "Please check." }));
        body = JsonDocument.Parse(zendesk.Bodies[1]).RootElement.GetProperty("ticket");
        Assert.Equal("high", body.GetProperty("priority").GetString());
        Assert.Equal("late_parcel", Assert.Single(body.GetProperty("tags").EnumerateArray()).GetString());
        Assert.Equal("cara@example.org", body.GetProperty("requester").GetProperty("email").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("requester").GetProperty("name").GetString()));

        // Once it exists, the content is not kept here.
        await using var scope = api.Services.CreateAsyncScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().ExternalTickets.AsNoTracking().SingleAsync(Ct)).Payload);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_unanswered_request_is_repeated_without_a_second_ticket(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var zendesk = new FakeZendesk();
        var clock = new AdjustableTime();
        zendesk.Clock = clock;
        await using var api = await StartManualAsync(db, zendesk, clock);
        using var desk = await Desk.OpenAsync(api);
        await desk.ConnectAsync();
        var first = await desk.AskAsync("First");
        var second = await desk.AskAsync("Second");
        var third = await desk.AskAsync("Third");

        // Zendesk creates the ticket, but the answer is lost; the provider's own protection has ended when it is repeated.
        zendesk.LoseAnswers = true;
        var state = (await JsonAsync(await desk.Ana.PostAsync(Ticket(first), new { subject = "First", summary = "First" }))).GetProperty("ticket");
        Assert.Equal(("creating", "ticket_system_unavailable"), (state.GetProperty("state").GetString(), state.GetProperty("error").GetString()));
        Assert.Equal("ticket_exists", await ErrorCodeAsync(await desk.Ana.PostAsync(Ticket(first), new { subject = "First", summary = "First" })));
        zendesk.LoseAnswers = false;
        Assert.False(await RetryDueAsync(api)); // Not yet.
        clock.Offset = TimeSpan.FromHours(3);
        Assert.True(await RetryDueAsync(api));
        Assert.Single(zendesk.Tickets);
        Assert.Equal("1", await NumberAsync(desk, first));

        // It was never created: repeated with the same id and content, by hand too.
        zendesk.Failure = HttpStatusCode.BadGateway;
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync(Ticket(second), new { subject = "Second", summary = "Second" }));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync(Ticket(second) + "/retry"));
        Assert.Null(await NumberAsync(desk, second));
        zendesk.Failure = null;
        var tries = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => desk.Ana.PostAsync(Ticket(second) + "/retry")));
        Assert.All(tries, t => AssertStatus(HttpStatusCode.OK, t));
        Assert.Equal("2", await NumberAsync(desk, second));
        Assert.Equal(2, zendesk.Tickets.Count);
        Assert.Single(zendesk.Requests.Where(r => r.Key is not null && r.Body!.Contains("Second", StringComparison.Ordinal)).Select(r => (r.Key, r.Body)).Distinct());

        // A refusal leaves nothing behind; an unanswered one is given up after a day and can be discarded.
        zendesk.Failure = HttpStatusCode.UnprocessableEntity;
        Assert.Equal("ticket_rejected", await ErrorCodeAsync(await desk.Ana.PostAsync(Ticket(third), new { subject = "Third", summary = "Third" })));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await desk.Ana.GetAsync(Ticket(third)))).GetProperty("ticket").ValueKind);
        zendesk.Failure = HttpStatusCode.BadGateway;
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync(Ticket(third), new { subject = "Third", summary = "Third" }));
        clock.Offset += TimeSpan.FromDays(1.5);
        Assert.True(await RetryDueAsync(api));
        clock.Offset += TimeSpan.FromDays(1);
        Assert.False(await RetryDueAsync(api));
        state = (await JsonAsync(await desk.Ana.GetAsync(Ticket(third)))).GetProperty("ticket");
        Assert.Equal(JsonValueKind.Null, state.GetProperty("nextAttemptAtUtc").ValueKind);
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.SendAsync(HttpMethod.Delete, Ticket(third)));
        Assert.Equal(2, zendesk.Tickets.Count);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Two_agents_at_once_create_one_ticket(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var zendesk = new FakeZendesk();
        await using var api = await StartManualAsync(db, zendesk, new AdjustableTime());
        using var desk = await Desk.OpenAsync(api);
        await desk.ConnectAsync();
        var conversation = await desk.AskAsync("Hello");
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => desk.Ana.PostAsync(Ticket(conversation), new { subject = $"S{i}", summary = "T" })));
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        Assert.Single(zendesk.Tickets);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_linked_ticket_shows_its_status_and_leaves_the_case_alone(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        using var zendesk = new FakeZendesk();
        var clock = new AdjustableTime();
        await using var api = await StartManualAsync(db, zendesk, clock);
        using var desk = await Desk.OpenAsync(api);
        await desk.ConnectAsync();
        zendesk.Tickets[77] = ("open", "elsewhere");
        zendesk.Tickets[78] = ("pending", "elsewhere");
        var conversation = await desk.AskAsync("Hello");
        var other = await desk.AskAsync("Hello again");

        foreach (var reference in new[] { "", "abc", "0", "77/../users", "https://other.zendesk.com/agent/tickets/77", "https://acme.zendesk.com/agent/users/77" })
        {
            await AssertFieldAsync("ticket_reference_invalid", await desk.Ana.SendAsync(HttpMethod.Put, Ticket(conversation), new { reference }));
        }

        Assert.Equal("ticket_not_found", await ErrorCodeAsync(await desk.Ana.SendAsync(HttpMethod.Put, Ticket(conversation), new { reference = "79" })));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, Ticket(conversation), new { reference = "https://acme.zendesk.com/agent/tickets/77" }));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, Ticket(other), new { reference = "#78" }));
        Assert.Equal("open", await StatusAsync(desk, conversation));

        // The status is Zendesk's: read again after some minutes, and the case does not follow it.
        zendesk.Tickets[77] = ("solved", "elsewhere");
        zendesk.Tickets.TryRemove(78, out _);
        clock.Offset = TimeSpan.FromMinutes(6);
        Assert.True(await RefreshAsync(api));
        Assert.False(await RefreshAsync(api));
        Assert.Equal("solved", await StatusAsync(desk, conversation));
        Assert.Equal("missing", await StatusAsync(desk, other));
        var inbox = await JsonAsync(await desk.Ana.GetAsync($"/api/v1/organizations/{desk.Organization}/support/conversations"));
        Assert.DoesNotContain("closed", inbox.GetRawText(), StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversation}/status", new { status = "closed" }));
        Assert.DoesNotContain(zendesk.Requests, r => r.Method != HttpMethod.Get); // Nothing was written there.

        // Problems are shown to administrators, and the last status stays.
        zendesk.Failure = HttpStatusCode.Forbidden;
        clock.Offset = TimeSpan.FromMinutes(12);
        Assert.True(await RefreshAsync(api));
        Assert.Equal("ticket_system_sign_in", (await JsonAsync(await desk.Ana.GetAsync(desk.System))).GetProperty("error").GetString());
        Assert.Equal("solved", await StatusAsync(desk, conversation));
        zendesk.Failure = null;
        zendesk.ForgetTokens();
        zendesk.Tickets[77] = ("closed", "elsewhere");
        clock.Offset = TimeSpan.FromMinutes(18);
        Assert.True(await RefreshAsync(api)); // A withdrawn token is replaced.
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await desk.Ana.GetAsync(desk.System))).GetProperty("error").ValueKind);
        Assert.Equal("closed", await StatusAsync(desk, conversation));
        clock.Offset = TimeSpan.FromMinutes(24);
        Assert.False(await RefreshAsync(api)); // Closed and missing ones do not change any more.

        // Without the connection the link stays, marked as not updated.
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.SendAsync(HttpMethod.Delete, desk.System));
        var last = (await JsonAsync(await desk.Ana.GetAsync(Ticket(conversation)))).GetProperty("ticket");
        Assert.Equal(("77", false), (last.GetProperty("number").GetString(), last.GetProperty("updated").GetBoolean()));
    }

    // ---- Helpers ---

    private static string Ticket(Guid conversation) => $"/api/v1/support/conversations/{conversation}/ticket";

    private static object Connection(string account = "acme", string? secret = Secret, params string[] fields) =>
        new { account, clientId = "knock-twice", clientSecret = secret, fields };

    private static async Task AssertFieldAsync(string code, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static async Task<string?> NumberAsync(Desk desk, Guid conversation) =>
        (await JsonAsync(await desk.Ana.GetAsync(Ticket(conversation)))).GetProperty("ticket").GetProperty("number").GetString();

    private static async Task<string?> StatusAsync(Desk desk, Guid conversation) =>
        (await JsonAsync(await desk.Ana.GetAsync(Ticket(conversation)))).GetProperty("ticket").GetProperty("status").GetString();

    private static async Task<bool> RetryDueAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TicketService>().RetryDueAsync(Ct);
    }

    private static async Task<bool> RefreshAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TicketService>().RefreshAsync(Ct);
    }

    private static Task<ChatXApiFactory> StartManualAsync(TestDatabase db, FakeZendesk zendesk, AdjustableTime clock) =>
        StartAsync(db, new() { ["Identity:SessionLifetime"] = "90.00:00:00" }, services =>
        {
            services.Remove(services.Single(s => s.ImplementationType?.Name == "TicketWorker")); // The test decides when.
            services.AddHttpClient("zendesk").ConfigurePrimaryHttpMessageHandler(() => new Unowned(zendesk));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });

    private sealed class Desk(ChatXApiFactory api, ApiSession ana, ApiSession ben, Guid organization, Guid widget) : IDisposable
    {
        public ApiSession Ana => ana;

        public ApiSession Ben => ben;

        public Guid Organization => organization;

        public string System => $"/api/v1/organizations/{organization}/ticket-system";

        public static async Task<Desk> OpenAsync(ChatXApiFactory api)
        {
            var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
            var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
            var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
            var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{organization}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{organization}/widgets/{widget}",
                new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { anaId }, enabled = true }));
            return new Desk(api, ana, ben, organization, widget);
        }

        public async Task ConnectAsync(params string[] fields) =>
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, System, Connection(fields: fields)));

        /// <summary>A new visitor writes; returns the case.</summary>
        public async Task<Guid> AskAsync(string text)
        {
            using var visitor = api.CreateHttpsClient();
            var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v1", body = text }, Ct));
            await using var scope = api.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Conversations.AsNoTracking()
                .Where(c => c.OrganizationId == organization && c.CaseNumber != null).OrderByDescending(c => c.CaseNumber).FirstAsync(Ct)).Id;
        }

        public async Task SetReplyEmailAsync(Guid conversation, string email)
        {
            await using var scope = api.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Conversations.Where(c => c.Id == conversation)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ReplyEmail, email), Ct);
        }

        public void Dispose()
        {
            ana.Dispose();
            ben.Dispose();
        }
    }

    /// <summary>The client factory disposes its handlers; the simulated service outlives them.</summary>
    private sealed class Unowned(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _inner = new(inner, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _inner.SendAsync(request, cancellationToken);
    }

    private sealed record Received(HttpMethod Method, string Path, string? Key, string? Body);

    /// <summary>Written from Zendesk's documentation: OAuth client credentials, idempotency keys that last two hours, tickets.</summary>
    private sealed class FakeZendesk : HttpMessageHandler
    {
        private readonly Lock _lock = new();
        private readonly HashSet<string> _tokens = [];
        private readonly Dictionary<string, (string Body, long Id, DateTimeOffset At)> _keys = [];

        public System.Collections.Concurrent.ConcurrentDictionary<long, (string Status, string ExternalId)> Tickets { get; } = new();

        public System.Collections.Concurrent.ConcurrentQueue<Received> Requests { get; } = new();

        /// <summary>What created tickets were asked for with.</summary>
        public List<string> Bodies { get; } = [];

        public TimeProvider Clock { get; set; } = TimeProvider.System;

        /// <summary>Every request for tickets answers with it.</summary>
        public HttpStatusCode? Failure { get; set; }

        /// <summary>Tickets are created, but nobody hears of it.</summary>
        public bool LoseAnswers { get; set; }

        public void ForgetTokens() => _tokens.Clear();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("acme.zendesk.com", request.RequestUri!.Host);
            Assert.Equal("https", request.RequestUri.Scheme);
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (_lock)
            {
                return Answer(request, body);
            }
        }

        private HttpResponseMessage Answer(HttpRequestMessage request, string? body)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/oauth/tokens")
            {
                var form = JsonDocument.Parse(body!).RootElement;
                if (form.GetProperty("grant_type").GetString() != "client_credentials" || form.GetProperty("client_secret").GetString() != Secret)
                {
                    return Json(HttpStatusCode.Unauthorized, new { error = "invalid_client" });
                }

                Assert.Equal("tickets:read tickets:write", form.GetProperty("scope").GetString());
                var token = Guid.NewGuid().ToString("N");
                _tokens.Add(token);
                return Json(HttpStatusCode.OK, new { access_token = token, token_type = "bearer", scope = "tickets:read tickets:write" });
            }

            var key = request.Headers.TryGetValues("Idempotency-Key", out var values) ? values.Single() : null;
            Requests.Enqueue(new Received(request.Method, path, key, body));
            if (request.Headers.Authorization is not { Scheme: "Bearer", Parameter: { } bearer } || !_tokens.Contains(bearer))
            {
                return Json(HttpStatusCode.Unauthorized, new { error = "invalid_token" });
            }

            if (Failure is { } failure)
            {
                return Json(failure, new { error = "failure" });
            }

            if (request.Method == HttpMethod.Post && path == "/api/v2/tickets.json")
            {
                if (_keys.TryGetValue(key!, out var known) && Clock.GetUtcNow() - known.At < TimeSpan.FromHours(2))
                {
                    return known.Body == body ? One(HttpStatusCode.Created, known.Id) : Json(HttpStatusCode.BadRequest, new { error = "IdempotentRequestError" });
                }

                var id = Tickets.Count + 1L;
                Tickets[id] = ("new", JsonDocument.Parse(body!).RootElement.GetProperty("ticket").GetProperty("external_id").GetString()!);
                Bodies.Add(body!);
                _keys[key!] = (body!, id, Clock.GetUtcNow());
                return LoseAnswers ? throw new HttpRequestException("Connection lost") : One(HttpStatusCode.Created, id);
            }

            Assert.Equal(HttpMethod.Get, request.Method);
            var query = Uri.UnescapeDataString(request.RequestUri.Query);
            if (path == "/api/v2/tickets/show_many.json")
            {
                var ids = query["?ids=".Length..].Split(',').Select(long.Parse).ToHashSet();
                return Many(Tickets.Where(t => ids.Contains(t.Key)));
            }

            if (path == "/api/v2/tickets.json")
            {
                return Many(query.StartsWith("?external_id=", StringComparison.Ordinal) ? Tickets.Where(t => t.Value.ExternalId == query["?external_id=".Length..]) : Tickets.Take(1));
            }

            var number = long.Parse(path["/api/v2/tickets/".Length..^".json".Length], System.Globalization.CultureInfo.InvariantCulture);
            return Tickets.ContainsKey(number) ? One(HttpStatusCode.OK, number) : Json(HttpStatusCode.NotFound, new { error = "RecordNotFound" });
        }

        private HttpResponseMessage One(HttpStatusCode status, long id) => Json(status, new { ticket = new { id, status = Tickets[id].Status } });

        private static HttpResponseMessage Many(IEnumerable<KeyValuePair<long, (string Status, string ExternalId)>> tickets) =>
            Json(HttpStatusCode.OK, new { tickets = tickets.Select(t => new { id = t.Key, status = t.Value.Status }) });

        private static HttpResponseMessage Json(HttpStatusCode status, object value) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }
}
