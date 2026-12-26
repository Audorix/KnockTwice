using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Api.Integrations;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Integrations;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Contracts.V1.Integrations;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Integrations;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>
/// Phase 85: owners and administrators manage service accounts and webhooks below
/// <c>/organizations/{id}</c>; service accounts read support cases below <c>/integration</c>.
/// </summary>
internal static class IntegrationEndpoints
{
    private const int MaxCases = 100;

    public static RouteGroupBuilder MapIntegrationEndpoints(this RouteGroupBuilder v1)
    {
        MapAccounts(v1.MapGroup("/organizations/{organizationId:guid}/service-accounts").RequireAuthorization().WithTags("Integrations"));
        MapWebhooks(v1.MapGroup("/organizations/{organizationId:guid}/webhooks").RequireAuthorization().WithTags("Integrations"));
        MapCases(v1.MapGroup("/integration").RequireAuthorization(ServiceAccountAuthenticationHandler.CasesPolicy)
            .RequireRateLimiting(IntegrationSetup.RateLimitPolicy).WithTags("Integration API"));
        return v1;
    }

    private static void MapAccounts(RouteGroupBuilder accounts)
    {
        accounts.MapGet("", async (Guid organizationId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAccountsAsync(http.User.RequireUserId(), organizationId, ct)).Select(ToAccount).ToList()))
            .WithSummary("The organization's service accounts, without their keys (owners and administrators).");
        accounts.MapPost("", async (Guid organizationId, CreateServiceAccountRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var (account, key) = await service.CreateAccountAsync(http.User.RequireUserId(), organizationId, request.Name, request.ReadMessages, request.ExpiresInDays, ct);
            return TypedResults.Ok(new ServiceAccountKeyResponse(ToAccount(account), key));
        }).WithSummary("Creates a service account that can read support cases. Its key is in this answer only.");
        accounts.MapPost("/{accountId:guid}/key", async (
            Guid organizationId, Guid accountId, ReplaceServiceAccountKeyRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var (account, key) = await service.ReplaceKeyAsync(http.User.RequireUserId(), organizationId, accountId, request.ExpiresInDays, ct);
            return TypedResults.Ok(new ServiceAccountKeyResponse(ToAccount(account), key));
        }).WithSummary("Makes a new key. The previous one stops working at once.");
        accounts.MapDelete("/{accountId:guid}", async (Guid organizationId, Guid accountId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.RemoveAccountAsync(http.User.RequireUserId(), organizationId, accountId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes a service account. Its key stops working at once.");
    }

    private static void MapWebhooks(RouteGroupBuilder webhooks)
    {
        webhooks.MapGet("", async (Guid organizationId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(await ListAsync(http, service, organizationId, ct)))
            .WithSummary("The organization's webhooks, without their secrets (owners and administrators).");
        webhooks.MapPost("", async (Guid organizationId, SaveWebhookRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            var (webhook, secret) = await service.CreateWebhookAsync(http.User.RequireUserId(), organizationId, request.Name, request.Url, request.Events, ct);
            return TypedResults.Ok(new WebhookSecretResponse(webhook.Id, secret));
        }).WithSummary("Creates a webhook. The secret that signs its deliveries is in this answer only.");
        webhooks.MapPut("/{webhookId:guid}", async (Guid organizationId, Guid webhookId, SaveWebhookRequest request, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.ChangeWebhookAsync(http.User.RequireUserId(), organizationId, webhookId, request.Name, request.Url, request.Events, request.Active ?? true, ct);
            return TypedResults.Ok(await ListAsync(http, service, organizationId, ct));
        }).WithSummary("Changes a webhook, or switches it on or off. Events while it is off are not recorded.");
        webhooks.MapPost("/{webhookId:guid}/secret", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(new WebhookSecretResponse(webhookId, await service.ReplaceSecretAsync(http.User.RequireUserId(), organizationId, webhookId, ct))))
            .WithSummary("Makes a new secret. Deliveries are signed with both for one day.");
        webhooks.MapDelete("/{webhookId:guid}", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.RemoveWebhookAsync(http.User.RequireUserId(), organizationId, webhookId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes a webhook with its delivery history.");
        webhooks.MapPost("/{webhookId:guid}/test", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            await service.TestWebhookAsync(http.User.RequireUserId(), organizationId, webhookId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Sends a webhook.test event. The result is in the delivery history.");
        webhooks.MapGet("/{webhookId:guid}/deliveries", async (
            Guid organizationId, Guid webhookId, string? state, int? skip, int? take, HttpContext http, IntegrationService service, CancellationToken ct) =>
        {
            WebhookDeliveryState? only = state?.Trim().ToLowerInvariant() switch
            {
                null or "" or "all" => null,
                "pending" => WebhookDeliveryState.Pending,
                "delivered" => WebhookDeliveryState.Delivered,
                "failed" => WebhookDeliveryState.Failed,
                _ => throw new RequestValidationException("state", "value_invalid"),
            };
            var page = await service.ListDeliveriesAsync(http.User.RequireUserId(), organizationId, webhookId, only, skip ?? 0, take ?? 20, ct);
            return TypedResults.Ok(new WebhookDeliveriesResponse(page.Items.Select(ToDelivery).ToList(), page.Total));
        }).WithSummary("The delivery history, newest first: state (pending/delivered/failed/all), skip and take (1-50).");
        webhooks.MapPost("/{webhookId:guid}/deliveries/{deliveryId:guid}/replay", async (
            Guid organizationId, Guid webhookId, Guid deliveryId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(new WebhookReplayResponse(await service.ReplayAsync(http.User.RequireUserId(), organizationId, webhookId, deliveryId, ct))))
            .WithSummary("Sends one delivery again, with the same event id and content.");
        webhooks.MapPost("/{webhookId:guid}/replay", async (Guid organizationId, Guid webhookId, HttpContext http, IntegrationService service, CancellationToken ct) =>
            TypedResults.Ok(new WebhookReplayResponse(await service.ReplayAsync(http.User.RequireUserId(), organizationId, webhookId, null, ct))))
            .WithSummary("Sends all failed deliveries again.");
    }

    private static void MapCases(RouteGroupBuilder api)
    {
        api.MapGet("/cases", async (string? status, long? before, int? limit, HttpContext http, IIntegrationStore store, IUserDirectory directory, CancellationToken ct) =>
        {
            SupportStatus? only = status?.Trim().ToLowerInvariant() switch
            {
                null or "" or "all" => null,
                "open" => SupportStatus.Open,
                "pending" => SupportStatus.Pending,
                "closed" => SupportStatus.Closed,
                _ => throw new RequestValidationException("status", "value_invalid"),
            };
            var size = limit ?? 50;
            if (size is < 1 or > MaxCases)
            {
                throw new RequestValidationException("limit", "limit_out_of_range");
            }

            var page = await store.ListCasesAsync(ServiceAccountAuthenticationHandler.Require(http).OrganizationId, only, before ?? long.MaxValue, size + 1, ct);
            var items = page.Take(size).ToList();
            return TypedResults.Ok(new IntegrationCasesResponse(await ToCasesAsync(items, directory, ct), page.Count > size ? items[^1].CaseNumber : null));
        }).WithSummary("Support cases, highest number first: status (open/pending/closed/all), limit (1-100), before (nextBefore of the previous page).");
        api.MapGet("/cases/{caseId:guid}", async (Guid caseId, HttpContext http, IIntegrationStore store, IUserDirectory directory, CancellationToken ct) =>
            TypedResults.Ok((await ToCasesAsync([await RequireCaseAsync(store, http, caseId, ct)], directory, ct))[0]))
            .WithSummary("One support case.");
        api.MapGet("/cases/{caseId:guid}/messages", async (
            Guid caseId, long? before, int? limit, HttpContext http, IIntegrationStore store, ConversationService conversations, CancellationToken ct) =>
        {
            var found = await RequireCaseAsync(store, http, caseId, ct);
            var page = await conversations.ListCaseMessagesAsync(found, before, limit, ct);
            return TypedResults.Ok(new IntegrationMessagesResponse(page.Items.Select(m => new IntegrationMessageResponse(
                m.Entry.Id, m.Entry.Sequence, m.Entry.ActorUserId == found.CreatedByUserId ? "customer" : "team", m.Actor?.DisplayName,
                m.Entry.IsDeleted ? null : m.Entry.Body, m.Entry.IsDeleted, m.Entry.CreatedAtUtc, m.Entry.EditedAtUtc,
                m.Entry.IsDeleted ? [] : (m.Attachments ?? []).Select(a => new IntegrationFileResponse(a.FileName, a.ContentType, a.Size)).ToList())).ToList(), page.NextBeforeSequence));
        }).RequireAuthorization(ServiceAccountAuthenticationHandler.MessagesPolicy)
            .WithSummary("A case's messages, oldest first within the page; start with the newest page and go back with before. Needs the right to read messages. Private notes are never included.");
    }

    private static async Task<Conversation> RequireCaseAsync(IIntegrationStore store, HttpContext http, Guid caseId, CancellationToken ct) =>
        await store.FindCaseAsync(ServiceAccountAuthenticationHandler.Require(http).OrganizationId, caseId, ct) ?? throw new ResourceNotFoundException("conversation_not_found");

    private static async Task<IReadOnlyList<IntegrationCaseResponse>> ToCasesAsync(IReadOnlyList<Conversation> cases, IUserDirectory directory, CancellationToken ct)
    {
        var people = await directory.GetSummariesAsync(cases.Select(c => c.AssignedToUserId).OfType<Guid>().Distinct().ToList(), ct);
        return cases.Select(c => new IntegrationCaseResponse(c.Id, c.CaseNumber!.Value, Name(c.SupportStatus ?? SupportStatus.Open), Name(c.SupportPriority), c.Tags, c.Subject,
            c.Title, c.ReplyEmail, c.AssignedToUserId is { } a && people.GetValueOrDefault(a) is { } person ? new IntegrationPersonResponse(a, person.DisplayName) : null,
            c.WidgetId, c.IsTest, c.CreatedAtUtc, c.LastActivityAtUtc, c.FirstResponseAtUtc)).ToList();
    }

    private static async Task<IReadOnlyList<WebhookResponse>> ListAsync(HttpContext http, IntegrationService service, Guid organizationId, CancellationToken ct) =>
        (await service.ListWebhooksAsync(http.User.RequireUserId(), organizationId, ct)).Select(v => new WebhookResponse(v.Webhook.Id, v.Webhook.Name, v.Webhook.Address,
            v.Webhook.EventList, v.Webhook.IsActive, v.Webhook.Failures, v.Counts.Pending, v.Counts.Failed, Time(v.Counts.LastDeliveredTicks), Time(v.Webhook.CreatedAtTicks)!.Value)).ToList();

    private static ServiceAccountResponse ToAccount(ServiceAccount a) => new(a.Id, a.Name, a.Rights.HasFlag(ServiceAccountRights.ReadMessages), a.KeyEnding,
        Time(a.CreatedAtTicks)!.Value, Time(a.ExpiresAtTicks), Time(a.LastUsedAtTicks));

    private static WebhookDeliveryResponse ToDelivery(WebhookDelivery d) => new(d.Id, d.EventId, d.EventType, Name(d.State), d.Attempts, d.LastStatus, d.LastError, d.Payload,
        Time(d.CreatedAtTicks)!.Value, Time(d.LastAttemptTicks), d.State == WebhookDeliveryState.Pending ? Time(d.NextAttemptTicks) : null);

    private static DateTimeOffset? Time(long? ticks) => ticks is { } t ? new DateTimeOffset(t, TimeSpan.Zero) : null;

    private static string Name<T>(T value)
        where T : struct, Enum => value.ToString().ToLowerInvariant();
}
