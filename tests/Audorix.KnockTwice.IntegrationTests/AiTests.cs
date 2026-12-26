using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 88: AI providers of organizations, their limits, and translating messages. The providers are simulated.</summary>
public sealed partial class AiTests
{
    private const string Key = "organization-ai-key";

    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Translation_is_off_until_an_owner_connects_a_provider_that_works(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var message = await team.SayAsync("Hola");

        // An installation with a provider does not switch it on for organizations.
        Assert.Equal((false, "ai_off"), await team.AvailableAsync());
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.TranslateAsync(message)));
        var off = await JsonAsync(await team.Ana.GetAsync(team.Ai));
        Assert.Equal(("off", true, JsonValueKind.Null), (off.GetProperty("source").GetString(), off.GetProperty("canChange").GetBoolean(), off.GetProperty("offered").ValueKind));
        await AssertFieldAsync("ai_not_offered", await team.SetAsync(new { source = "shared", monthlyTokenLimit = 5000 }));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.GetAsync(team.Ai)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, team.Ai, Own())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Delete, team.Ai)).StatusCode);

        // Administrators see it; only owners decide.
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{team.Organization}/members/{team.BenId}", new { role = "administrator" }));
        Assert.False((await JsonAsync(await team.Ben.GetAsync(team.Ai))).GetProperty("canChange").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, team.Ai, Own())).StatusCode);

        foreach (var endpoint in new[] { "", "ai.example.org", "http://ai.example.org", "https://user:pass@ai.example.org", "https://ai.example.org/?x=1", "file:///c:/x" })
        {
            await AssertFieldAsync("ai_endpoint_invalid", await team.SetAsync(Own(endpoint: endpoint)));
        }

        await AssertFieldAsync("ai_model_required", await team.SetAsync(Own(model: " ")));
        await AssertFieldAsync("ai_limit_invalid", await team.SetAsync(Own(limit: 10)));
        await AssertFieldAsync("ai_provider_invalid", await team.SetAsync(Own(kind: "Ollama")));
        await AssertFieldAsync("ai_key_required", await team.SetAsync(Own(kind: "Anthropic", key: null)));
        await AssertFieldAsync("choice_invalid", await team.SetAsync(new { source = "off" }));
        Assert.Empty(ai.Requests);

        ai.Failure = HttpStatusCode.Unauthorized;
        var refused = await team.SetAsync(Own());
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "ai_key_rejected"), (refused.StatusCode, await ErrorCodeAsync(refused)));
        ai.Failure = null;
        Assert.Equal((false, "ai_off"), await team.AvailableAsync());

        var saved = await JsonAsync(await team.SetAsync(Own()));
        Assert.Equal(("own", true, "ai.example.org", false), (saved.GetProperty("source").GetString(), saved.GetProperty("hasKey").GetBoolean(),
            saved.GetProperty("receiver").GetProperty("host").GetString(), saved.GetProperty("receiver").GetProperty("local").GetBoolean()));
        Assert.DoesNotContain(Key, saved.GetRawText(), StringComparison.Ordinal);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            Assert.DoesNotContain(Key, (await data.AiSettings.AsNoTracking().SingleAsync(Ct)).ProtectedKey!, StringComparison.Ordinal);
            Assert.DoesNotContain(await data.AuditEntries.AsNoTracking().ToListAsync(Ct), e => JsonSerializer.Serialize(e).Contains(Key, StringComparison.Ordinal));
        }

        Assert.Equal((true, null), await team.AvailableAsync());
        Assert.Equal("[en] Hola", await team.TranslatedAsync(message));
        Assert.Equal(("ai.example.org", "Bearer " + Key, "own-model"), ai.Last);

        // The saved key is only used for the same address: nobody can have it sent somewhere else.
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(key: null, model: "other-model")));
        Assert.Equal(("ai.example.org", "Bearer " + Key, "other-model"), ai.Last);
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(key: null, endpoint: "https://evil.example.org/v1")));
        Assert.Equal(("evil.example.org", (string?)null, "own-model"), ai.Last);
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(key: "rotated")));
        Assert.Equal("Bearer rotated", ai.Last.Key);

        // Claude, without an address.
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(new { source = "own", provider = "Anthropic", model = "claude-opus-5-6", key = "claude-key", monthlyTokenLimit = 5000 }));
        Assert.Equal(("api.anthropic.com", "Bearer claude-key", "claude-opus-5-6"), ai.Last);
        Assert.Equal("[en] Adiós", await team.TranslatedAsync(await team.SayAsync("Adiós")));

        // Off: nothing is sent any more, and the key is gone.
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Ai));
        var count = ai.Requests.Count;
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.TranslateAsync(await team.SayAsync("Buenos días"))));
        Assert.Equal(count, ai.Requests.Count);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().AiSettings.AsNoTracking().ToListAsync(Ct));
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task The_installations_provider_serves_personal_chats_and_organizations_that_choose_it(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        await BecomeContactsAsync(team.Ana, team.AnaId, team.Ben, team.BenId);
        var direct = (await JsonAsync(await team.Ana.PostAsync("/api/v1/conversations/direct", new { userId = team.BenId }))).GetProperty("id").GetGuid();
        var personal = await SayAsync(team.Ben, direct, "Hola");
        Assert.Equal("[en] Hola", await TranslatedAsync(team.Ana, direct, personal));
        Assert.Equal(("shared.example.org", "Bearer shared-key", "shared-model"), ai.Last);
        var receiver = (await JsonAsync(await team.Ana.GetAsync($"/api/v1/conversations/{direct}/translation"))).GetProperty("receiver");
        Assert.Equal(("shared.example.org", true), (receiver.GetProperty("host").GetString(), receiver.GetProperty("shared").GetBoolean()));

        // Personal chats cost the installation, so they need its permission.
        var ben = await JsonAsync(await team.Ben.GetAsync($"/api/v1/conversations/{direct}/translation"));
        Assert.Equal((false, "ai_not_allowed"), (ben.GetProperty("available").GetBoolean(), ben.GetProperty("reason").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.PostAsync($"/api/v1/conversations/{direct}/messages/{personal}/translate", new { targetLanguage = "en" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{direct}/translation", new { automatic = true })).StatusCode);

        // Offered by the installation's administrators, while the server runs.
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, "/api/v1/admin/settings", new { values = new Dictionary<string, object?> { ["AI:OfferToOrganizations"] = true } }));
        Assert.Equal((false, "ai_off"), await team.AvailableAsync());
        var saved = await JsonAsync(await team.SetAsync(new { source = "shared", monthlyTokenLimit = 5000 }));
        Assert.Equal(("shared", "shared.example.org"), (saved.GetProperty("source").GetString(), saved.GetProperty("receiver").GetProperty("host").GetString()));
        Assert.Equal("[en] Buenas", await team.TranslatedAsync(await team.SayAsync("Buenas")));
        Assert.Equal(1, (await team.UsageAsync()).GetProperty("requests").GetInt64()); // The personal one is not theirs.

        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, "/api/v1/admin/settings", new { values = new Dictionary<string, object?> { ["AI:OfferToOrganizations"] = false } }));
        Assert.Equal((false, "ai_not_offered"), await team.AvailableAsync());
        Assert.Equal("ai_not_offered", (await JsonAsync(await team.Ana.GetAsync(team.Ai))).GetProperty("error").GetString());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Translation_stops_at_the_monthly_limit_and_owners_hear_of_it_once(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi { Tokens = (0, 0) };
        var clock = new AdjustableTime();
        // From the 25th of a month, so that the test never crosses into the next one by itself.
        var now = DateTimeOffset.UtcNow;
        clock.Offset = new DateTimeOffset(now.Year, now.Month, 25, 12, 0, 0, TimeSpan.Zero).AddMonths(1) - now;
        await using var api = await StartAiAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(limit: 1000)));
        Assert.Equal(0, await WarnAsync(api));

        ai.Tokens = (700, 100);
        var first = await team.SayAsync("Uno");
        Assert.Equal("[en] Uno", await team.TranslatedAsync(first));
        api.Emails.Fail = true;
        Assert.Equal(1, await WarnAsync(api)); // Email does not work: tried again.
        api.Emails.Fail = false;
        Assert.Equal(1, await WarnAsync(api));
        Assert.Equal(0, await WarnAsync(api));
        Assert.Contains("80%", Assert.Single(api.Emails.To("ana@example.org", "ai-limit")).TextBody, StringComparison.Ordinal);
        Assert.Empty(api.Emails.To("ben@example.org", "ai-limit"));

        // The request that passes the limit is still answered; then it stops.
        Assert.Equal("[en] Dos", await team.TranslatedAsync(await team.SayAsync("Dos")));
        var third = await team.SayAsync("Tres");
        Assert.Equal((false, "ai_limit_reached"), await team.AvailableAsync());
        var stopped = await team.TranslateAsync(third);
        Assert.Equal((HttpStatusCode.Conflict, "ai_limit_reached"), (stopped.StatusCode, await ErrorCodeAsync(stopped)));
        Assert.Equal("[en] Uno", await team.TranslatedAsync(first)); // Already translated.
        Assert.Equal(1, await WarnAsync(api));
        Assert.Equal(0, await WarnAsync(api));
        Assert.Equal(2, api.Emails.To("ana@example.org", "ai-limit").Count);
        var usage = await team.UsageAsync();
        Assert.Equal((1400, 200), (usage.GetProperty("inputTokens").GetInt64(), usage.GetProperty("outputTokens").GetInt64()));

        // An owner raises the limit, or the next month begins.
        ai.Tokens = (10, 10);
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(limit: 5000, key: null)));
        Assert.Equal("[en] Tres", await team.TranslatedAsync(third));
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(limit: 1000, key: null)));
        Assert.Equal((false, "ai_limit_reached"), await team.AvailableAsync());
        clock.Offset += TimeSpan.FromDays(7);
        Assert.Equal((true, null), await team.AvailableAsync());
        Assert.Equal("[en] Cuatro", await team.TranslatedAsync(await team.SayAsync("Cuatro")));
        var months = (await JsonAsync(await team.Ana.GetAsync(team.Ai))).GetProperty("usage");
        Assert.Equal(2, months.GetArrayLength());

        // Many at once: reservations keep them from running far over the limit.
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own(limit: 1100, key: null)));
        ai.Tokens = (300, 50);
        ai.Delay = TimeSpan.FromMilliseconds(300);
        var messages = new List<Guid>();
        for (var i = 0; i < 12; i++)
        {
            messages.Add(await team.SayAsync("Hola a todos, número " + new string('x', i + 1)));
        }

        var before = ai.Requests.Count;
        var answers = await Task.WhenAll(messages.Select(team.TranslateAsync));
        Assert.InRange(ai.Requests.Count - before, 1, 6);
        Assert.Equal(ai.Requests.Count - before, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        Assert.All(answers.Where(a => a.StatusCode != HttpStatusCode.OK), a => Assert.Equal(HttpStatusCode.Conflict, a.StatusCode));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Translations_go_with_the_text_they_were_made_from(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own()));

        // Kept once, also when two people ask at the same time.
        var message = await team.SayAsync("Mira `código` en https://example.org/hola");
        ai.Delay = TimeSpan.FromMilliseconds(200);
        Assert.All(await Task.WhenAll(team.TranslateAsync(message), team.TranslateAsync(message)), r => AssertStatus(HttpStatusCode.OK, r));
        ai.Delay = TimeSpan.Zero;
        Assert.Equal("[en] Mira `código` en https://example.org/hola", await team.TranslatedAsync(message));
        Assert.DoesNotContain(ai.Requests, r => r.Body.Contains("example.org/hola", StringComparison.Ordinal) || r.Body.Contains("digo`", StringComparison.Ordinal));
        Assert.Equal(1, await CountAsync(api));

        // Edited.
        AssertStatus(HttpStatusCode.OK, await team.Ben.SendAsync(HttpMethod.Put, team.Message(message), new { body = "Otra cosa" }));
        Assert.Equal(0, await CountAsync(api));
        Assert.Equal("[en] Otra cosa", await team.TranslatedAsync(message));

        // Deleted.
        AssertStatus(HttpStatusCode.NoContent, await team.Ben.SendAsync(HttpMethod.Delete, team.Message(message)));
        Assert.Equal(0, await CountAsync(api));
        await AssertFieldAsync("translation_text_required", await team.TranslateAsync(message));

        // Deleted while the provider was working.
        var late = await team.SayAsync("Secreto");
        ai.Delay = TimeSpan.FromSeconds(2);
        var translating = team.TranslateAsync(late);
        await ai.ReceivedAsync("Secreto");
        AssertStatus(HttpStatusCode.NoContent, await team.Ben.SendAsync(HttpMethod.Delete, team.Message(late)));
        await translating;
        ai.Delay = TimeSpan.Zero;
        Assert.Equal(0, await CountAsync(api));

        // Nothing to translate: nothing is sent.
        var requests = ai.Requests.Count;
        Assert.Equal("https://example.org 👍", await team.TranslatedAsync(await team.SayAsync("https://example.org 👍")));
        Assert.Equal(requests, ai.Requests.Count);

        // Somebody outside the channel cannot have its messages translated.
        var kept = await team.SayAsync("Hola");
        var (eve, eveId) = await SignedInAsync(api, "eve@example.org", "Eve");
        using var _ = eve;
        await Team.AllowAsync(team.Ana, eveId);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.PostAsync(team.Message(kept) + "/translate", new { targetLanguage = "en" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eve.GetAsync(team.Ai)).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Every_member_reads_in_their_own_language_and_decides_for_themselves(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var translation = $"/api/v1/conversations/{team.Channel}/translation";
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ben.SendAsync(HttpMethod.Put, translation, new { automatic = true })));
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own()));

        // Ben has no permission from the installation, and needs none here. Threads work like the chat.
        var message = (await JsonAsync(await team.Ana.PostAsync($"/api/v1/conversations/{team.Channel}/messages",
            new { clientMessageId = "m1", body = "Hola @Ben, mira", mentionUserIds = new[] { team.BenId } }))).GetProperty("id").GetGuid();
        var reply = (await JsonAsync(await team.Ana.PostAsync($"/api/v1/conversations/{team.Channel}/messages",
            new { clientMessageId = "m2", body = "Otra", threadRootId = message }))).GetProperty("id").GetGuid();
        Assert.Equal("[en] Hola @Ben, mira", await TranslatedAsync(team.Ben, team.Channel, message));
        Assert.DoesNotContain("Ben", ai.Requests.Last().Body, StringComparison.Ordinal);
        Assert.Equal("[en] Otra", await TranslatedAsync(team.Ben, team.Channel, reply));
        await AssertFieldAsync("language_invalid", await team.Ben.PostAsync(team.Message(message) + "/translate", new { targetLanguage = "xx" }));

        // Automatic for Ben only, on all his devices, until he leaves.
        async Task<bool> AutomaticAsync(ApiSession who) => (await JsonAsync(await who.GetAsync(translation))).GetProperty("automatic").GetBoolean();
        Assert.False(await AutomaticAsync(team.Ben));
        Assert.True((await JsonAsync(await team.Ben.SendAsync(HttpMethod.Put, translation, new { automatic = true }))).GetProperty("automatic").GetBoolean());
        Assert.Equal((true, false), (await AutomaticAsync(team.Ben), await AutomaticAsync(team.Ana)));

        // It can be switched off in every state.
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Ai));
        AssertStatus(HttpStatusCode.OK, await team.Ben.SendAsync(HttpMethod.Put, translation, new { automatic = false }));
        Assert.False(await AutomaticAsync(team.Ben));

        // The reading language belongs to the account and follows the display language at first.
        const string Preferences = "/api/v1/users/me/preferences";
        static string? Language(JsonElement me) => me.GetProperty("preferences").GetProperty("translationLanguage").GetString();
        Assert.Null(Language(await JsonAsync(await team.Ben.GetAsync("/api/v1/users/me"))));
        Assert.Equal("fr", Language(await JsonAsync(await team.Ben.SendAsync(HttpMethod.Put, Preferences, new { translationLanguage = "fr" }))));
        await AssertFieldAsync("language_invalid", await team.Ben.SendAsync(HttpMethod.Put, Preferences, new { translationLanguage = "xx" }));
        Assert.Equal("fr", Language(await JsonAsync(await team.Ben.SendAsync(HttpMethod.Put, Preferences, new { uiLanguage = "es" }))));
        Assert.Null(Language(await JsonAsync(await team.Ben.SendAsync(HttpMethod.Put, Preferences, new { translationLanguage = "display" }))));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_failing_provider_leaves_the_chat_working_and_owners_see_why(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartAiAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.SetAsync(Own()));
        var message = await team.SayAsync("Hola");
        var before = await team.UsageAsync();

        ai.Failure = HttpStatusCode.InternalServerError;
        var failed = await team.TranslateAsync(message);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "ai_provider_unavailable"), (failed.StatusCode, await ErrorCodeAsync(failed)));
        Assert.Equal("ai_provider_unavailable", (await JsonAsync(await team.Ana.GetAsync(team.Ai))).GetProperty("error").GetString());
        Assert.Equal(before.GetProperty("inputTokens").GetInt64(), (await team.UsageAsync()).GetProperty("inputTokens").GetInt64());
        Assert.All(ai.Requests, r => Assert.Equal("ai.example.org", r.Host)); // No other provider is asked instead.
        await team.SayAsync("Todo sigue");

        ai.Failure = null;
        Assert.Equal("[en] Hola", await team.TranslatedAsync(message));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await team.Ana.GetAsync(team.Ai))).GetProperty("error").ValueKind);

        // Lost code is not shown as a translation.
        ai.DropMarks = true;
        Assert.Equal("ai_response_invalid", await ErrorCodeAsync(await team.TranslateAsync(await team.SayAsync("Usa `rm -r build`"))));
    }

    [Fact]
    public async Task An_organizations_address_cannot_lead_into_the_servers_network()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAiAsync(db, null, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        foreach (var host in new[] { "127.0.0.1", "localhost", "[::1]", "169.254.169.254" })
        {
            var response = await team.SetAsync(Own(endpoint: $"https://{host}:{port}/v1"));
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "ai_provider_unavailable"), (response.StatusCode, await ErrorCodeAsync(response)));
        }

        Assert.False(listener.Pending());
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Upgrading_removes_copies_of_changed_text_and_keeps_the_rest(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAiAsync(db, new FakeAi(), new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var (kept, edited, deleted) = (await team.SayAsync("Hola"), await team.SayAsync("Nuevo"), await team.SayAsync("Borrado"));
        AssertStatus(HttpStatusCode.NoContent, await team.Ben.SendAsync(HttpMethod.Delete, team.Message(deleted)));

        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
        var all = data.Database.GetMigrations().ToList();
        var migrator = data.GetService<IMigrator>();
        await migrator.MigrateAsync(all[all.FindIndex(m => m.EndsWith("_Phase88AiProviders", StringComparison.Ordinal)) - 1], cancellationToken: Ct);
        foreach (var (id, original) in new[] { (kept, "Hola"), (edited, "Viejo"), (deleted, "Borrado") })
        {
            await data.Database.ExecuteSqlAsync($"INSERT INTO message_translations (id, message_id, conversation_id, target_language, source_sha256, original_text, translated_text, created_at_utc) VALUES ({Guid.NewGuid()}, {id}, {team.Channel}, 'en', 'x', {original}, 'y', {DateTimeOffset.UtcNow})", Ct);
        }

        await migrator.MigrateAsync(cancellationToken: Ct);
        Assert.Equal([kept], await data.MessageTranslations.AsNoTracking().Select(t => t.MessageId).ToListAsync(Ct));
    }

    private static object Own(string? endpoint = "https://ai.example.org/v1", string? model = "own-model", string? key = Key, long limit = 100_000, string kind = "OpenAICompatible") =>
        new { source = "own", provider = kind, endpoint, model, key, monthlyTokenLimit = limit };

    private static async Task AssertFieldAsync(string code, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static async Task<int> WarnAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<AiService>().WarnAsync(Ct)).Count;
    }

    private static async Task<int> CountAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().MessageTranslations.CountAsync(Ct);
    }

    private static async Task<Guid> SayAsync(ApiSession author, Guid conversation, string text) =>
        (await JsonAsync(await author.PostAsync($"/api/v1/conversations/{conversation}/messages", new { clientMessageId = Guid.NewGuid().ToString("N"), body = text }))).GetProperty("id").GetGuid();

    private static async Task<string?> TranslatedAsync(ApiSession reader, Guid conversation, Guid message)
    {
        var response = await reader.PostAsync($"/api/v1/conversations/{conversation}/messages/{message}/translate", new { targetLanguage = "en" });
        AssertStatus(HttpStatusCode.OK, response);
        return (await JsonAsync(response)).GetProperty("translation").GetString();
    }

    private static Task<ChatXApiFactory> StartAiAsync(TestDatabase db, FakeAi? ai, AdjustableTime clock, Dictionary<string, string?>? more = null) =>
        StartAsync(db, new(more ?? [])
        {
            ["Identity:SessionLifetime"] = "90.00:00:00",
            ["AI:Translation:Provider"] = "OpenAICompatible",
            ["AI:Translation:Endpoint"] = "https://shared.example.org/v1",
            ["AI:Translation:Model"] = "shared-model",
            ["AI:Translation:ApiKey"] = "shared-key",
        }, services =>
        {
            services.Remove(services.Single(s => s.ImplementationType?.Name == "AiLimitWarningWorker")); // The test decides when.
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
            if (ai is not null)
            {
                foreach (var name in new[] { "ai", "ai-organization" })
                {
                    services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => new Unowned(ai));
                }
            }
        });

    /// <summary>Ana owns the organization and may translate; Ben writes in its channel.</summary>
    private sealed class Team(ApiSession ana, Guid anaId, ApiSession ben, Guid benId, Guid organization, Guid channel) : IDisposable
    {
        public ApiSession Ana => ana;

        public Guid AnaId => anaId;

        public ApiSession Ben => ben;

        public Guid BenId => benId;

        public Guid Organization => organization;

        public Guid Channel => channel;

        public string Ai => $"/api/v1/organizations/{organization}/ai/translation";

        public static async Task<Team> OpenAsync(ChatXApiFactory api)
        {
            var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
            var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
            await AdministrationTests.GrantAsync(api, anaId, Roles.InstallationAdministrator);
            await AllowAsync(ana, anaId);
            var organization = await CreateOrganizationAsync(ana, (ben, "ben@example.org"));
            var workspaces = $"/api/v1/organizations/{organization}/workspaces";
            var workspace = (await JsonAsync(await ana.GetAsync(workspaces))).EnumerateArray().First().GetProperty("id").GetGuid();
            var channel = (await JsonAsync(await ana.PostAsync($"{workspaces}/{workspace}/channels", new { name = "general", visibility = "public" }))).GetProperty("channel").GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"{workspaces}/{workspace}/members", new { userId = benId }));
            AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"/api/v1/channels/{channel}/join"));
            return new Team(ana, anaId, ben, benId, organization, channel);
        }

        /// <summary>Translating is a permission of its own, also for administrators.</summary>
        public static async Task AllowAsync(ApiSession admin, Guid userId)
        {
            const string Access = "/api/v1/admin/access-control";
            var name = "Translators " + userId;
            var role = (await JsonAsync(await admin.PostAsync($"{Access}/roles", new { name, permissions = new[] { new { key = "messages.translate", effect = "allow" } } }))).GetProperty("id").GetGuid();
            var group = (await JsonAsync(await admin.PostAsync($"{Access}/groups", new { name, description = "" }))).GetProperty("id").GetGuid();
            AssertStatus(HttpStatusCode.OK, await admin.PostAsync($"{Access}/roles/{role}/groups/{group}"));
            AssertStatus(HttpStatusCode.OK, await admin.PostAsync($"{Access}/groups/{group}/members/{userId}"));
        }

        public string Message(Guid id) => $"/api/v1/conversations/{channel}/messages/{id}";

        public Task<HttpResponseMessage> SetAsync(object body) => ana.SendAsync(HttpMethod.Put, Ai, body);

        public Task<Guid> SayAsync(string text) => AiTests.SayAsync(ben, channel, text);

        public Task<HttpResponseMessage> TranslateAsync(Guid message) => ana.PostAsync(Message(message) + "/translate", new { targetLanguage = "en" });

        public Task<string?> TranslatedAsync(Guid message) => AiTests.TranslatedAsync(ana, channel, message);

        public async Task<(bool Available, string? Reason)> AvailableAsync()
        {
            var answer = await JsonAsync(await ana.GetAsync($"/api/v1/conversations/{channel}/translation"));
            return (answer.GetProperty("available").GetBoolean(), answer.GetProperty("reason").GetString());
        }

        public async Task<JsonElement> UsageAsync() => (await JsonAsync(await ana.GetAsync(Ai))).GetProperty("usage")[0];

        public void Dispose()
        {
            ana.Dispose();
            ben.Dispose();
        }
    }

    private sealed class Unowned(HttpMessageHandler inner) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _inner = new(inner, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _inner.SendAsync(request, cancellationToken);
    }

    private sealed record Received(string Host, string? Key, string Model, string Body);

    /// <summary>Answers "[en] " and the text, through both interfaces.</summary>
    private sealed partial class FakeAi : HttpMessageHandler
    {
        public ConcurrentQueue<Received> Requests { get; } = new();

        public (string Host, string? Key, string Model) Last => Requests.Last() is var r ? (r.Host, r.Key, r.Model) : default;

        public HttpStatusCode? Failure { get; set; }

        public (int Input, int Output) Tokens { get; set; } = (20, 5);

        public TimeSpan Delay { get; set; }

        public bool DropMarks { get; set; }

        /// <summary>What is said in every recording (Phase 91).</summary>
        public string Spoken { get; set; } = "Hello everybody";

        /// <summary>The answer when asked for a language (Phase 90).</summary>
        public string Recognized { get; set; } = "es";

        public async Task ReceivedAsync(string text)
        {
            while (!Requests.Any(r => r.Body.Contains(text, StringComparison.Ordinal)))
            {
                await Task.Delay(20, Ct);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/audio/transcriptions", StringComparison.Ordinal))
            {
                return await ListenAsync(request, cancellationToken);
            }

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var json = JsonDocument.Parse(body);
            var claude = request.RequestUri!.AbsolutePath == "/v1/messages";
            Requests.Enqueue(new Received(request.RequestUri.Host, request.Headers.Authorization?.ToString(), json.RootElement.GetProperty("model").GetString()!, body));
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            if (Failure is { } failure)
            {
                return new HttpResponseMessage(failure) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            }

            var content = json.RootElement.GetProperty("messages").EnumerateArray().Last().GetProperty("content");
            var text = "[en] " + (content.ValueKind == JsonValueKind.String ? content.GetString() : content[0].GetProperty("text").GetString());
            if (DropMarks)
            {
                text = "[en] Use the command";
            }

            if (body.Contains("Which language is", StringComparison.Ordinal))
            {
                text = Recognized;
            }

            object answer = claude
                ? new { id = "msg_1", type = "message", role = "assistant", model = "claude-opus-5-6", content = new[] { new { type = "text", text } }, stop_reason = "end_turn", usage = new { input_tokens = Tokens.Input, output_tokens = Tokens.Output } }
                : new { choices = new[] { new { finish_reason = "stop", message = new { content = text } } }, usage = new { prompt_tokens = Tokens.Input, completion_tokens = Tokens.Output } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(answer), Encoding.UTF8, "application/json") };
        }
    }
}
