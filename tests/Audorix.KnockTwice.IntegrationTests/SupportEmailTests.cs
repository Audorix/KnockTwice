using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Abstractions;
using Audorix.KnockTwice.Application.SupportEmail;
using Audorix.KnockTwice.IntegrationTests.Support;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 61, email pilot: inbound email becomes cases, team replies are emailed, threaded.</summary>
public sealed class SupportEmailTests
{
    private const string Secret = "an-inbound-secret-for-tests-with-enough-length";
    private const string Support = "support@shop.example.org";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Emails_to_the_support_address_become_cases_and_team_replies_go_back_threaded(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, new()
        {
            ["SupportEmail:Enabled"] = "true",
            ["SupportEmail:InboundSecret"] = Secret,
            ["SupportEmail:PollInterval"] = "00:00:01",
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        using var _1 = ana;
        var org = await CreateOrganizationAsync(ana);
        async Task<Guid> WidgetAsync(string name)
        {
            var id = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{org}/widgets", new { name }))).GetProperty("widget").GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{id}",
                new { allowedOrigins = new[] { "https://shop.example.org" }, responderIds = new[] { anaId }, enabled = true }));
            return id;
        }

        var widget = await WidgetAsync("Shop");
        var other = await WidgetAsync("Other");
        var saved = await JsonAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{widget}", new { inboundEmail = " Support@Shop.Example.org " }));
        Assert.Equal(Support, saved.GetProperty("inboundEmail").GetString());
        Assert.Equal("widget_inbound_email_taken", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{other}", new { inboundEmail = Support })));
        Assert.Equal("widget_inbound_email_invalid", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{org}/widgets/{other}", new { inboundEmail = "support@" })));

        using var provider_ = api.CreateHttpsClient();
        async Task<HttpResponseMessage> PostRawAsync(string raw, string? secret = Secret)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/support/email/inbound") { Content = new StringContent(raw, Encoding.UTF8, "message/rfc822") };
            if (secret is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("inbound:" + secret)));
            }

            return await provider_.SendAsync(request, Ct);
        }

        async Task<JsonElement> ReceiveAsync(string raw)
        {
            var response = await PostRawAsync(raw);
            AssertStatus(HttpStatusCode.OK, response, await response.Content.ReadAsStringAsync(Ct));
            return await JsonAsync(response);
        }

        static string Mail(string from, string to, string subject, string id, string body, string extra = "") =>
            $"From: {from}\r\nTo: {to}\r\nSubject: {subject}\r\nMessage-ID: {id}\r\nDate: Mon, 30 Nov 2026 10:00:00 +0000\r\n{extra}MIME-Version: 1.0\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n{body}\r\n";

        AssertStatus(HttpStatusCode.Unauthorized, await PostRawAsync(Mail("dora@example.org", Support, "Hi", "<x@example.org>", "Hi"), secret: null));
        AssertStatus(HttpStatusCode.Unauthorized, await PostRawAsync(Mail("dora@example.org", Support, "Hi", "<x@example.org>", "Hi"), secret: "wrong"));

        // A new email starts a case; delivering it again changes nothing.
        var first = Mail("Dora Diaz <Dora@Example.org>", Support, "Order 42", "<m1@example.org>", "Where is my order?\r\n\r\nOn Sunday Ana wrote:\r\n> old text");
        var created = await ReceiveAsync(first);
        Assert.Equal(("created", 1L), (created.GetProperty("outcome").GetString(), created.GetProperty("caseNumber").GetInt64()));
        var caseId = created.GetProperty("conversationId").GetGuid();
        Assert.Equal(caseId, (await ReceiveAsync(first)).GetProperty("conversationId").GetGuid());

        async Task<List<string>> MessagesAsync() =>
            (await JsonAsync(await ana.GetAsync($"/api/v1/support/conversations/{caseId}/history"))).GetProperty("items").EnumerateArray()
                .Where(e => e.GetProperty("kind").GetString() == "message").Select(e => e.GetProperty("body").GetString()!).ToList();
        Assert.Equal(["Where is my order?"], await MessagesAsync());
        var inbox = Assert.Single((await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray());
        Assert.Equal((true, "dora@example.org", "Dora Diaz"), (inbox.GetProperty("viaEmail").GetBoolean(), inbox.GetProperty("replyEmail").GetString(),
            inbox.GetProperty("visitorName").GetString()));

        // The team's reply is emailed, threaded under the customer's email.
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{caseId}/messages", new { clientMessageId = "r1", body = "It ships today." }));
        var reply = await WaitForReplyAsync(api, 1);
        Assert.Equal(("dora@example.org", "[#1] Re: Order 42", Support, "<m1@example.org>"),
            (reply.To, reply.Subject, reply.Thread!.ReplyTo, reply.Thread.InReplyTo));
        Assert.StartsWith($"<chatx.{caseId:N}.", reply.Thread.MessageId, StringComparison.Ordinal);
        Assert.StartsWith("It ships today.", reply.TextBody, StringComparison.Ordinal);

        // The customer's answer to that reply joins the case, without the quoted part.
        var answered = await ReceiveAsync(Mail("dora@example.org", Support, "Re: [#1] Re: Order 42", "<m2@example.org>", "Thanks!\r\n> It ships today.",
            $"In-Reply-To: {reply.Thread.MessageId}\r\nReferences: <m1@example.org> {reply.Thread.MessageId}\r\n"));
        Assert.Equal(("appended", caseId), (answered.GetProperty("outcome").GetString(), answered.GetProperty("conversationId").GetGuid()));
        // A mail program that drops the headers: the case number in the subject and the same sender.
        Assert.Equal(caseId, (await ReceiveAsync(Mail("dora@example.org", Support, "[#1] one more thing", "<m3@example.org>", "Also: gift wrap"))).GetProperty("conversationId").GetGuid());
        Assert.Equal(["Where is my order?", "It ships today.", "Thanks!", "Also: gift wrap"], await MessagesAsync());

        // Someone else quoting the number starts their own case; auto-replies and unknown addresses are ignored.
        Assert.Equal(("created", 2L), ((await ReceiveAsync(Mail("eve@example.org", Support, "[#1] me too", "<e1@example.org>", "Hello"))).GetProperty("outcome").GetString(),
            (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{org}/support"))).EnumerateArray().Max(c => c.GetProperty("caseNumber").GetInt64())));
        Assert.Equal("ignored", (await ReceiveAsync(Mail("dora@example.org", Support, "Out of office", "<o1@example.org>", "Away", "Auto-Submitted: auto-replied\r\n"))).GetProperty("outcome").GetString());
        Assert.Equal("ignored", (await ReceiveAsync(Mail("dora@example.org", "sales@shop.example.org", "Hi", "<u1@example.org>", "Hi"))).GetProperty("outcome").GetString());

        // Providers that post a form (SendGrid raw, Mailgun) or JSON (Postmark with the raw email).
        using (var form = new MultipartFormDataContent { { new StringContent(Mail("fay@example.org", Support, "Form", "<f1@example.org>", "Via form")), "email" } })
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/support/email/inbound") { Content = form })
        {
            request.Headers.Add("X-ChatX-Inbound-Secret", Secret);
            var response = await provider_.SendAsync(request, Ct);
            Assert.Equal("created", (await JsonAsync(response)).GetProperty("outcome").GetString());
        }

        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/support/email/inbound")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { RawEmail = Mail("gus@example.org", Support, "Json", "<g1@example.org>", "Via JSON") }), Encoding.UTF8, "application/json"),
        })
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secret);
            Assert.Equal("created", (await JsonAsync(await provider_.SendAsync(request, Ct))).GetProperty("outcome").GetString());
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await PostRawAsync("not an email at all")).StatusCode);
    }

    [Fact]
    public async Task Without_the_pilot_switched_on_the_inbound_address_does_not_exist()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        using var client = api.CreateHttpsClient();
        var response = await client.PostAsync("/api/v1/support/email/inbound", new StringContent("From: a@b.c\r\n\r\nx", Encoding.UTF8, "message/rfc822"), Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<EmailMessage> WaitForReplyAsync(ChatXApiFactory api, int count)
    {
        for (var i = 0; i < 100; i++)
        {
            var replies = api.Emails.Sent.Where(m => m.Tag == SupportEmailService.ReplyTag).ToList();
            if (replies.Count >= count)
            {
                return replies[count - 1];
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("No support reply was emailed.");
    }
}
