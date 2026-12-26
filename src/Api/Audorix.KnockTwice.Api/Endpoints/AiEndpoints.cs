using System.Globalization;
using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Translation;
using Audorix.KnockTwice.Contracts.V1.Ai;
using Audorix.KnockTwice.Contracts.V1.Conversations;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>An organization's AI providers, and translating messages (Phase 88, ADR-052).</summary>
internal static class AiEndpoints
{
    public static RouteGroupBuilder MapAiEndpoints(this RouteGroupBuilder v1)
    {
        var settings = v1.MapGroup("/organizations/{organizationId:guid}/ai/translation").RequireAuthorization().WithTags("AI");
        MapCapability(settings, AiCapability.Translation, "translation", "a short translation");

        settings.MapPut("/support", async (Guid organizationId, SetSupportTranslationRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetSupportCasesAsync(userId, organizationId, request.Enabled, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Translation, ct)));
        }).WithSummary("Has support cases translated both ways, or not (owners). Off at first, also when translation is on.");

        // Phase 91: speech-to-text, and trying it with a short recording.
        var speech = v1.MapGroup("/organizations/{organizationId:guid}/ai/speech").RequireAuthorization().WithTags("AI");
        MapCapability(speech, AiCapability.Speech, "speech-to-text", "the text of one second of silence");
        speech.MapGet("/trial", async (Guid organizationId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Ok(ToTrial(await service.FindTrialAsync(http.User.RequireUserId(), organizationId, ct))))
            .WithSummary("The caller's newest try-out: waiting, running, or its result (owners). It is erased after 24 hours.");
        speech.MapPost("/trial", async (Guid organizationId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToTrial(await MultipartUpload.ReadFileAsync(http, AiJobService.MaxTrialBytes,
                (_, type, content) => service.StartTrialAsync(http.User.RequireUserId(), organizationId, type, content, ct), ct, "ai_audio_too_long"))))
            .WithSummary("Has a recording of up to one minute turned into text in the background (owners). Field file: WebM, Ogg, MP4 or WAV audio. Replaces the last try-out.");
        speech.MapPost("/trial/{jobId:guid}/cancel", async (Guid organizationId, Guid jobId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Ok(ToTrial(await service.CancelTrialAsync(http.User.RequireUserId(), organizationId, jobId, ct))))
            .WithSummary("Stops a waiting or running try-out and erases the recording.");
        speech.MapPost("/trial/{jobId:guid}/retry", async (Guid organizationId, Guid jobId, HttpContext http, AiJobService service, CancellationToken ct) =>
            TypedResults.Ok(ToTrial(await service.RetryTrialAsync(http.User.RequireUserId(), organizationId, jobId, ct))))
            .WithSummary("Tries a failed one again with the same recording.");
        speech.MapDelete("/trial", async (Guid organizationId, HttpContext http, AiJobService service, CancellationToken ct) =>
        {
            await service.RemoveTrialAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Erases the caller's try-out with its recording and result.");

        // Phase 92: voice notes of conversations, for everybody who can read them.
        speech.MapPut("/voice-notes", async (Guid organizationId, SetVoiceNotesRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetVoiceNotesAsync(userId, organizationId, request.Allowed, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Speech, ct)));
        }).WithSummary("Lets members have voice notes turned into text, or not (owners). Off at first, also when speech-to-text is on.");
        v1.MapGet("/conversations/{conversationId:guid}/transcription", async (Guid conversationId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
        {
            var found = await service.FindAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new TranscriptionAvailabilityResponse(found.Reason is null, found.Reason, ToReceiver(found.Provider)));
        }).RequireAuthorization().WithTags("Attachments").WithSummary("Whether the caller can have voice notes of the conversation turned into text, and who would receive them.");
        var transcript = v1.MapGroup("/attachments/{attachmentId:guid}/transcript").RequireAuthorization().WithTags("Attachments");
        transcript.MapGet("", async (Guid attachmentId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Ok(ToTranscript(await service.GetAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("The text of a voice note, or how far it is. Messages contain the text as well.");
        transcript.MapPost("", async (Guid attachmentId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToTranscript(await service.StartAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Has audio of up to five minutes turned into text in the background, once for everybody who can read the message. Also tries again after a failure.");
        transcript.MapPost("/cancel", async (Guid attachmentId, HttpContext http, VoiceNoteService service, CancellationToken ct) =>
            TypedResults.Ok(ToTranscript(await service.CancelAsync(http.User.RequireUserId(), attachmentId, ct))))
            .WithSummary("Stops it, for whoever asked.");

        // Phase 89: members of an organization need no permission; the service decides.
        var conversations = v1.MapGroup("/conversations/{conversationId:guid}").RequireAuthorization().WithTags("Messages");
        conversations.MapGet("/translation", async (Guid conversationId, HttpContext http, IAuthorizationService authorization, MessageTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(ToAvailability(await service.FindAsync(http.User.RequireUserId(), conversationId, await HasPermissionAsync(http, authorization), ct))))
            .WithSummary("Whether messages of the conversation can be translated, who would receive their text, and whether the caller has it translated automatically.");
        conversations.MapPut("/translation", async (
            Guid conversationId, SetAutomaticTranslationRequest request, HttpContext http, IAuthorizationService authorization, MessageTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(ToAvailability(await service.SetAutomaticAsync(http.User.RequireUserId(), conversationId, request.Automatic, await HasPermissionAsync(http, authorization), ct))))
            .WithSummary("Automatic translation of the conversation for the caller only. The apps ask for the messages that come into view.");
        conversations.MapPost("/messages/{messageId:guid}/translate", async (
            Guid conversationId, Guid messageId, TranslateMessageRequest request, HttpContext http, IAuthorizationService authorization, MessageTranslationService service, CancellationToken ct) =>
        {
            var result = await service.TranslateAsync(http.User.RequireUserId(), conversationId, messageId, request.TargetLanguage, await HasPermissionAsync(http, authorization), ct);
            return TypedResults.Ok(new TranslateMessageResponse(result.Text, result.Language));
        }).WithSummary("Translates a message the caller can read. The message is not changed; the translation is kept until it is edited or deleted.");

        // Phase 90: support cases, for the team only.
        conversations.MapPost("/customer-language/recognize", async (Guid conversationId, HttpContext http, SupportTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(new SupportTranslationResponse(await service.RecognizeAsync(http.User.RequireUserId(), conversationId, ct))))
            .WithSummary("Asks the AI provider which language the customer writes in, unless it is known. Null when that is not clear.");
        conversations.MapPut("/customer-language", async (Guid conversationId, SetCustomerLanguageRequest request, HttpContext http, SupportTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(new SupportTranslationResponse(await service.SetCustomerLanguageAsync(http.User.RequireUserId(), conversationId, request.Language, ct))))
            .WithSummary("Corrects the customer's language.");
        conversations.MapPost("/translate-text", async (Guid conversationId, TranslateTextRequest request, HttpContext http, SupportTranslationService service, CancellationToken ct) =>
            TypedResults.Ok(new TranslateMessageResponse(await service.TranslateTextAsync(http.User.RequireUserId(), conversationId, request.Text, request.TargetLanguage, ct),
                MessageTranslationService.RequireLanguage(request.TargetLanguage))))
            .WithSummary("Translates a reply before it is sent, or a translation back to check it. Nothing is sent to the customer or saved.");
        conversations.MapGet("/originals", async (Guid conversationId, HttpContext http, Application.Conversations.ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListOriginalRepliesAsync(http.User.RequireUserId(), conversationId, ct)).Select(o => new OriginalReplyResponse(o.MessageId, o.Text)).ToList()))
            .WithSummary("What agents wrote before their replies were translated and sent (the newest 500).");
        return v1;
    }

    /// <summary>The settings every capability has: who receives something, and how much.</summary>
    private static void MapCapability(RouteGroupBuilder group, AiCapability capability, string name, string test)
    {
        group.MapGet("", async (Guid organizationId, HttpContext http, AiService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetAsync(http.User.RequireUserId(), organizationId, capability, ct))))
            .WithSummary($"The organization's provider for {name}, its limit and usage, without the key (owners and administrators).");
        group.MapPut("", async (Guid organizationId, SetAiCapabilityRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            var limit = capability == AiCapability.Speech ? Math.Clamp(request.MonthlyMinuteLimit ?? 0, 0, AiSetting.MaxMinutes + 1) * 60 : request.MonthlyTokenLimit ?? 0;
            await (request.Source switch
            {
                "own" => service.UseOwnAsync(userId, organizationId, capability, request.Provider, request.Endpoint, request.Model, request.Key, limit, ct),
                "shared" => service.UseSharedAsync(userId, organizationId, capability, limit, ct),
                _ => throw new RequestValidationException("source", "choice_invalid"),
            });
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, capability, ct)));
        }).WithSummary($"Switches {name} on (owners). An own provider is asked for {test} before it is saved.");
        group.MapDelete("", async (Guid organizationId, HttpContext http, AiService service, CancellationToken ct) =>
        {
            await service.SwitchOffAsync(http.User.RequireUserId(), organizationId, capability, ct);
            return TypedResults.NoContent();
        }).WithSummary($"Switches {name} off, removes the key and stops waiting jobs (owners). Usage stays.");
    }

    private static SpeechTrialResponse ToTrial(AiJob? job) => new(job is null ? null : new AiJobResponse(
        job.Id, job.State.ToString().ToLowerInvariant(), job.AudioSeconds, job.Attempts, AiJobService.MaxAttempts, At(job.RequestedTicks),
        job is { State: AiJobState.Waiting, Attempts: > 0 } ? At(job.AvailableTicks) : null, job.FinishedTicks > 0 ? At(job.FinishedTicks) : null, job.ErrorCode, job.Result));

    private static TranscriptResponse ToTranscript(TranscriptView view) => view switch
    {
        { Text: { } text } => new("done", text, null, null, false),
        { Job: { } job } => new(job.State.ToString().ToLowerInvariant(), null, job.ErrorCode, job is { State: AiJobState.Waiting, Attempts: > 0 } ? At(job.AvailableTicks) : null, view.CanCancel),
        _ => new("none", null, null, null, false),
    };

    private static DateTimeOffset At(long ticks) => new(ticks, TimeSpan.Zero);

    private static async Task<bool> HasPermissionAsync(HttpContext http, IAuthorizationService authorization) =>
        (await authorization.AuthorizeAsync(http.User, http, Permissions.MessagesTranslate)).Succeeded;

    private static TranslationAvailabilityResponse ToAvailability(TranslationState state) =>
        new(state.Provider.Reason is null, state.Provider.Reason, ToReceiver(state.Provider.Provider), state.Automatic,
            state.Support ? new SupportTranslationResponse(state.CustomerLanguage) : null);

    private static AiCapabilityResponse ToResponse(AiCapabilityView view)
    {
        var setting = view.Setting;
        var own = setting?.Source == AiSource.Own;
        var receiver = setting switch
        {
            null => null,
            { Source: AiSource.Shared } => ToReceiver(view.Shared),
            _ => ToReceiver(setting.Provider!, new Uri(setting.Endpoint!), shared: false),
        };
        var speech = view.Capability == AiCapability.Speech;
        var usage = view.Usage.Select(u => speech
            ? new AiUsageResponse(Month(u.Month), 0, 0, u.Requests, u.InputTokens)
            : new AiUsageResponse(Month(u.Month), u.InputTokens, u.OutputTokens, u.Requests)).ToList();
        if (view.Usage.All(u => u.Month != view.Month))
        {
            usage.Insert(0, new AiUsageResponse(Month(view.Month), 0, 0, 0));
        }

        return new AiCapabilityResponse(speech ? "speech" : "translation", setting is null ? "off" : own ? "own" : "shared", view.CanChange, setting?.Provider, setting?.Endpoint, setting?.Model,
            setting?.ProtectedKey is not null, speech ? null : setting?.MonthlyTokenLimit, receiver, ToReceiver(view.Shared),
            setting?.Source == AiSource.Shared && view.Shared is null ? "ai_not_offered" : setting?.ErrorCode, usage, setting?.SupportCases == true,
            speech ? setting?.MonthlyTokenLimit / 60 : null, setting?.VoiceNotes == true);
    }

    private static AiReceiverResponse? ToReceiver(AiTextProvider? provider) =>
        provider is null ? null : ToReceiver(provider.Provider, provider.Endpoint, !provider.ChosenByOrganization);

    private static AiReceiverResponse ToReceiver(string provider, Uri endpoint, bool shared)
    {
        var local = AiAddress.IsLocal(endpoint);
        return new AiReceiverResponse(provider, local ? null : endpoint.Host, local, shared);
    }

    private static string Month(int month) => string.Create(CultureInfo.InvariantCulture, $"{month / 100:0000}-{month % 100:00}");
}
