using System.Net;
using System.Text.Json;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>Phase 92: voice notes as text, on request and for everybody who can read the message.</summary>
public sealed partial class AiTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_voice_note_is_written_down_once_for_everybody_and_goes_with_its_message(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (ai, clock) = (new FakeAi { Spoken = " See you at ten " }, new AdjustableTime());
        await using var api = await StartSpeechAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        var (carl, carlId) = await TestUsers.SignedInAsync(api, "carl@example.org", "Carl");
        using var outsider = carl;
        var (message, file) = await SpeakAsync(team.Ana, team.Channel, 7);

        // Speech-to-text alone is not enough: owners allow voice notes separately.
        Assert.Equal((false, "ai_off"), await CanTranscribeAsync(team.Ben, team.Channel));
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ana.SendAsync(HttpMethod.Put, Speech(team) + "/voice-notes", new { allowed = true })));
        Assert.False((await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()))).GetProperty("voiceNotes").GetBoolean());
        Assert.Equal((false, "ai_off"), await CanTranscribeAsync(team.Ben, team.Channel));
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ben.PostAsync(Transcript(file))));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, Speech(team) + "/voice-notes", new { allowed = true })).StatusCode);
        await AllowVoiceNotesAsync(team, true);
        Assert.True((await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening(50)))).GetProperty("voiceNotes").GetBoolean()); // Stays with another limit.
        Assert.Equal((true, null), await CanTranscribeAsync(team.Ben, team.Channel));

        // Only sent audio of up to five minutes, for people who can read it.
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync(Transcript(file))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(Transcript(file))).StatusCode);
        var unsent = await JsonAsync(await team.Ana.UploadAsync($"/api/v1/conversations/{team.Channel}/attachments", "a.wav", Wave(1), "audio/wav"));
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ana.PostAsync(Transcript(unsent.GetProperty("id").GetGuid()))).StatusCode);
        var (_, picture) = await SendFileAsync(team.Ana, team.Channel, "a.png", TestFiles.Png(), "image/png");
        await AssertFieldAsync("ai_audio_invalid", await team.Ben.PostAsync(Transcript(picture)));
        var (_, lengthy) = await SpeakAsync(team.Ana, team.Channel, 320);
        await AssertFieldAsync("ai_voice_note_too_long", await team.Ben.PostAsync(Transcript(lengthy)));

        var sent = ai.Requests.Count;
        var used = await ListenedAsync(team);
        var cursor = (await JsonAsync(await team.Ana.GetAsync("/api/v1/changes/cursor"))).GetProperty("cursor").GetString()!;
        Assert.Equal("none", (await JsonAsync(await team.Ben.GetAsync(Transcript(file)))).GetProperty("state").GetString());
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        Assert.Equal("See you at ten", (await TranscriptAsync(team.Ben, file, "done")).GetProperty("text").GetString());
        Assert.Equal("See you at ten", await ShownAsync(team.Ana, team.Channel, message));

        // Apps that were offline get it as well, and nobody pays twice.
        var changes = await JsonAsync(await team.Ana.GetAsync($"/api/v1/changes?since={Uri.EscapeDataString(cursor)}"));
        Assert.Contains("See you at ten", changes.GetRawText(), StringComparison.Ordinal);
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Transcript(file)));
        Assert.Equal((sent + 1, used + 7), (ai.Requests.Count, await ListenedAsync(team)));

        // Editing the text of the message changes nothing; what is written down stays when it is switched off.
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, team.Message(message), new { body = "Listen" }));
        await AllowVoiceNotesAsync(team, false);
        Assert.Equal("See you at ten", await ShownAsync(team.Ben, team.Channel, message));
        await AllowVoiceNotesAsync(team, true);

        // Deleted with the message, and not back with it.
        Assert.Equal((1, 1), await WrittenAsync(api));
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Message(message)));
        Assert.Equal((0, 0), await WrittenAsync(api));
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ben.GetAsync(Transcript(file))).StatusCode);
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync(team.Message(message) + "/restore"));
        Assert.Null(await ShownAsync(team.Ben, team.Channel, message));
        ai.Spoken = "";
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        await TranscriptAsync(team.Ben, file, "done");
        Assert.Equal("", await ShownAsync(team.Ana, team.Channel, message)); // Nobody speaks.

        // The provider of an organization never gets recordings of personal chats.
        await TestUsers.BecomeContactsAsync(team.Ana, team.AnaId, outsider, carlId);
        var direct = (await JsonAsync(await team.Ana.PostAsync("/api/v1/conversations/direct", new { userId = carlId }))).GetProperty("id").GetGuid();
        var (_, personal) = await SpeakAsync(team.Ana, direct, 2);
        Assert.Equal((false, "ai_not_allowed"), await CanTranscribeAsync(team.Ana, direct));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ana.PostAsync(Transcript(personal))).StatusCode);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Voice_notes_can_fail_be_cancelled_and_be_deleted_while_they_are_worked_on(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (ai, clock) = (new FakeAi { Failure = HttpStatusCode.Unauthorized }, new AdjustableTime());
        await using var api = await StartSpeechAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        ai.Failure = null;
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        await AllowVoiceNotesAsync(team, true);
        var (message, file) = await SpeakAsync(team.Ana, team.Channel, 3);

        ai.Failure = HttpStatusCode.Unauthorized;
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        Assert.Equal("ai_key_rejected", (await TranscriptAsync(team.Ana, file, "failed")).GetProperty("error").GetString());

        // Anybody can try again. Others wait for the same text, and only who asked can cancel.
        ai.Failure = null;
        ai.Delay = TimeSpan.FromSeconds(60);
        var sent = ai.Requests.Count;
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        await WaitAsync(() => Task.FromResult(ai.Requests.Count > sent));
        var joined = await JsonAsync(await team.Ana.PostAsync(Transcript(file)));
        Assert.Equal(("running", false), (joined.GetProperty("state").GetString(), joined.GetProperty("canCancel").GetBoolean()));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ana.PostAsync(Transcript(file) + "/cancel")).StatusCode);
        Assert.True((await TranscriptAsync(team.Ben, file, "running")).GetProperty("canCancel").GetBoolean());
        AssertStatus(HttpStatusCode.OK, await team.Ben.PostAsync(Transcript(file) + "/cancel"));
        await TranscriptAsync(team.Ana, file, "cancelled");
        await WaitAsync(() => Task.FromResult(ai.GivenUp == 1));
        Assert.Equal(sent + 1, ai.Requests.Count);

        // Owners change their mind: voice notes stop, the try-out in the settings does not.
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        await WaitAsync(() => Task.FromResult(ai.Requests.Count == sent + 2));
        AssertStatus(HttpStatusCode.Accepted, await RecordAsync(team, 1));
        await AllowVoiceNotesAsync(team, false);
        Assert.Equal("ai_off", (await TranscriptAsync(team.Ben, file, "cancelled")).GetProperty("error").GetString());
        await TrialAsync(team, "running");
        await AllowVoiceNotesAsync(team, true);
        var trial = await TrialAsync(team, "running");
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync($"{Speech(team)}/trial/{trial.GetProperty("id").GetGuid()}/cancel"));

        // The message is deleted while the provider works.
        sent = ai.Requests.Count;
        var givenUp = ai.GivenUp;
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        await WaitAsync(() => Task.FromResult(ai.Requests.Count > sent));
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Message(message)));
        await WaitAsync(() => Task.FromResult(ai.GivenUp > givenUp));
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
        Assert.False(await data.AiJobs.AnyAsync(j => j.AttachmentId != null, Ct));
        Assert.False(await data.AttachmentTranscripts.AnyAsync(Ct));
    }

    private static string Transcript(Guid file) => $"/api/v1/attachments/{file}/transcript";

    private static async Task AllowVoiceNotesAsync(Team team, bool allowed) =>
        Assert.Equal(allowed, (await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, Speech(team) + "/voice-notes", new { allowed }))).GetProperty("voiceNotes").GetBoolean());

    private static Task<(Guid Message, Guid File)> SpeakAsync(ApiSession author, Guid conversation, int seconds) => SendFileAsync(author, conversation, "voice-note.wav", Wave(seconds), "audio/wav");

    private static async Task<(Guid Message, Guid File)> SendFileAsync(ApiSession author, Guid conversation, string name, byte[] content, string type)
    {
        var file = (await JsonAsync(await author.UploadAsync($"/api/v1/conversations/{conversation}/attachments", name, content, type))).GetProperty("id").GetGuid();
        var message = await JsonAsync(await author.PostAsync($"/api/v1/conversations/{conversation}/messages", new { clientMessageId = Guid.NewGuid().ToString("N"), body = "", attachmentIds = new[] { file } }));
        return (message.GetProperty("id").GetGuid(), file);
    }

    private static async Task<(bool Available, string? Reason)> CanTranscribeAsync(ApiSession reader, Guid conversation)
    {
        var answer = await JsonAsync(await reader.GetAsync($"/api/v1/conversations/{conversation}/transcription"));
        return (answer.GetProperty("available").GetBoolean(), answer.GetProperty("reason").GetString());
    }

    private static async Task<JsonElement> TranscriptAsync(ApiSession reader, Guid file, string state)
    {
        JsonElement transcript = default;
        await WaitAsync(async () =>
        {
            transcript = await JsonAsync(await reader.GetAsync(Transcript(file)));
            return transcript.GetProperty("state").GetString() == state;
        });
        return transcript;
    }

    /// <summary>The text as it comes with the message.</summary>
    private static async Task<string?> ShownAsync(ApiSession reader, Guid conversation, Guid message) =>
        (await JsonAsync(await reader.GetAsync($"/api/v1/conversations/{conversation}/history"))).GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == message).GetProperty("attachments")[0].GetProperty("transcript").GetString();

    private static async Task<(int Texts, int Jobs)> WrittenAsync(ChatXApiFactory api)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
        return (await data.AttachmentTranscripts.CountAsync(Ct), await data.AiJobs.CountAsync(Ct));
    }
}
