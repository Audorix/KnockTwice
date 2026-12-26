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
        settings.MapGet("", async (Guid organizationId, HttpContext http, AiService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetAsync(http.User.RequireUserId(), organizationId, AiCapability.Translation, ct))))
            .WithSummary("The organization's provider for translation, its limit and usage, without the key (owners and administrators).");
        settings.MapPut("", async (Guid organizationId, SetAiCapabilityRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await (request.Source switch
            {
                "own" => service.UseOwnAsync(userId, organizationId, AiCapability.Translation, request.Provider, request.Endpoint, request.Model, request.Key, request.MonthlyTokenLimit ?? 0, ct),
                "shared" => service.UseSharedAsync(userId, organizationId, AiCapability.Translation, request.MonthlyTokenLimit ?? 0, ct),
                _ => throw new RequestValidationException("source", "choice_invalid"),
            });
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Translation, ct)));
        }).WithSummary("Switches translation on (owners). An own provider is asked for a short translation before it is saved.");
        settings.MapDelete("", async (Guid organizationId, HttpContext http, AiService service, CancellationToken ct) =>
        {
            await service.SwitchOffAsync(http.User.RequireUserId(), organizationId, AiCapability.Translation, ct);
            return TypedResults.NoContent();
        }).WithSummary("Switches translation off and removes the key (owners). Usage stays.");

        settings.MapPut("/support", async (Guid organizationId, SetSupportTranslationRequest request, HttpContext http, AiService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetSupportCasesAsync(userId, organizationId, request.Enabled, ct);
            return TypedResults.Ok(ToResponse(await service.GetAsync(userId, organizationId, AiCapability.Translation, ct)));
        }).WithSummary("Has support cases translated both ways, or not (owners). Off at first, also when translation is on.");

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
        var usage = view.Usage.Select(u => new AiUsageResponse(Month(u.Month), u.InputTokens, u.OutputTokens, u.Requests)).ToList();
        if (view.Usage.All(u => u.Month != view.Month))
        {
            usage.Insert(0, new AiUsageResponse(Month(view.Month), 0, 0, 0));
        }

        return new AiCapabilityResponse("translation", setting is null ? "off" : own ? "own" : "shared", view.CanChange, setting?.Provider, setting?.Endpoint, setting?.Model,
            setting?.ProtectedKey is not null, setting?.MonthlyTokenLimit, receiver, ToReceiver(view.Shared),
            setting?.Source == AiSource.Shared && view.Shared is null ? "ai_not_offered" : setting?.ErrorCode, usage, setting?.SupportCases == true);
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
