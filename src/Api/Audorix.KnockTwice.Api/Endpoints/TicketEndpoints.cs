using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Tickets;
using Audorix.KnockTwice.Contracts.V1.Tickets;
using Audorix.KnockTwice.Domain.Tickets;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>Phase 86: the organization's ticketing system, and the ticket of a support case.</summary>
internal static class TicketEndpoints
{
    private static readonly (string Name, TicketFields Field)[] FieldNames =
        [("priority", TicketFields.Priority), ("tags", TicketFields.Tags), ("customerName", TicketFields.CustomerName), ("customerEmail", TicketFields.CustomerEmail)];

    public static RouteGroupBuilder MapTicketEndpoints(this RouteGroupBuilder v1)
    {
        var system = v1.MapGroup("/organizations/{organizationId:guid}/ticket-system").RequireAuthorization().WithTags("Tickets");
        system.MapGet("", async (Guid organizationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToSystem(await service.GetConnectionAsync(http.User.RequireUserId(), organizationId, ct))))
            .WithSummary("The connection to the ticketing system, without the client secret (owners and administrators).");
        system.MapPut("", async (Guid organizationId, SetTicketSystemRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToSystem(await service.SetConnectionAsync(
                http.User.RequireUserId(), organizationId, request.Account, request.ClientId, request.ClientSecret, ReadFields(request.Fields), ct))))
            .WithSummary("Checks and saves the connection, and what may be sent (owners and administrators).");
        system.MapDelete("", async (Guid organizationId, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            await service.RemoveConnectionAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes the connection. Links to tickets stay, with the status read last.");

        var ticket = v1.MapGroup("/support/conversations/{conversationId:guid}/ticket").RequireAuthorization().WithTags("Tickets");
        ticket.MapGet("", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.GetAsync(http.User.RequireUserId(), conversationId, ct))))
            .WithSummary("The case's ticket, and whether the caller can create or link one.");
        ticket.MapGet("/draft", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            var draft = await service.DraftAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.Ok(new TicketDraftResponse(draft.Subject, draft.Summary, draft.Fields.Select(f => new TicketFieldResponse(f.Key, f.Value)).ToList()));
        }).WithSummary("What a new ticket would contain, to check and edit. Notes and the conversation are never included.");
        ticket.MapPost("", async (Guid conversationId, CreateTicketRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.CreateAsync(http.User.RequireUserId(), conversationId, request.Subject, request.Summary, ct))))
            .WithSummary("Creates the case's ticket. Without an answer from the ticketing system it stays in the state creating and is tried again. 409 ticket_exists when there is one.");
        ticket.MapPut("", async (Guid conversationId, LinkTicketRequest request, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.LinkAsync(http.User.RequireUserId(), conversationId, request.Reference, ct))))
            .WithSummary("Links an existing ticket by its number or address.");
        ticket.MapPost("/retry", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
            TypedResults.Ok(ToCase(await service.RetryAsync(http.User.RequireUserId(), conversationId, ct))))
            .WithSummary("Tries at once to create a ticket whose request got no answer. No second ticket is created.");
        ticket.MapDelete("", async (Guid conversationId, HttpContext http, TicketService service, CancellationToken ct) =>
        {
            await service.UnlinkAsync(http.User.RequireUserId(), conversationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes the link. The ticket itself does not change.");
        return v1;
    }

    private static TicketFields ReadFields(IReadOnlyList<string>? names)
    {
        var fields = TicketFields.None;
        foreach (var name in names ?? [])
        {
            fields |= FieldNames.FirstOrDefault(f => f.Name == name) is { Field: not TicketFields.None } known
                ? known.Field : throw new RequestValidationException("fields", "value_invalid");
        }

        return fields;
    }

    private static TicketSystemResponse ToSystem(TicketConnection? c) => new(c?.Provider ?? TicketConnection.Zendesk, c?.Account, c?.ClientId,
        FieldNames.Where(f => c?.Fields.HasFlag(f.Field) == true).Select(f => f.Name).ToList(), c?.ErrorCode);

    private static CaseTicketResponse ToCase(CaseTicketView view) => new(view.Available, view.CanManage, view.Provider, view.Ticket is not { } t ? null
        : new ExternalTicketResponse(t.State == ExternalTicketState.Linked ? "linked" : "creating", t.TicketId, view.Address?.AbsoluteUri, t.Status, view.Current, Time(t.CheckedAtTicks), t.ErrorCode,
            t.State == ExternalTicketState.Creating && t.NextAttemptTicks < DateTimeOffset.MaxValue.UtcTicks ? Time(t.NextAttemptTicks) : null));

    private static DateTimeOffset? Time(long? ticks) => ticks is { } t ? new DateTimeOffset(t, TimeSpan.Zero) : null;
}
