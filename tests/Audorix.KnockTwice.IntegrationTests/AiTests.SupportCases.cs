using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.SupportEmail;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 90: support cases in two languages. The customer gets the checked translation, never the agent's own text.</summary>
public sealed partial class AiTests
{
    private const string Written = "It ships today.";
    private const string Sent = "Sale hoy.";

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Support_cases_are_translated_both_ways_once_an_owner_switches_it_on(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Recognized = "und" };
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var ana = team.Ana;
        var support = team.Ai + "/support";
        var widget = await SupportWidgetAsync(team);
        using var visitor = await VisitorAsync(api, widget);
        var chat = await WriteAsync(visitor, "👋");
        var path = $"/api/v1/conversations/{chat}";

        // Translation being on is not enough: this is a decision of its own, for owners.
        Assert.Equal("ai_off", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, support, new { enabled = true })));
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own()));
        Assert.False((await JsonAsync(await ana.GetAsync(team.Ai))).GetProperty("supportCases").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, support, new { enabled = true })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await StateAsync()).GetProperty("support").ValueKind);
        foreach (var refused in new[]
        {
            await ana.PostAsync($"{path}/customer-language/recognize"),
            await ana.SendAsync(HttpMethod.Put, $"{path}/customer-language", new { language = "es" }),
            await ana.PostAsync($"{path}/translate-text", new { text = Written, targetLanguage = "es" }),
            await ReplyAsync("r0"),
        })
        {
            Assert.Equal("support_translation_off", await ErrorCodeAsync(refused));
        }

        Assert.True((await JsonAsync(await ana.SendAsync(HttpMethod.Put, support, new { enabled = true }))).GetProperty("supportCases").GetBoolean());
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(limit: 90_000))); // Changing the provider keeps the decision.
        var on = await StateAsync();
        Assert.Equal((true, JsonValueKind.Null), (on.GetProperty("automatic").GetBoolean(), on.GetProperty("support").GetProperty("customerLanguage").ValueKind));

        // The language: nothing is asked without words, an unclear answer is no answer, and a known one is not asked again.
        var before = ai.Requests.Count;
        Assert.Null(await RecognizeAsync());
        Assert.Equal(before, ai.Requests.Count);
        Assert.Equal(chat, await WriteAsync(visitor, "¿Dónde está mi pedido? https://shop.example.org/42"));
        Assert.Null(await RecognizeAsync());
        ai.Recognized = "\"es-MX\".";
        Assert.Equal("es", await RecognizeAsync());
        Assert.DoesNotContain("shop.example.org/42", ai.Requests.Last().Body, StringComparison.Ordinal);
        before = ai.Requests.Count;
        Assert.Equal("es", await RecognizeAsync());
        Assert.Equal(before, ai.Requests.Count);
        await AssertFieldAsync("language_invalid", await ana.SendAsync(HttpMethod.Put, $"{path}/customer-language", new { language = "tlh" }));
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{path}/customer-language", new { language = "pt" }));
        Assert.Equal("pt", await RecognizeAsync());
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{path}/customer-language", new { language = "es" }));

        // Checking a reply sends nothing to the customer.
        var draft = await ana.PostAsync($"{path}/translate-text", new { text = Written, targetLanguage = "es" });
        Assert.Equal("[en] " + Written, (await JsonAsync(draft)).GetProperty("translation").GetString());
        await AssertFieldAsync("translation_text_required", await ana.PostAsync($"{path}/translate-text", new { text = " ", targetLanguage = "es" }));
        Assert.DoesNotContain("ships", await HistoryAsync(visitor), StringComparison.Ordinal);

        // The customer gets the translation and a mark; the agent's text stays with the team.
        await AssertFieldAsync("translation_text_required", await ana.PostAsync($"{path}/messages", new { clientMessageId = "x", body = Sent, translatedTo = "es" }));
        await AssertFieldAsync("language_invalid", await ana.PostAsync($"{path}/messages", new { clientMessageId = "x", body = Sent, originalBody = Written }));
        var sent = await ReplyAsync("r1");
        AssertStatus(HttpStatusCode.Created, sent);
        var reply = (await JsonAsync(sent)).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ReplyAsync("r1")); // A retry.
        var seen = await HistoryAsync(visitor);
        Assert.Contains(Sent, seen, StringComparison.Ordinal);
        Assert.Contains("\"translatedTo\":\"es\"", seen, StringComparison.Ordinal);
        foreach (var url in new[] { $"{path}/history", $"/api/v1/support/conversations/{chat}/history", $"{path}/translation" })
        {
            // What everybody in the chat gets never carries it, so it cannot reach the customer by accident.
            Assert.DoesNotContain(Written, await (await ana.GetAsync(url)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(Written, seen, StringComparison.Ordinal);
        Assert.Equal([(reply, Written)], await OriginalsAsync());
        Assert.NotEqual(HttpStatusCode.OK, (await visitor.GetAsync($"{path}/originals", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ben.GetAsync($"{path}/originals")).StatusCode);

        // Deleted and restored with the message.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{path}/messages/{reply}"));
        Assert.Empty(await OriginalsAsync());
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{path}/messages/{reply}/restore"));
        Assert.Equal([(reply, Written)], await OriginalsAsync());

        // Exports are for the team and keep both texts.
        var export = (await JsonAsync(await ana.PostAsync($"{path}/exports", new { includeFiles = false }))).GetProperty("id").GetGuid();
        var html = await ExportedAsync(export);
        Assert.Contains(Sent, html, StringComparison.Ordinal);
        Assert.Contains(Written, html, StringComparison.Ordinal);

        // An agent who wants to read cases as written says so once, for all of them.
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{path}/translation", new { automatic = false }));
        using var other = await VisitorAsync(api, widget);
        path = $"/api/v1/conversations/{await WriteAsync(other, "Bonjour")}";
        Assert.False((await StateAsync()).GetProperty("automatic").GetBoolean());
        AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"{path}/translation", new { automatic = true }));
        Assert.True((await StateAsync()).GetProperty("automatic").GetBoolean());

        // Other chats have no customer.
        Assert.Equal(HttpStatusCode.NotFound, (await ana.PostAsync($"/api/v1/conversations/{team.Channel}/translate-text", new { text = "x", targetLanguage = "es" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.PostAsync($"/api/v1/conversations/{team.Channel}/messages",
            new { clientMessageId = "c", body = Sent, originalBody = Written, translatedTo = "es" })).StatusCode);

        // Without translation there are no translated cases, also when it comes back.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, team.Ai));
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own()));
        Assert.Equal(JsonValueKind.Null, (await StateAsync()).GetProperty("support").ValueKind);

        async Task<JsonElement> StateAsync() => await JsonAsync(await ana.GetAsync($"{path}/translation"));
        async Task<string?> RecognizeAsync() => (await JsonAsync(await ana.PostAsync($"{path}/customer-language/recognize"))).GetProperty("customerLanguage").GetString();
        Task<HttpResponseMessage> ReplyAsync(string key) => ana.PostAsync($"{path}/messages", new { clientMessageId = key, body = Sent, originalBody = Written, translatedTo = "es" });
        async Task<List<(Guid, string)>> OriginalsAsync() => (await JsonAsync(await ana.GetAsync($"{path}/originals"))).EnumerateArray()
            .Select(o => (o.GetProperty("messageId").GetGuid(), o.GetProperty("text").GetString()!)).ToList();
        async Task<string> ExportedAsync(Guid id)
        {
            for (var i = 0; i < 100; i++)
            {
                var file = await ana.GetAsync($"{path}/exports/{id}/content");
                if (file.StatusCode == HttpStatusCode.OK)
                {
                    using var zip = new ZipArchive(new MemoryStream(await file.Content.ReadAsByteArrayAsync(Ct)));
                    using var reader = new StreamReader(zip.GetEntry("conversation.html")!.Open(), Encoding.UTF8);
                    return await reader.ReadToEndAsync(Ct);
                }

                await Task.Delay(100, Ct);
            }

            throw new TimeoutException("The export was not ready in time.");
        }
    }

    [Fact]
    public async Task A_translated_answer_by_email_says_so_and_leaves_out_what_the_agent_wrote()
    {
        const string Secret = "an-inbound-secret-for-tests-with-enough-length";
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAiAsync(db, new FakeAi(), new AdjustableTime(), new()
        {
            ["SupportEmail:Enabled"] = "true",
            ["SupportEmail:InboundSecret"] = Secret,
            ["SupportEmail:PollInterval"] = "00:00:01",
        });
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own()));
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, team.Ai + "/support", new { enabled = true }));
        var widget = await SupportWidgetAsync(team);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{team.Organization}/widgets/{widget}", new { inboundEmail = "support@shop.example.org" }));
        using var mail = api.CreateHttpsClient();
        mail.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("inbound:" + Secret)));
        using var raw = new StringContent("From: dora@example.org\r\nTo: support@shop.example.org\r\nSubject: Pedido\r\nMessage-ID: <m1@example.org>\r\nMIME-Version: 1.0\r\n"
            + "Content-Type: text/plain; charset=utf-8\r\n\r\nHola\r\n", Encoding.UTF8, "message/rfc822");
        var chat = (await JsonAsync(await mail.PostAsync("/api/v1/support/email/inbound", raw, Ct))).GetProperty("conversationId").GetGuid();

        AssertStatus(HttpStatusCode.Created, await team.Ana.PostAsync($"/api/v1/conversations/{chat}/messages",
            new { clientMessageId = "r1", body = Sent, originalBody = Written, translatedTo = "es" }));
        for (var i = 0; i < 100 && api.Emails.Sent.All(m => m.Tag != SupportEmailService.ReplyTag); i++)
        {
            await Task.Delay(100, Ct);
        }

        var email = Assert.Single(api.Emails.Sent, m => m.Tag == SupportEmailService.ReplyTag);
        Assert.StartsWith(Sent, email.TextBody, StringComparison.Ordinal);
        Assert.Contains("This answer was translated.", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("This answer was translated.", email.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain(Written, email.TextBody + email.HtmlBody, StringComparison.Ordinal);
    }

    private static async Task<Guid> SupportWidgetAsync(Team team)
    {
        var widgets = $"/api/v1/organizations/{team.Organization}/widgets";
        var id = (await JsonAsync(await team.Ana.PostAsync(widgets, new { name = "Shop" }))).GetProperty("widget").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, $"{widgets}/{id}",
            new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { team.AnaId }, allowAnonymous = true, enabled = true }));
        return id;
    }

    private static async Task<HttpClient> VisitorAsync(ChatXApiFactory api, Guid widget)
    {
        var client = api.CreateHttpsClient();
        var session = await JsonAsync(await client.PostAsJsonAsync($"/api/v1/widget/{widget}/sessions", new { parentOrigin = "https://shop.example.org", language = "es" }, Ct));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        return client;
    }

    /// <summary>Returns the visitor's conversation.</summary>
    private static async Task<Guid> WriteAsync(HttpClient visitor, string text)
    {
        AssertStatus(HttpStatusCode.Created, await visitor.PostAsJsonAsync("/api/v1/widget/visitor/messages", new { clientMessageId = Guid.NewGuid().ToString("N"), body = text }, Ct));
        return (await JsonAsync(await visitor.GetAsync("/api/v1/widget/visitor/conversation", Ct))).GetProperty("conversationId").GetGuid();
    }

    private static async Task<string> HistoryAsync(HttpClient visitor) => await visitor.GetStringAsync("/api/v1/widget/visitor/conversation", Ct);
}
