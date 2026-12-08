using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.IntegrationTests.Support;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>
/// Activity, "Needs my reply" (Phase 65): direct messages, mentions by name and replies to you that
/// you have not answered; writing in the conversation or "Done" clears them.
/// </summary>
public sealed class NeedsReplyTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private const string NeedsReply = "/api/v1/activity/needs-reply";

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Lists_what_waits_for_an_answer_until_answered_or_done(string provider)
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

        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Team", userIds = new[] { benId, carlId } }))).GetProperty("id").GetGuid();
        var directMessages = $"/api/v1/conversations/{direct}/messages";
        var groupMessages = $"/api/v1/conversations/{group}/messages";

        // Nothing yet; group chatter that does not address Ana stays out.
        Assert.Empty(await ItemsAsync(ana));
        AssertStatus(HttpStatusCode.Created, await carl.PostAsync(groupMessages, new { clientMessageId = "c1", body = "Morning all" }));
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync(groupMessages, new { clientMessageId = "b0", body = "@everyone standup in 5" }));
        Assert.Empty(await ItemsAsync(ana));

        // Two direct messages from Ben, a mention by Carl, and a reply to Ana's own message.
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync(directMessages, new { clientMessageId = "b1", body = "Got a minute?" }));
        var second = await JsonAsync(await ben.PostAsync(directMessages, new { clientMessageId = "b2", body = "About the invoice" }));
        var question = await JsonAsync(await ana.PostAsync(groupMessages, new { clientMessageId = "a1", body = "Who has the keys?" }));
        AssertStatus(HttpStatusCode.Created, await carl.PostAsync(groupMessages,
            new { clientMessageId = "c2", body = "I do", replyToId = question.GetProperty("id").GetGuid() }));

        var items = await ItemsAsync(ana);
        Assert.Equal(2, items.Count);
        var fromGroup = items.Single(i => i.GetProperty("conversationId").GetGuid() == group);
        Assert.Equal("reply", fromGroup.GetProperty("reason").GetString());
        Assert.Equal("I do", fromGroup.GetProperty("entry").GetProperty("body").GetString());
        var fromBen = items.Single(i => i.GetProperty("conversationId").GetGuid() == direct);
        Assert.Equal("direct", fromBen.GetProperty("reason").GetString());
        Assert.Equal(2, fromBen.GetProperty("waiting").GetInt32());
        Assert.Equal("About the invoice", fromBen.GetProperty("entry").GetProperty("body").GetString());
        // Ben's own list: Ana wrote in the group after his @everyone, and he was not addressed.
        Assert.Empty(await ItemsAsync(ben));

        // A mention by name counts; answering in the conversation clears it.
        AssertStatus(HttpStatusCode.Created, await carl.PostAsync(groupMessages, new { clientMessageId = "c3", body = "@Ana thoughts?", mentionUserIds = new[] { anaId } }));
        Assert.Equal("mention", (await ItemsAsync(ana)).Single(i => i.GetProperty("conversationId").GetGuid() == group).GetProperty("reason").GetString());
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync(groupMessages, new { clientMessageId = "a2", body = "Looks good" }));
        Assert.DoesNotContain(await ItemsAsync(ana), i => i.GetProperty("conversationId").GetGuid() == group);

        // "Done" without replying; a newer message brings the conversation back.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/reply-done",
            new { sequence = second.GetProperty("sequence").GetInt64() }));
        Assert.Empty(await ItemsAsync(ana));
        AssertStatus(HttpStatusCode.Created, await ben.PostAsync(directMessages, new { clientMessageId = "b3", body = "Never mind, sorted" }));
        Assert.Equal(1, Assert.Single(await ItemsAsync(ana)).GetProperty("waiting").GetInt32());

        // Only participants may mark a conversation done.
        Assert.Equal(HttpStatusCode.NotFound,
            (await carl.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/reply-done", new { sequence = 1 })).StatusCode);
    }

    private static async Task<List<JsonElement>> ItemsAsync(ApiSession client) =>
        (await JsonAsync(await client.GetAsync(NeedsReply))).EnumerateArray().ToList();
}
