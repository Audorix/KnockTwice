using System.Globalization;
using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Translation;
using Audorix.KnockTwice.Contracts.V1.Ai;
using Audorix.KnockTwice.Contracts.V1.Conversations;
using Audorix.KnockTwice.Domain.Ai;
using Audorix.KnockTwice.Domain.Authorization;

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

        var conversations = v1.MapGroup("/conversations/{conversationId:guid}").RequireAuthorization(Permissions.MessagesTranslate).WithTags("Messages");
        conversations.MapGet("/translation", async (Guid conversationId, HttpContext http, MessageTranslationService service, CancellationToken ct) =>
        {
            var found = await service.FindProviderAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new TranslationAvailabilityResponse(found.Reason is null, found.Reason, ToReceiver(found.Provider)));
        }).WithSummary("Whether messages of the conversation can be translated, and who would receive their text.");
        conversations.MapPost("/messages/{messageId:guid}/translate", async (
            Guid conversationId, Guid messageId, TranslateMessageRequest request, HttpContext http, MessageTranslationService service, CancellationToken ct) =>
        {
            var result = await service.TranslateAsync(http.User.RequireUserId(), conversationId, messageId, request.TargetLanguage, ct);
            return TypedResults.Ok(new TranslateMessageResponse(result.Text, result.Language));
        }).WithSummary("Translates a message the caller can read. The message is not changed; the translation is kept until it is edited or deleted.");
        return v1;
    }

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
            setting?.Source == AiSource.Shared && view.Shared is null ? "ai_not_offered" : setting?.ErrorCode, usage);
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
