using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Integrations;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 85: service accounts and signed webhooks for support events.</summary>
public sealed class ServiceIntegrationTests
{
    private static readonly string[] AllEvents = ["case.created", "case.assigned", "case.status_changed", "case.priority_changed", "case.tags_changed", "case.message_added"];

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_service_account_reads_the_support_cases_of_its_organization_only(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var clock = new AdjustableTime();
        await using var api = await StartManualAsync(db, new FakeSender(), clock);
        var desk = await Desk.OpenAsync(api);
        using var _ = desk;
        var accounts = $"/api/v1/organizations/{desk.Organization}/service-accounts";
        var first = await desk.AskAsync("Where is my order?");
        var second = await desk.AskAsync("Can I return this?");
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync($"/api/v1/support/conversations/{first}/claim"));
        AssertStatus(HttpStatusCode.Created, await desk.Ana.PostAsync($"/api/v1/support/conversations/{first}/notes", new { body = "Secret note" }));
        AssertStatus(HttpStatusCode.Created, await desk.Ana.PostAsync($"/api/v1/conversations/{first}/messages", new { clientMessageId = "a1", body = "On its way." }));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{second}/status", new { status = "closed" }));

        // Members cannot manage them; the key is shown once and stored as a hash only.
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.Ben.GetAsync(accounts)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.Ben.PostAsync(accounts, new { name = "CRM" })).StatusCode);
        Assert.Equal("integration_name_invalid", await ErrorCodeAsync(await desk.Ana.PostAsync(accounts, new { name = " " })));
        var created = await JsonAsync(await desk.Ana.PostAsync(accounts, new { name = "CRM", readMessages = true, expiresInDays = 90 }));
        var key = created.GetProperty("key").GetString()!;
        var id = created.GetProperty("account").GetProperty("id").GetGuid();
        Assert.StartsWith("ktsa_", key, StringComparison.Ordinal);
        var list = await (await desk.Ana.GetAsync(accounts)).Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain(key, list, StringComparison.Ordinal);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().ServiceAccounts.AsNoTracking().SingleAsync(Ct);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))), stored.KeyHash);
        }

        using var crm = WithKey(api, key);
        var page = await JsonAsync(await crm.GetAsync("/api/v1/integration/cases?limit=1", Ct));
        Assert.Equal(second, page.GetProperty("items")[0].GetProperty("id").GetGuid());
        page = await JsonAsync(await crm.GetAsync($"/api/v1/integration/cases?limit=1&before={page.GetProperty("nextBefore").GetInt64()}", Ct));
        var item = page.GetProperty("items")[0];
        Assert.Equal((first, "open", "Ana"), (item.GetProperty("id").GetGuid(), item.GetProperty("status").GetString(), item.GetProperty("assignee").GetProperty("name").GetString()));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextBefore").ValueKind);
        Assert.Equal(1, (await JsonAsync(await crm.GetAsync("/api/v1/integration/cases?status=closed", Ct))).GetProperty("items").GetArrayLength());
        var messages = await JsonAsync(await crm.GetAsync($"/api/v1/integration/cases/{first}/messages", Ct));
        Assert.Equal(
            [("customer", "Where is my order?"), ("team", "On its way.")],
            messages.GetProperty("items").EnumerateArray().Select(m => (m.GetProperty("from").GetString()!, m.GetProperty("text").GetString()!)));
        Assert.DoesNotContain("Secret note", messages.GetRawText(), StringComparison.Ordinal);

        // Nothing else opens with it, and it does not open other conversations or organizations.
        foreach (var path in new[] { $"/api/v1/organizations/{desk.Organization}", "/api/v1/conversations", $"/api/v1/conversations/{first}/history", "/api/v1/widget/visitor/conversation", accounts })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await crm.GetAsync(path, Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await desk.Ana.GetAsync("/api/v1/integration/cases")).StatusCode);
        var elsewhere = await CreateOrganizationAsync(desk.Ben);
        var otherKey = (await JsonAsync(await desk.Ben.PostAsync($"/api/v1/organizations/{elsewhere}/service-accounts", new { name = "Other" }))).GetProperty("key").GetString()!;
        using var other = WithKey(api, otherKey);
        Assert.Equal(0, (await JsonAsync(await other.GetAsync("/api/v1/integration/cases", Ct))).GetProperty("items").GetArrayLength());
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await other.GetAsync($"/api/v1/integration/cases/{first}", Ct)));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"/api/v1/integration/cases/{first}/messages", Ct)).StatusCode); // no right to read messages
        Assert.Equal("service_account_not_found", await ErrorCodeAsync(await desk.Ben.SendAsync(HttpMethod.Delete, $"/api/v1/organizations/{elsewhere}/service-accounts/{id}")));

        // A new key ends the old one; expiry and removal end access.
        var next = (await JsonAsync(await desk.Ana.PostAsync($"{accounts}/{id}/key", new { expiresInDays = 1 }))).GetProperty("key").GetString()!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await crm.GetAsync("/api/v1/integration/cases", Ct)).StatusCode);
        using var renewed = WithKey(api, next);
        AssertStatus(HttpStatusCode.OK, await renewed.GetAsync("/api/v1/integration/cases", Ct));
        clock.Offset = TimeSpan.FromDays(1.1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await renewed.GetAsync("/api/v1/integration/cases", Ct)).StatusCode);
        clock.Offset = TimeSpan.Zero;
        AssertStatus(HttpStatusCode.OK, await renewed.GetAsync("/api/v1/integration/cases", Ct));
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.SendAsync(HttpMethod.Delete, $"{accounts}/{id}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await renewed.GetAsync("/api/v1/integration/cases", Ct)).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Webhooks_report_each_change_once_with_ids_and_states_only(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var sender = new FakeSender();
        await using var api = await StartManualAsync(db, sender, new AdjustableTime());
        var desk = await Desk.OpenAsync(api);
        using var _ = desk;
        var hooks = $"/api/v1/organizations/{desk.Organization}/webhooks";

        await desk.AskAsync("Before there was a webhook"); // Not reported later.
        await WorkAsync(api);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.Ben.GetAsync(hooks)).StatusCode);
        foreach (var address in new[] { "http://receiver.example/hook", "https://user:pw@receiver.example/", "ftp://receiver.example/", "hook", "" })
        {
            Assert.Contains("webhook_url_invalid", await (await desk.Ana.PostAsync(hooks, new { name = "CRM", url = address, events = AllEvents })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal("webhook_events_invalid", await ErrorCodeAsync(await desk.Ana.PostAsync(hooks, new { name = "CRM", url = "https://receiver.example/hook", events = new[] { "case.exploded" } })));
        var all = await CreateHookAsync(desk.Ana, hooks, "All", AllEvents);
        var closing = await CreateHookAsync(desk.Ana, hooks, "Status", "case.status_changed");
        Assert.DoesNotContain(all.Secret, await (await desk.Ana.GetAsync(hooks)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var conversation = await desk.AskAsync("My card number is private");
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync($"/api/v1/support/conversations/{conversation}/claim"));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversation}/priority", new { priority = "high" }));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversation}/priority", new { priority = "high" })); // no change
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversation}/tags", new { tags = new[] { "refund" } }));
        AssertStatus(HttpStatusCode.Created, await desk.Ana.PostAsync($"/api/v1/conversations/{conversation}/messages", new { clientMessageId = "a1", body = "Private answer" }));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/support/conversations/{conversation}/status", new { status = "closed" }));
        await WorkAsync(api);

        // A stored delivery is described by its payload; the order is the order of the changes.
        var received = sender.Sent.Where(s => s.Address.AbsolutePath == "/All").Select(s => JsonDocument.Parse(s.Payload).RootElement).ToList();
        string[] expected = ["case.created", "case.message_added", "case.assigned", "case.priority_changed", "case.tags_changed", "case.message_added", "case.status_changed"];
        Assert.Equal(expected, received.Select(r => r.GetProperty("type").GetString()!));
        var last = received[^1].GetProperty("data");
        Assert.Equal((conversation, "closed", "high", "refund", desk.AnaId),
            (last.GetProperty("caseId").GetGuid(), last.GetProperty("status").GetString(), last.GetProperty("priority").GetString(), last.GetProperty("tags")[0].GetString(), last.GetProperty("assigneeId").GetGuid()));
        Assert.Equal(["customer", "team"], received.Where(r => r.GetProperty("type").GetString() == "case.message_added").Select(r => r.GetProperty("data").GetProperty("from").GetString()!));
        Assert.All(sender.Sent, s =>
        {
            Assert.DoesNotContain("private", s.Payload, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Ana", s.Payload, StringComparison.Ordinal);
        });
        Assert.Single(sender.Sent, s => s.Address.AbsolutePath == "/Status");
        Assert.Equal(sender.Sent.Length, sender.Sent.Select(s => (s.Address, s.EventId)).Distinct().Count());

        // Working again sends nothing twice. Switched off, nothing is recorded.
        var count = sender.Sent.Length;
        await WorkAsync(api);
        Assert.Equal(count, sender.Sent.Length);
        foreach (var hook in new[] { all, closing })
        {
            AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"{hooks}/{hook.Id}", new { name = "Off", url = "https://receiver.example/off", events = AllEvents, active = false }));
        }

        Assert.Equal("webhook_switched_off", await ErrorCodeAsync(await desk.Ana.PostAsync($"{hooks}/{all.Id}/test")));
        await desk.AskAsync("Nobody is listening");
        await WorkAsync(api);
        Assert.Equal(count, sender.Sent.Length);
        await using var scope = api.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().SupportEvents.ToListAsync(Ct));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Failed_deliveries_are_retried_given_up_after_three_days_and_can_be_sent_again(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var sender = new FakeSender { Result = new WebhookResult(500, WebhookErrors.Refused) };
        var clock = new AdjustableTime();
        await using var api = await StartManualAsync(db, sender, clock);
        var desk = await Desk.OpenAsync(api);
        using var _ = desk;
        var hooks = $"/api/v1/organizations/{desk.Organization}/webhooks";
        var hook = await CreateHookAsync(desk.Ana, hooks, "CRM", "case.created");
        var healthy = await CreateHookAsync(desk.Ana, hooks, "Other", "case.created");
        sender.Healthy = "/Other";
        await desk.AskAsync("Hello");
        await WorkAsync(api);

        // The failing one waits; the other one was served.
        Assert.Equal("delivered", (await DeliveriesAsync(healthy.Id))[0].GetProperty("state").GetString());
        var delivery = Assert.Single(await DeliveriesAsync(hook.Id));
        Assert.Equal(("pending", 1, 500, "webhook_refused"), (delivery.GetProperty("state").GetString(), delivery.GetProperty("attempts").GetInt32(),
            delivery.GetProperty("status").GetInt32(), delivery.GetProperty("error").GetString()));
        await WorkAsync(api);
        Assert.Single(sender.Sent, s => s.Address.AbsolutePath == "/CRM");

        // Attempts become rarer and end after three days, with a last one at the end.
        for (var hour = 1; hour <= 74; hour++)
        {
            clock.Offset = TimeSpan.FromHours(hour);
            await WorkAsync(api);
        }

        var attempts = sender.Sent.Count(s => s.Address.AbsolutePath == "/CRM");
        Assert.InRange(attempts, 12, 20);
        delivery = Assert.Single(await DeliveriesAsync(hook.Id, "?state=failed"));
        Assert.Equal(attempts, delivery.GetProperty("attempts").GetInt32());
        Assert.InRange(delivery.GetProperty("lastAttemptAtUtc").GetDateTimeOffset() - delivery.GetProperty("createdAtUtc").GetDateTimeOffset(), TimeSpan.FromHours(71), TimeSpan.FromHours(74));
        var overview = (await JsonAsync(await desk.Ana.GetAsync(hooks))).EnumerateArray().Single(w => w.GetProperty("id").GetGuid() == hook.Id);
        Assert.Equal((0, 1), (overview.GetProperty("pending").GetInt32(), overview.GetProperty("failed").GetInt32()));

        // By hand it goes at once, with the same event id and content, so the receiver can tell.
        sender.Result = new WebhookResult(204, null);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.Ben.PostAsync($"{hooks}/{hook.Id}/replay")).StatusCode);
        Assert.Equal("webhook_delivery_not_found", await ErrorCodeAsync(await desk.Ana.PostAsync($"{hooks}/{healthy.Id}/deliveries/{delivery.GetProperty("id").GetGuid()}/replay")));
        Assert.Equal(1, (await JsonAsync(await desk.Ana.PostAsync($"{hooks}/{hook.Id}/replay"))).GetProperty("count").GetInt32());
        await WorkAsync(api);
        var sent = sender.Sent.Where(s => s.Address.AbsolutePath == "/CRM").ToList();
        Assert.Single(sent.Select(s => (s.EventId, s.Payload)).Distinct());
        delivery = Assert.Single(await DeliveriesAsync(hook.Id));
        Assert.Equal(("delivered", 1), (delivery.GetProperty("state").GetString(), delivery.GetProperty("attempts").GetInt32()));
        AssertStatus(HttpStatusCode.OK, await desk.Ana.PostAsync($"{hooks}/{hook.Id}/deliveries/{delivery.GetProperty("id").GetGuid()}/replay"));
        await WorkAsync(api);
        Assert.Equal(sent.Count + 1, sender.Sent.Count(s => s.Address.AbsolutePath == "/CRM"));

        // A new secret signs together with the old one for a day.
        var secret = (await JsonAsync(await desk.Ana.PostAsync($"{hooks}/{hook.Id}/secret"))).GetProperty("secret").GetString()!;
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.PostAsync($"{hooks}/{hook.Id}/test"));
        await WorkAsync(api);
        Assert.Equal([secret, hook.Secret], sender.Sent[^1].Secrets);
        clock.Offset += TimeSpan.FromHours(25);
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.PostAsync($"{hooks}/{hook.Id}/test"));
        await WorkAsync(api);
        Assert.Equal([secret], sender.Sent[^1].Secrets);

        // The history ends after 30 days; removing a webhook removes its history; all of it is in the audit log.
        clock.Offset = TimeSpan.FromDays(32);
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WebhookDispatcher>().CleanUpAsync(Ct);
        var context = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
        Assert.Equal(2, await context.WebhookDeliveries.CountAsync(d => d.WebhookId == hook.Id, Ct)); // the two tests, sent on days 3 and 4
        clock.Offset = TimeSpan.FromDays(5); // The sign-in would have ended.
        AssertStatus(HttpStatusCode.NoContent, await desk.Ana.SendAsync(HttpMethod.Delete, $"{hooks}/{hook.Id}"));
        Assert.False(await context.WebhookDeliveries.AnyAsync(d => d.WebhookId == hook.Id, Ct));
        var actions = await context.AuditEntries.Where(a => a.Action.StartsWith("organization.webhook")).Select(a => a.Action).Distinct().ToListAsync(Ct);
        Assert.Superset(new HashSet<string> { "organization.webhook_created", "organization.webhook_replayed", "organization.webhook_secret_replaced", "organization.webhook_removed" }, actions.ToHashSet());

        async Task<List<JsonElement>> DeliveriesAsync(Guid webhook, string query = "") =>
            (await JsonAsync(await desk.Ana.GetAsync($"{hooks}/{webhook}/deliveries{query}"))).GetProperty("items").EnumerateArray().ToList();
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Several_workers_do_not_send_a_delivery_twice(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var sender = new FakeSender { Delay = TimeSpan.FromMilliseconds(20) };
        await using var api = await StartManualAsync(db, sender, new AdjustableTime());
        var desk = await Desk.OpenAsync(api);
        using var _ = desk;
        await CreateHookAsync(desk.Ana, $"/api/v1/organizations/{desk.Organization}/webhooks", "CRM", "case.created", "case.message_added");
        for (var i = 0; i < 5; i++)
        {
            await desk.AskAsync($"Question {i}");
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => WorkAsync(api)));
        await WorkAsync(api);
        Assert.Equal(10, sender.Sent.Length);
        Assert.Equal(10, sender.Sent.Select(s => s.EventId).Distinct().Count());
    }

    /// <summary>The whole way with the real sender and worker: a receiver that checks signatures as documented.</summary>
    [Fact]
    public async Task A_receiver_can_check_the_signature()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var receiver = await Receiver.StartAsync();
        await using var api = await StartAsync(db, new() { ["Integrations:AllowPrivateNetworks"] = "true" });
        var desk = await Desk.OpenAsync(api);
        using var _ = desk;
        var created = await JsonAsync(await desk.Ana.PostAsync($"/api/v1/organizations/{desk.Organization}/webhooks",
            new { name = "CRM", url = receiver.Address + "/hook?token=1", events = new[] { "case.created" } }));
        receiver.Secret = created.GetProperty("secret").GetString()!;
        var conversation = await desk.AskAsync("Hello");
        for (var i = 0; i < 150 && receiver.Bodies.IsEmpty; i++)
        {
            await Task.Delay(100, Ct);
        }

        Assert.Equal(0, receiver.Refused);
        var body = JsonDocument.Parse(Assert.Single(receiver.Bodies)).RootElement;
        Assert.Equal(conversation, body.GetProperty("data").GetProperty("caseId").GetGuid());

        // Redirects are not followed.
        await using var scope = api.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<IWebhookSender>();
        Assert.Equal(new WebhookResult(302, WebhookErrors.Refused), await sender.SendAsync(new Uri(receiver.Address + "/moved"), Guid.NewGuid(), "{}", [receiver.Secret], Ct));
        Assert.Single(receiver.Bodies);
    }

    /// <summary>Webhooks must not lead into the server's own network, whatever name the address has.</summary>
    [Fact]
    public async Task Private_addresses_are_not_reached()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var receiver = await Receiver.StartAsync();
        await using var api = await StartAsync(db);
        await using var scope = api.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<IWebhookSender>();
        var port = new Uri(receiver.Address).Port;
        foreach (var host in new[] { "127.0.0.1", "localhost", "[::1]", "[::ffff:127.0.0.1]", "2130706433", "0.0.0.0" })
        {
            var result = await sender.SendAsync(new Uri($"http://{host}:{port}/hook"), Guid.NewGuid(), "{}", ["whsec_" + Convert.ToBase64String(new byte[32])], Ct);
            Assert.Equal(new WebhookResult(null, WebhookErrors.AddressNotAllowed), result);
        }

        Assert.Equal(0, receiver.Refused);
        Assert.Empty(receiver.Bodies);
    }

    /// <summary>Removing a person's account unassigns their cases, which is reported like any other change.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Cases_of_a_removed_person_are_reported_as_unassigned(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var sender = new FakeSender();
        await using var api = await StartManualAsync(db, sender, new AdjustableTime());
        var desk = await Desk.OpenAsync(api);
        using var _ = desk;
        AssertStatus(HttpStatusCode.OK, await desk.Ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{desk.Organization}/members/{desk.BenId}/support-agent", new { supportAgent = true }));
        var conversation = await desk.AskAsync("Hello");
        AssertStatus(HttpStatusCode.OK, await desk.Ben.PostAsync($"/api/v1/support/conversations/{conversation}/claim"));
        await WorkAsync(api);
        await CreateHookAsync(desk.Ana, $"/api/v1/organizations/{desk.Organization}/webhooks", "CRM", "case.assigned");
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<Application.Identity.IAccountErasure>().EraseAsync(desk.BenId, DateTimeOffset.UtcNow, Ct);
        }

        await WorkAsync(api);
        var data = JsonDocument.Parse(Assert.Single(sender.Sent).Payload).RootElement.GetProperty("data");
        Assert.Equal(conversation, data.GetProperty("caseId").GetGuid());
        Assert.False(data.TryGetProperty("assigneeId", out var _));
    }

    // ---- Helpers ---

    private static Task<ChatXApiFactory> StartManualAsync(TestDatabase db, FakeSender sender, AdjustableTime clock) =>
        StartAsync(db, new() { ["Identity:SessionLifetime"] = "90.00:00:00" }, services =>
        {
            services.Remove(services.Single(s => s.ImplementationType?.Name == "WebhookWorker")); // The test decides when.
            services.RemoveAll<IWebhookSender>();
            services.AddSingleton<IWebhookSender>(sender);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });

    private static async Task WorkAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<WebhookDispatcher>();
        while (await dispatcher.DistributeAsync(Ct) > 0)
        {
        }

        while (await dispatcher.SendAsync(Ct))
        {
        }
    }

    private static HttpClient WithKey(ChatXApiFactory api, string key)
    {
        var client = api.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static async Task<(Guid Id, string Secret)> CreateHookAsync(ApiSession session, string hooks, string name, params string[] events)
    {
        var created = await JsonAsync(await session.PostAsync(hooks, new { name, url = "https://receiver.example/" + name, events }));
        return (created.GetProperty("id").GetGuid(), created.GetProperty("secret").GetString()!);
    }

    /// <summary>An organization of Ana with Ben as a member, and a widget visitors write to.</summary>
    private sealed class Desk(ChatXApiFactory api, ApiSession ana, Guid anaId, ApiSession ben, Guid benId, Guid organization, Guid widget) : IDisposable
    {
        public ApiSession Ana => ana;

        public Guid AnaId => anaId;

        public ApiSession Ben => ben;

        public Guid BenId => benId;

        public Guid Organization => organization;

        public static async Task<Desk> OpenAsync(ChatXApiFactory api)
        {
            var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
            var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
            var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
            var widget = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{organization}/widgets", new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{organization}/widgets/{widget}",
                new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { anaId }, enabled = true }));
            return new Desk(api, ana, anaId, ben, benId, organization, widget);
        }

        /// <summary>A new visitor writes; returns the case.</summary>
        public async Task<Guid> AskAsync(string text)
        {
            using var visitor = api.CreateHttpsClient();
            var session = await JsonAsync(await visitor.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org" }, Ct));
            visitor.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
            AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = "v1", body = text }, Ct));
            await using var scope = api.Services.CreateAsyncScope();
            var newest = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Conversations.AsNoTracking()
                .Where(c => c.OrganizationId == organization && c.CaseNumber != null).OrderByDescending(c => c.CaseNumber).FirstAsync(Ct);
            return newest.Id;
        }

        public void Dispose()
        {
            ana.Dispose();
            ben.Dispose();
        }
    }

    private sealed record Sending(Uri Address, Guid EventId, string Payload, IReadOnlyList<string> Secrets);

    private sealed class FakeSender : IWebhookSender
    {
        private readonly ConcurrentQueue<Sending> _sent = new();

        public Sending[] Sent => _sent.ToArray();

        public WebhookResult Result { get; set; } = new(200, null);

        /// <summary>This path always works.</summary>
        public string? Healthy { get; set; }

        public TimeSpan Delay { get; set; }

        public async Task<WebhookResult> SendAsync(Uri address, Guid eventId, string payload, IReadOnlyList<string> secrets, CancellationToken cancellationToken)
        {
            await Task.Delay(Delay, cancellationToken);
            _sent.Enqueue(new Sending(address, eventId, payload, secrets));
            return address.AbsolutePath == Healthy ? new WebhookResult(200, null) : Result;
        }
    }

    /// <summary>Written from the documentation, not with the sender's code.</summary>
    private sealed class Receiver(WebApplication app) : IAsyncDisposable
    {
        private int _refused;

        public string Secret { get; set; } = string.Empty;

        public string Address { get; private set; } = string.Empty;

        public ConcurrentQueue<string> Bodies { get; } = new();

        public int Refused => _refused;

        public static async Task<Receiver> StartAsync()
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            var receiver = new Receiver(app);
            app.MapPost("/hook", (Delegate)receiver.HandleAsync);
            app.MapPost("/moved", () => Results.Redirect("/hook"));
            await app.StartAsync();
            receiver.Address = app.Urls.Single();
            return receiver;
        }

        public async ValueTask DisposeAsync() => await app.DisposeAsync();

        private async Task<IResult> HandleAsync(HttpContext context)
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            var body = await reader.ReadToEndAsync();
            var id = context.Request.Headers["webhook-id"].ToString();
            var timestamp = context.Request.Headers["webhook-timestamp"].ToString();
            var expected = "v1," + Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(Secret["whsec_".Length..]), Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}")));
            var fresh = Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - long.Parse(timestamp, System.Globalization.CultureInfo.InvariantCulture)) < 300;
            if (!fresh || !context.Request.Headers["webhook-signature"].ToString().Split(' ').Contains(expected))
            {
                Interlocked.Increment(ref _refused);
                return Results.Unauthorized();
            }

            Bodies.Enqueue(body);
            return Results.NoContent();
        }
    }
}
