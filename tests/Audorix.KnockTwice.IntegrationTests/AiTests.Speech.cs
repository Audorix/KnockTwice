using System.Net;
using System.Text;
using System.Text.Json;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 91: speech-to-text, and the queue for AI jobs. The provider is simulated.</summary>
public sealed partial class AiTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Speech_to_text_has_a_provider_and_a_limit_of_its_own(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (ai, clock) = (new FakeAi(), new AdjustableTime());
        await using var api = await StartSpeechAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        var speech = Speech(team);
        Assert.Equal("ai_off", await ErrorCodeAsync(await RecordAsync(team, 3)));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.GetAsync(speech)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.GetAsync(speech + "/trial")).StatusCode);

        // Claude takes no audio, and the limit is in minutes.
        await AssertFieldAsync("ai_provider_invalid", await team.Ana.SendAsync(HttpMethod.Put, speech, Listening(kind: "Anthropic")));
        foreach (var minutes in new long?[] { null, 0, -5, 10_000_001, long.MaxValue })
        {
            await AssertFieldAsync("ai_minutes_invalid", await team.Ana.SendAsync(HttpMethod.Put, speech, Listening(minutes)));
        }

        Assert.Empty(ai.Requests);
        ai.Failure = HttpStatusCode.NotFound; // A service without this function.
        Assert.Equal("ai_request_rejected", await ErrorCodeAsync(await team.Ana.SendAsync(HttpMethod.Put, speech, Listening())));
        ai.Failure = null;

        // Silence is enough for the check, also when nothing is recognized.
        ai.Spoken = "";
        var saved = await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, speech, Listening(5)));
        Assert.Equal(("speech", "own", 5, JsonValueKind.Null), (saved.GetProperty("capability").GetString(), saved.GetProperty("source").GetString(),
            saved.GetProperty("monthlyMinuteLimit").GetInt64(), saved.GetProperty("monthlyTokenLimit").ValueKind));
        Assert.Equal((1, 0), (saved.GetProperty("usage")[0].GetProperty("audioSeconds").GetInt64(), saved.GetProperty("usage")[0].GetProperty("inputTokens").GetInt64()));
        Assert.Equal(("speech.example.org", "Bearer " + Key, "listener"), ai.Last);
        Assert.Contains("audio.wav audio/wav json", ai.Requests.Last().Body, StringComparison.Ordinal);

        // Translation is a decision of its own.
        Assert.Equal("off", (await JsonAsync(await team.Ana.GetAsync(team.Ai))).GetProperty("source").GetString());
        Assert.Equal((false, "ai_off"), await team.AvailableAsync());

        // Emails tell minutes.
        ai.Spoken = "Hello";
        for (var i = 0; i < 4; i++)
        {
            AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 60));
            await TrialAsync(team, "done");
        }

        Assert.Equal(1, await WarnAsync(api));
        Assert.Contains("4 of 5 minutes", api.Emails.To("ana@example.org", "ai-limit").Single().TextBody, StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 60)); // The one that passes the limit is still answered.
        await TrialAsync(team, "done");
        Assert.Equal("ai_limit_reached", await ErrorCodeAsync(await RecordAsync(team, 3)));

        // The installation's provider, where it is offered.
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, "/api/v1/admin/settings", new { values = new Dictionary<string, object?> { ["AI:OfferToOrganizations"] = true } }));
        var shared = await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, speech, new { source = "shared", monthlyMinuteLimit = 60 }));
        Assert.Equal("listen.example.org", shared.GetProperty("receiver").GetProperty("host").GetString());
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 3));
        await TrialAsync(team, "done");
        Assert.Equal(("listen.example.org", "shared-listener"), (ai.Last.Host, ai.Last.Model));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task An_owner_tries_a_recording_that_nobody_else_sees_and_that_is_erased(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (ai, clock) = (new FakeAi { Spoken = " Good morning " }, new AdjustableTime());
        await using var api = await StartSpeechAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await team.Ana.GetAsync(Speech(team) + "/trial"))).GetProperty("trial").ValueKind);

        await AssertFieldAsync("ai_audio_invalid", await team.Ana.UploadAsync(Speech(team) + "/trial", "a.mp3", Wave(3), "audio/mpeg"));
        await AssertFieldAsync("ai_audio_invalid", await team.Ana.UploadAsync(Speech(team) + "/trial", "a.wav", "no sound"u8.ToArray(), "audio/wav"));
        await AssertFieldAsync("ai_audio_too_long", await RecordAsync(team, 70));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await RecordAsync(team, 700)).StatusCode);

        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 3));
        var done = await TrialAsync(team, "done");
        Assert.Equal(("Good morning", 3, 1), (done.GetProperty("text").GetString(), done.GetProperty("audioSeconds").GetInt32(), done.GetProperty("attempts").GetInt32()));
        Assert.Equal(4, await ListenedAsync(team)); // With the check before saving.
        Assert.Equal((1, 0), await StoredAsync(api));

        // Another owner does not see it.
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, $"/api/v1/organizations/{team.Organization}/members/{team.BenId}", new { role = "owner" }));
        Assert.Equal(JsonValueKind.Null, (await JsonAsync(await team.Ben.GetAsync(Speech(team) + "/trial"))).GetProperty("trial").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ben.PostAsync($"{Speech(team)}/trial/{done.GetProperty("id").GetGuid()}/cancel")).StatusCode);

        // Cancelled while the provider works: the request ends, the recording goes, and its time counts.
        ai.Delay = TimeSpan.FromSeconds(60);
        var sent = ai.Requests.Count;
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 10));
        while (ai.Requests.Count == sent)
        {
            await Task.Delay(20, Ct);
        }

        Assert.Equal("ai_job_running", await ErrorCodeAsync(await RecordAsync(team, 3)));
        var running = await TrialAsync(team, "running");
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync($"{Speech(team)}/trial/{running.GetProperty("id").GetGuid()}/cancel"));
        var cancelled = await TrialAsync(team, "cancelled");
        Assert.Equal(JsonValueKind.Null, cancelled.GetProperty("text").ValueKind);
        Assert.Equal((1, 0), await StoredAsync(api));
        await WaitAsync(async () => await ListenedAsync(team) == 14);
        Assert.Equal("ai_job_not_failed", await ErrorCodeAsync(await team.Ana.PostAsync($"{Speech(team)}/trial/{running.GetProperty("id").GetGuid()}/retry")));

        // Erased by the person, or after a day.
        ai.Delay = TimeSpan.Zero;
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, Speech(team) + "/trial"));
        Assert.Equal((0, 0), await StoredAsync(api));
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 3));
        await TrialAsync(team, "done");
        clock.Offset += TimeSpan.FromHours(25);
        await WaitAsync(async () => await StoredAsync(api) == (0, 0));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Failed_jobs_are_tried_again_and_switching_off_stops_them(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (ai, clock) = (new FakeAi(), new AdjustableTime());
        await using var api = await StartSpeechAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));

        // The provider is down: two more attempts, each later.
        ai.Failure = HttpStatusCode.ServiceUnavailable;
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 3));
        for (var attempt = 1; attempt < AiJobService.MaxAttempts; attempt++)
        {
            var expected = attempt;
            var waiting = await TrialAsync(team, "waiting", t => t.GetProperty("attempts").GetInt32() == expected);
            Assert.Equal("ai_provider_unavailable", waiting.GetProperty("error").GetString());
            Assert.NotEqual(JsonValueKind.Null, waiting.GetProperty("nextAttemptAt").ValueKind);
            clock.Offset += TimeSpan.FromMinutes(2);
        }

        var failed = await TrialAsync(team, "failed");
        Assert.Equal((AiJobService.MaxAttempts, "ai_provider_unavailable"), (failed.GetProperty("attempts").GetInt32(), failed.GetProperty("error").GetString()));
        Assert.Equal((1, 1), await StoredAsync(api)); // The recording is kept for another try.
        Assert.Equal(1, await ListenedAsync(team));

        ai.Failure = null;
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync($"{Speech(team)}/trial/{failed.GetProperty("id").GetGuid()}/retry"));
        Assert.Equal("Hello everybody", (await TrialAsync(team, "done")).GetProperty("text").GetString());
        Assert.Equal((1, 0), await StoredAsync(api));

        // A wrong key does not become right by waiting.
        ai.Failure = HttpStatusCode.Unauthorized;
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 3));
        failed = await TrialAsync(team, "failed");
        Assert.Equal((1, "ai_key_rejected"), (failed.GetProperty("attempts").GetInt32(), failed.GetProperty("error").GetString()));

        // Switched off while one waits, and while one runs.
        ai.Failure = HttpStatusCode.ServiceUnavailable;
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 3));
        await TrialAsync(team, "waiting", t => t.GetProperty("attempts").GetInt32() == 1);
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, Speech(team)));
        Assert.Equal("ai_off", (await TrialAsync(team, "cancelled")).GetProperty("error").GetString());
        Assert.Equal((1, 0), await StoredAsync(api));
        var sent = ai.Requests.Count;
        clock.Offset += TimeSpan.FromMinutes(5);
        await Task.Delay(500, Ct);
        Assert.Equal(sent, ai.Requests.Count);

        ai.Failure = null;
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        ai.Delay = TimeSpan.FromSeconds(60);
        sent = ai.Requests.Count;
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 3));
        await WaitAsync(() => Task.FromResult(ai.Requests.Count > sent));
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, Speech(team)));
        Assert.Equal("ai_off", (await TrialAsync(team, "cancelled")).GetProperty("error").GetString());
        await WaitAsync(() => Task.FromResult(ai.GivenUp > 0));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Every_job_has_one_worker_and_every_organization_one_job_at_a_time(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartSpeechAsync(db, new FakeAi(), new AdjustableTime(), worker: false);
        using var team = await Team.OpenAsync(api);
        var other = await TestUsers.CreateOrganizationAsync(team.Ben, (team.Ana, "ana@example.org"));
        await using var scope = api.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAiJobStore>();
        var start = DateTimeOffset.UtcNow;
        AiJob Job(Guid organization, int second) => AiJob.SpeechTrial(Guid.CreateVersion7(), organization, team.AnaId, "audio/wav", 3, start.AddSeconds(second));
        var (first, second, elsewhere) = (Job(team.Organization, 0), Job(team.Organization, 1), Job(other, 2));
        foreach (var job in new[] { first, second, elsewhere })
        {
            await store.AddAsync(job, [1], Ct);
        }

        var now = start.AddSeconds(10).UtcTicks;
        var lease = start.AddMinutes(1).UtcTicks;
        var (one, two, three) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal(first.Id, (await store.ClaimAsync(now, lease, one, Ct))?.Id);
        Assert.Equal(elsewhere.Id, (await store.ClaimAsync(now, lease, two, Ct))?.Id);
        Assert.Null(await store.ClaimAsync(now, lease, three, Ct)); // The second one waits for the first.

        // A worker that has disappeared loses its job, and can no longer write to it.
        var later = start.AddMinutes(2).UtcTicks;
        var again = new List<Guid?>();
        for (var i = 0; i < 2; i++)
        {
            again.Add((await store.ClaimAsync(later, later + TimeSpan.TicksPerMinute, three, Ct))?.Id);
        }

        Assert.Contains(elsewhere.Id, again);
        Assert.False(await store.RenewAsync(elsewhere.Id, two, later + TimeSpan.TicksPerHour, Ct));
        Assert.False(await store.FinishAsync(elsewhere.Id, two, AiJobState.Done, "late", null, later, Ct));
        Assert.True(await store.FinishAsync(elsewhere.Id, three, AiJobState.Done, "in time", null, later, Ct));
        var stored = await store.FindLatestAsync(other, team.AnaId, AiJobKind.SpeechTrial, Ct);
        Assert.Equal(("in time", 2), (stored!.Result, stored.Attempts));

        // An organization that switches off stops only its own.
        Assert.Equal(2, await store.CancelAllAsync(team.Organization, AiCapability.Speech, null, "ai_off", later, Ct));
        Assert.Equal((3, 0), await StoredAsync(api));
    }

    private static string Speech(Team team) => $"/api/v1/organizations/{team.Organization}/ai/speech";

    private static object Listening(long? minutes = 60, string kind = "OpenAICompatible") =>
        new { source = "own", provider = kind, endpoint = "https://speech.example.org/v1", model = "listener", key = Key, monthlyMinuteLimit = minutes };

    private static Task<HttpResponseMessage> RecordAsync(Team team, int seconds) => team.Ana.UploadAsync(Speech(team) + "/trial", "x.wav", Wave(seconds), "audio/wav");

    /// <summary>Waits until the try-out is in this state.</summary>
    private static async Task<JsonElement> TrialAsync(Team team, string state, Func<JsonElement, bool>? also = null)
    {
        JsonElement trial = default;
        await WaitAsync(async () =>
        {
            trial = (await JsonAsync(await team.Ana.GetAsync(Speech(team) + "/trial"))).GetProperty("trial");
            return trial.ValueKind == JsonValueKind.Object && trial.GetProperty("state").GetString() == state && also?.Invoke(trial) != false;
        });
        return trial;
    }

    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 300; i++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail("Not within 15 seconds.");
    }

    private static async Task<long> ListenedAsync(Team team) =>
        (await JsonAsync(await team.Ana.GetAsync(Speech(team)))).GetProperty("usage")[0].GetProperty("audioSeconds").GetInt64();

    private static async Task<(int Jobs, int Recordings)> StoredAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
        return (await data.AiJobs.CountAsync(Ct), await data.AiJobAudio.CountAsync(Ct));
    }

    /// <summary>Silence at 8 kHz, one byte a sample.</summary>
    private static byte[] Wave(int seconds)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write("RIFF"u8);
        writer.Write(36 + (seconds * 8000));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(8000);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write("data"u8);
        writer.Write(seconds * 8000);
        writer.Write(new byte[seconds * 8000]);
        return file.ToArray();
    }

    private static Task<ChatXApiFactory> StartSpeechAsync(TestDatabase db, FakeAi ai, AdjustableTime clock, bool worker = true) => StartAiAsync(db, ai, clock, new()
    {
        ["AI:JobPollInterval"] = worker ? "00:00:00.05" : "00:00:20",
        ["AI:Speech:Provider"] = "OpenAICompatible",
        ["AI:Speech:Endpoint"] = "https://listen.example.org/v1",
        ["AI:Speech:Model"] = "shared-listener",
    });

    private sealed partial class FakeAi
    {
        private int _givenUp;

        /// <summary>Requests that were ended before the answer.</summary>
        public int GivenUp => _givenUp;

        private async Task<HttpResponseMessage> ListenAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (model, format, file) = ("", "", "");
            foreach (var part in Assert.IsType<MultipartFormDataContent>(request.Content))
            {
                switch (part.Headers.ContentDisposition!.Name!.Trim('"'))
                {
                    case "model":
                        model = await part.ReadAsStringAsync(cancellationToken);
                        break;
                    case "response_format":
                        format = await part.ReadAsStringAsync(cancellationToken);
                        break;
                    case "file":
                        file = $"{part.Headers.ContentDisposition.FileName!.Trim('"')} {part.Headers.ContentType}";
                        break;
                }
            }

            Requests.Enqueue(new Received(request.RequestUri!.Host, request.Headers.Authorization?.ToString(), model, $"{file} {format}"));
            try
            {
                await Task.Delay(Delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _givenUp);
                throw;
            }

            return Failure is { } failure
                ? new HttpResponseMessage(failure) { Content = new StringContent("{}", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { text = Spoken }), Encoding.UTF8, "application/json") };
        }
    }
}
