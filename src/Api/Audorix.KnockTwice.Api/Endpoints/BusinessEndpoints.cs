using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Organizations;
using Audorix.KnockTwice.Application.Realtime;
using Audorix.KnockTwice.Application.Widgets;
using Audorix.KnockTwice.Contracts.V1.Business;
using Audorix.KnockTwice.Domain.Conversations;
using Audorix.KnockTwice.Domain.Organizations;
using static Audorix.KnockTwice.Api.Endpoints.OrganizationEndpoints;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>
/// Business communication (Phase 11, ADR-026): channels inside workspaces, teams, guest access and
/// the support inbox. Messages, history, read state and attachments of channels use the regular
/// <c>/api/v1/conversations/{id}</c> routes (a channel is a conversation).
/// </summary>
internal static class BusinessEndpoints
{
    public static RouteGroupBuilder MapBusinessEndpoints(this RouteGroupBuilder v1)
    {
        MapChannels(v1);
        MapTeams(v1);
        MapGuests(v1);
        MapSupport(v1);
        return v1;
    }

    private static void MapChannels(RouteGroupBuilder v1)
    {
        var workspaceChannels = v1.MapGroup("/organizations/{organizationId:guid}/workspaces/{workspaceId:guid}/channels").RequireAuthorization().WithTags("Channels");
        workspaceChannels.MapGet(string.Empty, async (Guid organizationId, Guid workspaceId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListChannelsAsync(http.User.RequireUserId(), organizationId, workspaceId, ct)).Select(ToResponse).ToList()))
            .WithSummary("Public channels of the workspace, the caller's private ones, and every channel for administrators.");
        workspaceChannels.MapPost(string.Empty, async (
            Guid organizationId, Guid workspaceId, CreateChannelRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var created = await service.CreateChannelAsync(http.User.RequireUserId(), organizationId, workspaceId, request.Name, request.Description,
                ParseVisibility(request.Visibility) ?? ChannelVisibility.Public, request.UserIds, request.TeamIds, ct, request.PartnerRoom);
            var response = ToResponse(created);
            return TypedResults.Created($"/api/v1/channels/{response.Channel.Id}", response);
        }).WithSummary("Creates a channel; the creator becomes its manager. Optional people and teams (linked: later team members join too).");

        var channels = v1.MapGroup("/channels/{channelId:guid}").RequireAuthorization().WithTags("Channels");
        channels.MapGet(string.Empty, async (Guid channelId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetChannelAsync(http.User.RequireUserId(), channelId, ct))));
        channels.MapPut(string.Empty, async (Guid channelId, UpdateChannelRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.UpdateChannelAsync(http.User.RequireUserId(), channelId, request.Name, request.Description,
                ParseVisibility(request.Visibility), ct))))
            .WithSummary("Renames, describes or changes the visibility of a channel (managers).");
        channels.MapPut("/archived", async (Guid channelId, SetChannelArchivedRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.SetChannelArchivedAsync(http.User.RequireUserId(), channelId, request.Archived, ct))))
            .WithSummary("Archives a channel (read-only: history stays, nobody can post, react, join or be added) or restores it (managers).");
        channels.MapPost("/join", async (Guid channelId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.JoinChannelAsync(http.User.RequireUserId(), channelId, ct))))
            .WithSummary("Joins a public channel (workspace members). History starts now.");
        channels.MapPost("/leave", async (Guid channelId, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.LeaveChannelAsync(http.User.RequireUserId(), channelId, ct);
            return TypedResults.NoContent();
        });
        channels.MapPost("/members", async (Guid channelId, AddChannelMembersRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.AddChannelMembersAsync(http.User.RequireUserId(), channelId, request.UserIds, request.TeamIds, ct))))
            .WithSummary("Adds workspace members and teams (managers). People already in the channel are skipped.");
        channels.MapDelete("/members/{userId:guid}", async (Guid channelId, Guid userId, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.RemoveChannelMemberAsync(http.User.RequireUserId(), channelId, userId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes someone (managers), or leaves.");
        channels.MapPut("/members/{userId:guid}", async (
            Guid channelId, Guid userId, SetChannelManagerRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.SetChannelManagerAsync(http.User.RequireUserId(), channelId, userId, request.Manager, ct))))
            .WithSummary("Makes someone a channel manager or a plain member (managers). Guests cannot manage.");
        channels.MapDelete("/teams/{teamId:guid}", async (Guid channelId, Guid teamId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.UnlinkTeamAsync(http.User.RequireUserId(), channelId, teamId, ct))))
            .WithSummary("Unlinks a team; people it added stay in the channel.");

        // Partner rooms (Phase 76): the room's managers let guests in and out of their own room.
        channels.MapPut("/host", async (Guid channelId, SetPartnerRoomHostRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.SetPartnerRoomHostAsync(http.User.RequireUserId(), channelId, request.UserId, ct))))
            .WithSummary("Makes a member of a partner room its host (managers). The host becomes a manager; guests cannot be hosts.");
        channels.MapPut("/guests/{userId:guid}", async (
            Guid channelId, Guid userId, SetGuestAccessRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.SetGuestAccessAsync(http.User.RequireUserId(), channelId, userId, request.AccessDays, ct))))
            .WithSummary("Gives a guest a new access period in this partner room, counted from now (managers).");
        channels.MapGet("/guests/invitations", async (Guid channelId, HttpContext http, GuestService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListRoomInvitationsAsync(http.User.RequireUserId(), channelId, ct)).Select(ToResponse).ToList()))
            .WithSummary("Open guest invitations to this partner room (managers).");
    }

    private static void MapTeams(RouteGroupBuilder v1)
    {
        var teams = v1.MapGroup("/organizations/{organizationId:guid}/workspaces/{workspaceId:guid}/teams").RequireAuthorization().WithTags("Teams");
        teams.MapGet(string.Empty, async (Guid organizationId, Guid workspaceId, HttpContext http, TeamService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(http.User.RequireUserId(), organizationId, workspaceId, ct)).Select(ToResponse).ToList()));
        teams.MapPost(string.Empty, async (Guid organizationId, Guid workspaceId, CreateTeamRequest request, HttpContext http, TeamService service, CancellationToken ct) =>
        {
            var created = ToResponse(await service.CreateAsync(http.User.RequireUserId(), organizationId, workspaceId, request.Name, request.Description, ct));
            return TypedResults.Created($"/api/v1/organizations/{organizationId}/workspaces/{workspaceId}/teams/{created.Id}", created);
        }).WithSummary("Creates a team (workspace or organization administrators).");
        teams.MapPut("/{teamId:guid}", async (
            Guid organizationId, Guid workspaceId, Guid teamId, UpdateTeamRequest request, HttpContext http, TeamService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.UpdateAsync(http.User.RequireUserId(), organizationId, workspaceId, teamId, request.Name, request.Description, ct))));
        teams.MapDelete("/{teamId:guid}", async (Guid organizationId, Guid workspaceId, Guid teamId, HttpContext http, TeamService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), organizationId, workspaceId, teamId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Deletes a team (administrators). Channel members it added stay.");
        teams.MapGet("/{teamId:guid}/members", async (Guid organizationId, Guid workspaceId, Guid teamId, HttpContext http, TeamService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListMembersAsync(http.User.RequireUserId(), organizationId, workspaceId, teamId, ct)).Select(ToResponse).ToList()));
        teams.MapPost("/{teamId:guid}/members", async (
            Guid organizationId, Guid workspaceId, Guid teamId, AddTeamMemberRequest request, HttpContext http, TeamService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.AddMemberAsync(http.User.RequireUserId(), organizationId, workspaceId, teamId, request.UserId,
                ParseTeamRole(request.Role) ?? TeamRole.Member, ct))))
            .WithSummary("Adds a workspace member (team managers and administrators); they join the team's linked channels.");
        teams.MapPut("/{teamId:guid}/members/{userId:guid}", async (
            Guid organizationId, Guid workspaceId, Guid teamId, Guid userId, ChangeTeamRoleRequest request, HttpContext http, TeamService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.ChangeRoleAsync(http.User.RequireUserId(), organizationId, workspaceId, teamId, userId,
                ParseTeamRole(request.Role) ?? throw new RequestValidationException("role", "role_invalid"), ct))));
        teams.MapDelete("/{teamId:guid}/members/{userId:guid}", async (
            Guid organizationId, Guid workspaceId, Guid teamId, Guid userId, HttpContext http, TeamService service, CancellationToken ct) =>
        {
            await service.RemoveMemberAsync(http.User.RequireUserId(), organizationId, workspaceId, teamId, userId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes someone from the team (managers), or leaves. Their channels stay.");
    }

    private static void MapGuests(RouteGroupBuilder v1)
    {
        var guests = v1.MapGroup("/organizations/{organizationId:guid}/guests").RequireAuthorization().WithTags("Guests");
        guests.MapGet(string.Empty, async (Guid organizationId, HttpContext http, GuestService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListGuestsAsync(http.User.RequireUserId(), organizationId, ct)).Select(g => new GuestResponse(
                ToUser(g.User), g.Guest.JoinedAtUtc, g.Guest.AccessExpiresAtUtc,
                g.Rooms.Select(r => new GuestChannelResponse(r.Room.Id, r.Room.Title ?? string.Empty, r.AccessExpiresAtUtc)).ToList())).ToList()))
            .WithSummary("Active guests, their partner rooms and when access to each ends (people who manage the organization's members).");
        guests.MapDelete("/{userId:guid}", async (Guid organizationId, Guid userId, HttpContext http, GuestService service, CancellationToken ct) =>
        {
            await service.RemoveGuestAsync(http.User.RequireUserId(), organizationId, userId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Ends a guest's access and removes them from all channels of the organization.");
        guests.MapGet("/invitations", async (Guid organizationId, HttpContext http, GuestService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListInvitationsAsync(http.User.RequireUserId(), organizationId, ct)).Select(ToResponse).ToList()));
        guests.MapPost("/invitations", async (Guid organizationId, CreateGuestInvitationRequest request, HttpContext http, GuestService service, CancellationToken ct) =>
        {
            var invitation = await service.InviteAsync(http.User.RequireUserId(), organizationId, request.ChannelId, request.Email,
                request.AccessDays ?? OrganizationGuest.DefaultAccessDays, ct);
            return TypedResults.Created($"/api/v1/organizations/{organizationId}/guests/invitations/{invitation.Id}",
                new GuestInvitationResponse(invitation.Id, invitation.Email, invitation.ConversationId, string.Empty, null, invitation.CreatedAtUtc, invitation.ExpiresAtUtc,
                    invitation.AccessDays));
        }).WithSummary("Invites an email address into one partner room as a guest, for a chosen time (the room's managers, and people who manage the organization's members). Does not reveal whether the address has an account.");
        guests.MapDelete("/invitations/{invitationId:guid}", async (Guid organizationId, Guid invitationId, HttpContext http, GuestService service, CancellationToken ct) =>
        {
            await service.RevokeInvitationAsync(http.User.RequireUserId(), organizationId, invitationId, ct);
            return TypedResults.NoContent();
        });

        var mine = v1.MapGroup("/guest-invitations").RequireAuthorization().WithTags("Guests");
        mine.MapGet(string.Empty, async (HttpContext http, GuestService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListMineAsync(http.User.RequireUserId(), ct)).Select(i => new MyGuestInvitationResponse(
                i.Invitation.Id, i.Invitation.OrganizationId, i.OrganizationName, i.Invitation.ConversationId, i.ChannelName,
                i.InvitedBy is null ? null : ToUser(i.InvitedBy), i.Invitation.ExpiresAtUtc, i.Invitation.AccessDays)).ToList()))
            .WithSummary("Open guest invitations addressed to the caller's confirmed email address.");
        mine.MapPost("/{invitationId:guid}/accept", async (Guid invitationId, HttpContext http, GuestService service, CancellationToken ct) =>
            TypedResults.Ok(new AcceptGuestInvitationResponse(await service.AcceptAsync(http.User.RequireUserId(), invitationId, ct))));
        mine.MapPost("/{invitationId:guid}/decline", async (Guid invitationId, HttpContext http, GuestService service, CancellationToken ct) =>
        {
            await service.DeclineAsync(http.User.RequireUserId(), invitationId, ct);
            return TypedResults.NoContent();
        });
    }

    private static SupportAgentResponse ToResponse(SupportAgentView agent, IReadOnlySet<Guid> online) =>
        new(ToUser(agent.User), agent.Availability.ToString().ToLowerInvariant(), online.Contains(agent.User.Id), agent.Capacity, agent.Load.Open, agent.Load.Pending);

    private static SupportAvailability ParseAvailability(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "available" => SupportAvailability.Available,
        "away" => SupportAvailability.Away,
        "offline" => SupportAvailability.Offline,
        _ => throw new RequestValidationException("availability", "support_availability_invalid"),
    };

    private static void MapSupport(RouteGroupBuilder v1)
    {
        var support = v1.MapGroup("/organizations/{organizationId:guid}/support").RequireAuthorization().WithTags("Support");
        support.MapGet(string.Empty, async (
            Guid organizationId, string? status, bool? mine, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
        {
            var items = await service.ListInboxAsync(http.User.RequireUserId(), organizationId, ParseStatus(status), mine == true, ct);
            var names = (await widgets.ListForOrganizationAsync(organizationId, ct)).ToDictionary(w => w.Id, w => w.Name);
            return TypedResults.Ok(items.Select(i => ToResponse(i, names)).ToList());
        }).WithSummary("Website conversations: all of them for support agents and administrators, the caller's own for responders. Filter by status (open/pending/closed) and mine=true.");

        support.MapGet("/agents", async (Guid organizationId, HttpContext http, ConversationService service, PresenceDirectory presence, CancellationToken ct) =>
        {
            var view = await service.ListSupportAgentsAsync(http.User.RequireUserId(), organizationId, ct);
            var online = await presence.OnlineAmongAsync(view.Agents.Select(a => a.User.Id).ToList(), ct);
            return TypedResults.Ok(new SupportAgentsResponse(view.Agents.Select(a => ToResponse(a, online)).ToList(), view.CanManage));
        }).WithSummary("Support agents with availability (available/away/offline), whether they are connected, capacity and load (open and pending conversations assigned to them). Support staff only.");
        support.MapPut("/me/availability", async (
            Guid organizationId, SetSupportAvailabilityRequest request, HttpContext http, ConversationService service, PresenceDirectory presence, CancellationToken ct) =>
        {
            var agent = await service.SetSupportAvailabilityAsync(http.User.RequireUserId(), organizationId, ParseAvailability(request.Availability), ct);
            return TypedResults.Ok(ToResponse(agent, await presence.OnlineAmongAsync([agent.User.Id], ct)));
        }).WithSummary("Sets whether you take new support conversations in this organization: available, away or offline.");
        support.MapPut("/agents/{agentUserId:guid}", async (
            Guid organizationId, Guid agentUserId, SetSupportCapacityRequest request, HttpContext http, ConversationService service, PresenceDirectory presence, CancellationToken ct) =>
        {
            var agent = await service.SetSupportCapacityAsync(http.User.RequireUserId(), organizationId, agentUserId,
                request.Capacity ?? throw new RequestValidationException("capacity", "support_capacity_invalid"), ct);
            return TypedResults.Ok(ToResponse(agent, await presence.OnlineAmongAsync([agent.User.Id], ct)));
        }).WithSummary("Sets an agent's capacity: the most open conversations they handle at once (1-50). People who manage support only.");

        support.MapGet("/inbox", async (
            Guid organizationId, string? status, bool? mine, string? assignment, string? q, string? sort, int? skip, int? take, string? priority, string? tag,
            HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
        {
            var normalizedSort = sort?.Trim().ToLowerInvariant();
            var oldest = normalizedSort switch
            {
                null or "" or "oldest" or "priority" => true,
                "newest" => false,
                _ => throw new RequestValidationException("sort", "sort_invalid"),
            };
            bool? assigned = assignment?.Trim().ToLowerInvariant() switch
            {
                null or "" or "anyone" => null,
                "assigned" => true,
                "unassigned" => false,
                _ => throw new RequestValidationException("assignment", "value_invalid"),
            };
            var page = await service.ListInboxPageAsync(http.User.RequireUserId(), organizationId,
                new SupportInboxQuery(ParseStatus(status), mine == true, q, oldest, skip ?? 0, take ?? 25, assigned,
                    ParsePriority(priority), tag, PriorityFirst: normalizedSort == "priority"), ct);
            var names = (await widgets.ListForOrganizationAsync(organizationId, ct)).ToDictionary(w => w.Id, w => w.Name);
            return TypedResults.Ok(new SupportInboxPageResponse(
                page.Items.Select(i => ToResponse(i, names)).ToList(),
                page.Total,
                new SupportInboxCountsResponse(page.Counts.Open, page.Counts.Pending, page.Counts.Closed, page.Counts.All, page.Counts.UnassignedOpen)));
        }).WithSummary("One page of the support inbox: status (open/pending/closed/all), mine=true, assignment (anyone/assigned/unassigned), q (customer name, subject, tag or #case), priority (low/normal/high/urgent), tag, sort (oldest: longest waiting first, newest, or priority: most urgent first, then longest waiting), skip and take (1-100). Includes totals per status and each conversation's newest message.");

        support.MapGet("/metrics", async (Guid organizationId, int? days, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var m = await service.GetSupportMetricsAsync(http.User.RequireUserId(), organizationId, days ?? 7, ct);
            return TypedResults.Ok(new SupportMetricsResponse(m.FromUtc, m.ToUtc, m.Cases, m.Responded, m.MedianFirstResponse?.TotalSeconds, m.WithinTarget,
                m.Abandoned, m.Handoffs,
                new SupportQueueResponse(m.Waiting, m.OldestWaitingSinceUtc, m.Overdue, m.WaitingByPriority.ToDictionary(p => PriorityName(p.Key), p => p.Value)),
                ToResponse(m.Targets)));
        }).WithSummary("Supervisor view (Phase 59): first response, abandonment and handoffs for cases created in the last days (1-90, default 7), and the queue now. People who see the whole inbox.");
        support.MapGet("/targets", async (Guid organizationId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetSupportTargetsAsync(http.User.RequireUserId(), organizationId, ct))))
            .WithSummary("First-response targets per priority, in minutes (Phase 59).");
        support.MapPut("/targets", async (Guid organizationId, SetSupportTargetsRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var current = await service.GetSupportTargetsAsync(http.User.RequireUserId(), organizationId, ct);
            var next = new SupportTargetsView(request.Low ?? current.LowMinutes, request.Normal ?? current.NormalMinutes,
                request.High ?? current.HighMinutes, request.Urgent ?? current.UrgentMinutes);
            return TypedResults.Ok(ToResponse(await service.SetSupportTargetsAsync(http.User.RequireUserId(), organizationId, next, ct)));
        }).WithSummary("Changes first-response targets (owners and administrators; 1 minute to 7 days; omitted priorities stay).");

        support.MapGet("/tags", async (Guid organizationId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListSupportTagsAsync(http.User.RequireUserId(), organizationId, ct)).Select(t => new SupportTagResponse(t.Tag, t.Cases)).ToList()))
            .WithSummary("Tags in use on the support cases you can see, most used first (Phase 58).");

        support.MapGet("/saved-replies", async (Guid organizationId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListSavedRepliesAsync(http.User.RequireUserId(), organizationId, ct)).Select(ToResponse).ToList()))
            .WithSummary("The organization's saved replies by title (everyone in the support area; Phase 58).");
        support.MapPost("/saved-replies", async (Guid organizationId, SaveSavedReplyRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var reply = await service.CreateSavedReplyAsync(http.User.RequireUserId(), organizationId, request.Title, request.Body, ct);
            return TypedResults.Created($"/api/v1/organizations/{organizationId}/support/saved-replies/{reply.Id}", ToResponse(reply));
        }).WithSummary("Adds a saved reply (people who manage support cases). Placeholders {{customer}}, {{agent}} and {{case}} are filled in when inserted.");
        support.MapPut("/saved-replies/{replyId:guid}", async (
            Guid organizationId, Guid replyId, SaveSavedReplyRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.UpdateSavedReplyAsync(http.User.RequireUserId(), organizationId, replyId, request.Title, request.Body, ct))))
            .WithSummary("Changes a saved reply (people who manage support cases).");
        support.MapDelete("/saved-replies/{replyId:guid}", async (Guid organizationId, Guid replyId, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            await service.DeleteSavedReplyAsync(http.User.RequireUserId(), organizationId, replyId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes a saved reply (people who manage support cases).");

        var conversation = v1.MapGroup("/support/conversations/{conversationId:guid}").RequireAuthorization().WithTags("Support");
        conversation.MapPost("/claim", async (Guid conversationId, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
            TypedResults.Ok(await RespondAsync(await service.ClaimAsync(http.User.RequireUserId(), conversationId, ct), widgets, ct)))
            .WithSummary("Takes an unassigned conversation: assigns it to the caller, who joins it with the whole history. 409 support_case_already_claimed when someone else has it.");
        conversation.MapPut("/assignee", async (
            Guid conversationId, AssignSupportConversationRequest request, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
            TypedResults.Ok(await RespondAsync(await service.AssignAsync(http.User.RequireUserId(), conversationId,
                new SupportAssignment(request.AssigneeId, CheckExpected: request.ExpectUnassigned || request.ExpectedAssigneeId is not null,
                    ExpectedAssigneeId: request.ExpectUnassigned ? null : request.ExpectedAssigneeId, HandoffNote: request.Note), ct), widgets, ct)))
            .WithSummary("Assigns to a support agent, administrator or taking-part responder, or unassigns with null (support agents and administrators); the current assignee may also hand it over (transfer). Optional: expectedAssigneeId or expectUnassigned (409 support_case_assignment_changed when someone else changed it meanwhile) and a handoff note saved as an internal note.");
        conversation.MapPut("/status", async (
            Guid conversationId, SetSupportStatusRequest request, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
            TypedResults.Ok(await RespondAsync(await service.SetSupportStatusAsync(http.User.RequireUserId(), conversationId,
                ParseStatus(request.Status) ?? throw new RequestValidationException("status", "value_invalid"), ct), widgets, ct)))
            .WithSummary("Sets the status: open, pending (waiting for the customer) or closed (resolved). A visitor's new message opens it again.");
        conversation.MapPut("/subject", async (
            Guid conversationId, SetSupportSubjectRequest request, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
            TypedResults.Ok(await RespondAsync(await service.SetSupportSubjectAsync(http.User.RequireUserId(), conversationId, request.Subject, ct), widgets, ct)))
            .WithSummary("Sets or clears what the conversation is about (internal; the customer does not see it).");
        conversation.MapPut("/priority", async (
            Guid conversationId, SetSupportPriorityRequest request, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
            TypedResults.Ok(await RespondAsync(await service.SetSupportPriorityAsync(http.User.RequireUserId(), conversationId,
                ParsePriority(request.Priority) ?? throw new Domain.DomainRuleException("support_priority_invalid", "The priority must be low, normal, high or urgent."), ct), widgets, ct)))
            .WithSummary("Sets how urgent the case is: low, normal, high or urgent (internal; routing takes more urgent cases first).");
        conversation.MapPut("/tags", async (
            Guid conversationId, SetSupportTagsRequest request, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
            TypedResults.Ok(await RespondAsync(await service.SetSupportTagsAsync(http.User.RequireUserId(), conversationId, request.Tags, ct), widgets, ct)))
            .WithSummary("Replaces the case's tags (internal): at most 10, up to 32 characters each, stored in lower case.");
        conversation.MapPost("/join", async (Guid conversationId, HttpContext http, ConversationService service, IWidgetStore widgets, CancellationToken ct) =>
            TypedResults.Ok(await RespondAsync(await service.JoinSupportAsync(http.User.RequireUserId(), conversationId, ct), widgets, ct)))
            .WithSummary("Joins the conversation (whole history) to reply, without changing who it is assigned to.");
        conversation.MapGet("/history", async (
            Guid conversationId, string? before, int? limit, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var page = await service.GetSupportHistoryAsync(http.User.RequireUserId(), conversationId, ConversationEndpoints.DecodeCursor(before), limit, ct);
            return TypedResults.Ok(new Contracts.V1.Conversations.ConversationHistoryResponse(
                page.Items.Select(ConversationEndpoints.ToEntry).ToList(),
                page.NextBeforeSequence is { } next ? ConversationEndpoints.EncodeCursor(next) : null,
                page.HasMore));
        }).WithSummary("The whole history for support staff, whether or not they take part; same shape as the conversation history.");
        conversation.MapGet("/notes", async (Guid conversationId, HttpContext http, ConversationService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListSupportNotesAsync(http.User.RequireUserId(), conversationId, ct)).Select(ToResponse).ToList()))
            .WithSummary("Internal notes, oldest first. Never shown to the customer.");
        conversation.MapPost("/notes", async (
            Guid conversationId, CreateSupportNoteRequest request, HttpContext http, ConversationService service, CancellationToken ct) =>
        {
            var note = ToResponse(await service.AddSupportNoteAsync(http.User.RequireUserId(), conversationId, request.Body, ct));
            return TypedResults.Created($"/api/v1/support/conversations/{conversationId}/notes/{note.Id}", note);
        }).WithSummary("Adds an internal note for the support team.");
    }

    // ---- Mapping ---------------------------------------------------------------------------------

    private static ChannelResponse ToResponse(ChannelView view)
    {
        var c = view.Channel;
        return new ChannelResponse(c.Id, c.OrganizationId!.Value, c.WorkspaceId!.Value, view.WorkspaceName, c.Title ?? string.Empty, c.Description,
            c.Visibility == ChannelVisibility.Private ? "private" : "public", view.MemberCount, view.Me is not null, ChannelRole(view.Me), view.CanManage,
            view.Teams.Select(t => new TeamSummaryResponse(t.Id, t.Name)).ToList(), c.CreatedAtUtc, c.LastActivityAtUtc, c.ArchivedAtUtc,
            c.IsPartnerRoom, c.HostUserId);
    }

    private static GuestInvitationResponse ToResponse(GuestInvitationView view) => new(
        view.Invitation.Id, view.Invitation.Email, view.Invitation.ConversationId, view.ChannelName, view.InvitedBy is null ? null : ToUser(view.InvitedBy),
        view.Invitation.CreatedAtUtc, view.Invitation.ExpiresAtUtc, view.Invitation.AccessDays);

    private static ChannelDetailResponse ToResponse(ChannelDetailView view) => new(
        ToResponse(view.Channel),
        view.Participants.Select(p => new ChannelMemberResponse(ToUser(p.User), ChannelRole(p.Participant)!, p.Participant.JoinedAtUtc,
            view.Channel.CanManage || p.Participant.UserId == view.Channel.Me?.UserId ? p.Participant.AccessExpiresAtUtc : null)).ToList());

    private static string? ChannelRole(ConversationParticipant? participant) => participant switch
    {
        null => null,
        { IsGuest: true } => "guest",
        { Role: >= ParticipantRole.Administrator } => "manager",
        _ => "member",
    };

    private static TeamResponse ToResponse(TeamView view) => new(
        view.Team.Id, view.Team.WorkspaceId, view.Team.Name, view.Team.Description, view.MemberCount, TeamRoleName(view.MyRole), view.CanManage, view.Team.CreatedAtUtc);

    private static TeamMemberResponse ToResponse(TeamMemberView view) => new(ToUser(view.User), TeamRoleName(view.Member.Role)!, view.Member.JoinedAtUtc);

    private static string? TeamRoleName(TeamRole? role) => role switch
    {
        TeamRole.Manager => "manager",
        TeamRole.Member => "member",
        _ => null,
    };

    private static SupportConversationResponse ToResponse(SupportItemView item, IReadOnlyDictionary<Guid, string> widgetNames)
    {
        var c = item.Conversation;
        return new SupportConversationResponse(c.Id, c.Title ?? string.Empty, c.WidgetId,
            c.WidgetId is { } w ? widgetNames.GetValueOrDefault(w) : null,
            StatusName(c.SupportStatus),
            item.Assignee is null ? null : ToUser(item.Assignee), item.Participating, item.UnreadCount, c.CreatedAtUtc, c.LastActivityAtUtc, c.Subject,
            c.CaseNumber, c.ReplyEmail, c.IsTest, PriorityName(c.SupportPriority), c.Tags, c.FirstResponseAtUtc, item.FirstResponseDueAtUtc, c.StartedByEmail);
    }

    internal static string PriorityName(SupportPriority priority) => priority switch
    {
        SupportPriority.Low => "low",
        SupportPriority.High => "high",
        SupportPriority.Urgent => "urgent",
        _ => "normal",
    };

    private static SupportPriority? ParsePriority(string? priority) => priority?.Trim().ToLowerInvariant() switch
    {
        null or "" or "any" => null,
        "low" => SupportPriority.Low,
        "normal" => SupportPriority.Normal,
        "high" => SupportPriority.High,
        "urgent" => SupportPriority.Urgent,
        _ => throw new Domain.DomainRuleException("support_priority_invalid", "The priority must be low, normal, high or urgent."),
    };

    private static SupportTargetsResponse ToResponse(SupportTargetsView targets) =>
        new(targets.LowMinutes, targets.NormalMinutes, targets.HighMinutes, targets.UrgentMinutes);

    private static SavedReplyResponse ToResponse(SavedReply reply) => new(reply.Id, reply.Title, reply.Body, reply.CreatedAtUtc, reply.UpdatedAtUtc);

    internal static string StatusName(SupportStatus? status) => status switch
    {
        SupportStatus.Closed => "closed",
        SupportStatus.Pending => "pending",
        _ => "open",
    };

    private const int TitleLength = 120;

    private static SupportInboxItemResponse ToResponse(SupportInboxItem item, IReadOnlyDictionary<Guid, string> widgetNames)
    {
        var conversation = item.Item.Conversation;
        var title = conversation.Subject ?? FirstLine(item.FirstMessage?.Body);
        return new SupportInboxItemResponse(ToResponse(item.Item, widgetNames), title,
            item.LastMessage is { } last
                ? new SupportPreviewResponse(last.Body ?? string.Empty, last.ActorUserId == conversation.CreatedByUserId, last.CreatedAtUtc)
                : null);
    }

    private static string? FirstLine(string? text)
    {
        var line = text?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrEmpty(line) ? null : line.Length <= TitleLength ? line : line[..(TitleLength - 1)] + "…";
    }

    private static SupportNoteResponse ToResponse(SupportNoteView view) =>
        new(view.Note.Id, view.Note.ConversationId, view.Author is null ? null : ToUser(view.Author), view.Note.Body, view.Note.CreatedAtUtc);

    private static async Task<SupportConversationResponse> RespondAsync(SupportItemView item, IWidgetStore widgets, CancellationToken ct)
    {
        var names = item.Conversation.OrganizationId is { } org
            ? (await widgets.ListForOrganizationAsync(org, ct)).ToDictionary(w => w.Id, w => w.Name)
            : new Dictionary<Guid, string>();
        return ToResponse(item, names);
    }

    private static ChannelVisibility? ParseVisibility(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null => null,
        "public" => ChannelVisibility.Public,
        "private" => ChannelVisibility.Private,
        _ => throw new RequestValidationException("visibility", "value_invalid"),
    };

    private static TeamRole? ParseTeamRole(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null => null,
        "manager" => TeamRole.Manager,
        "member" => TeamRole.Member,
        _ => throw new RequestValidationException("role", "role_invalid"),
    };

    private static SupportStatus? ParseStatus(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "all" => null,
        "open" => SupportStatus.Open,
        "pending" => SupportStatus.Pending,
        "closed" or "resolved" => SupportStatus.Closed,
        _ => throw new RequestValidationException("status", "value_invalid"),
    };
}
