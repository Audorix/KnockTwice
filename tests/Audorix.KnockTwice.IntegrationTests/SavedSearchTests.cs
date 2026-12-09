using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.IntegrationTests.Support;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 70: saved search filters belong to one person and can be renamed, replaced and removed.</summary>
public sealed class SavedSearchTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Saved_searches_are_personal_and_keep_their_filters(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        var conversation = Guid.CreateVersion7();
        var sender = Guid.CreateVersion7();

        var created = await ana.PostAsync("/api/v1/search/saved", new
        {
            name = "  Invoices   from Dana ",
            query = " invoice   march ",
            conversationId = conversation,
            senderId = sender,
            fromDate = "2026-11-01",
            toDate = "2026-11-30",
            scope = "files",
            order = "oldest",
        });
        AssertStatus(HttpStatusCode.Created, created, await created.Content.ReadAsStringAsync(Ct));
        var invoices = await JsonAsync(created);
        Assert.Equal(("Invoices from Dana", "invoice march", "files", "oldest"),
            (invoices.GetProperty("name").GetString(), invoices.GetProperty("query").GetString(), invoices.GetProperty("scope").GetString(), invoices.GetProperty("order").GetString()));
        Assert.Equal((conversation, sender), (invoices.GetProperty("conversationId").GetGuid(), invoices.GetProperty("senderId").GetGuid()));
        Assert.Equal(("2026-11-01", "2026-11-30"), (invoices.GetProperty("fromDate").GetString(), invoices.GetProperty("toDate").GetString()));
        var invoicesId = invoices.GetProperty("id").GetGuid();

        AssertStatus(HttpStatusCode.Created, await ana.PostAsync("/api/v1/search/saved", new { name = "alerts", query = "outage" }));

        // Listed by name; the defaults are all results, newest first, no other filters.
        var list = (await JsonAsync(await ana.GetAsync("/api/v1/search/saved"))).EnumerateArray().ToList();
        Assert.Equal(["alerts", "Invoices from Dana"], list.Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(("all", "newest", JsonValueKind.Null), (list[0].GetProperty("scope").GetString(), list[0].GetProperty("order").GetString(), list[0].GetProperty("conversationId").ValueKind));

        // Names are unique per person, ignoring case and extra spaces; someone else may use the same name.
        var duplicate = await ana.PostAsync("/api/v1/search/saved", new { name = "ALERTS ", query = "down" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("saved_search_name_taken", await duplicate.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync("/api/v1/search/saved", new { name = "alerts", query = "down" }));

        // Nobody else sees, changes or removes them.
        Assert.Equal(["alerts"], (await JsonAsync(await ben.GetAsync("/api/v1/search/saved"))).EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await ben.SendAsync(HttpMethod.Put, $"/api/v1/search/saved/{invoicesId}", new { name = "Mine", query = "x y" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ben.SendAsync(HttpMethod.Delete, $"/api/v1/search/saved/{invoicesId}")).StatusCode);

        // Replacing keeps the id; filters left out are cleared.
        var replaced = await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/search/saved/{invoicesId}", new { name = "Invoices", query = "invoice", scope = "messages" }));
        Assert.Equal((invoicesId, "Invoices", "messages", JsonValueKind.Null, JsonValueKind.Null),
            (replaced.GetProperty("id").GetGuid(), replaced.GetProperty("name").GetString(), replaced.GetProperty("scope").GetString(),
             replaced.GetProperty("conversationId").ValueKind, replaced.GetProperty("fromDate").ValueKind));
        Assert.Equal(HttpStatusCode.Conflict, (await ana.SendAsync(HttpMethod.Put, $"/api/v1/search/saved/{invoicesId}", new { name = "Alerts", query = "invoice" })).StatusCode);

        // Rules: a name, at least two characters to search for, dates in order, known scope and order.
        foreach (var (body, code) in new (object, string)[]
                 {
                     (new { name = " ", query = "invoice" }, "saved_search_name_required"),
                     (new { name = new string('n', 61), query = "invoice" }, "saved_search_name_too_long"),
                     (new { name = "One letter", query = " a " }, "saved_search_query_required"),
                     (new { name = "Backwards", query = "invoice", fromDate = "2026-12-01", toDate = "2026-11-01" }, "saved_search_dates_invalid"),
                     (new { name = "Scope", query = "invoice", scope = "pictures" }, "saved_search_scope_invalid"),
                     (new { name = "Order", query = "invoice", order = "random" }, "order_invalid"),
                 })
        {
            var refused = await ana.PostAsync("/api/v1/search/saved", body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains(code, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/search/saved/{invoicesId}"));
        Assert.Equal(["alerts"], (await JsonAsync(await ana.GetAsync("/api/v1/search/saved"))).EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await ana.SendAsync(HttpMethod.Delete, $"/api/v1/search/saved/{invoicesId}")).StatusCode);
    }

    [Fact]
    public async Task A_person_keeps_at_most_thirty_saved_searches()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        for (var i = 1; i <= 30; i++)
        {
            AssertStatus(HttpStatusCode.Created, await ana.PostAsync("/api/v1/search/saved", new { name = $"Search {i}", query = "invoice" }));
        }

        var refused = await ana.PostAsync("/api/v1/search/saved", new { name = "One more", query = "invoice" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("saved_searches_too_many", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}
