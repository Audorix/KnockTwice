using Audorix.KnockTwice.Contracts.V1.Users;

namespace Audorix.KnockTwice.Contracts.V1.Business;

// Phase 11 business communication: channels, teams, guests and the support inbox.

public sealed record TeamSummaryResponse(Guid Id, string Name);

/// <param name="Visibility"><c>public</c> or <c>private</c>.</param>
/// <param name="MyRole"><c>manager</c>, <c>member</c>, <c>guest</c>, or null when the caller does not take part.</param>
/// <param name="CanManage">Channel managers, workspace administrators and organization owners/administrators.</param>
/// <param name="PartnerRoom">Phase 76: a private channel shared with guests from outside the organization.</param>
/// <param name="HostUserId">The member responsible for a partner room.</param>
public sealed record ChannelResponse(
    Guid Id,
    Guid OrganizationId,
    Guid WorkspaceId,
    string WorkspaceName,
    string Name,
    string? Description,
    string Visibility,
    int MemberCount,
    bool Joined,
    string? MyRole,
    bool CanManage,
    IReadOnlyList<TeamSummaryResponse> Teams,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastActivityAtUtc,
    DateTimeOffset? ArchivedAtUtc = null,
    bool PartnerRoom = false,
    Guid? HostUserId = null);

/// <summary>Archives (read-only) or restores a channel (managers; redesign 2026-11).</summary>
public sealed record SetChannelArchivedRequest(bool Archived);

/// <param name="Role"><c>manager</c>, <c>member</c> or <c>guest</c>.</param>
/// <param name="AccessExpiresAtUtc">Phase 76: when a guest's access ends; shown to managers and to the guest.</param>
public sealed record ChannelMemberResponse(UserSummaryResponse User, string Role, DateTimeOffset JoinedAtUtc, DateTimeOffset? AccessExpiresAtUtc = null);

public sealed record ChannelDetailResponse(ChannelResponse Channel, IReadOnlyList<ChannelMemberResponse> Members);

/// <param name="PartnerRoom">Phase 76: creates a partner room, which is always private, with the caller as host.</param>
public sealed record CreateChannelRequest(string? Name, string? Description, string? Visibility, IReadOnlyList<Guid>? UserIds, IReadOnlyList<Guid>? TeamIds,
    bool PartnerRoom = false);

/// <summary>Null fields stay unchanged.</summary>
public sealed record UpdateChannelRequest(string? Name, string? Description, string? Visibility);

public sealed record AddChannelMembersRequest(IReadOnlyList<Guid>? UserIds, IReadOnlyList<Guid>? TeamIds);

public sealed record SetChannelManagerRequest(bool Manager);

/// <param name="MyRole"><c>manager</c>, <c>member</c>, or null.</param>
public sealed record TeamResponse(Guid Id, Guid WorkspaceId, string Name, string? Description, int MemberCount, string? MyRole, bool CanManage, DateTimeOffset CreatedAtUtc);

public sealed record CreateTeamRequest(string? Name, string? Description);

public sealed record UpdateTeamRequest(string? Name, string? Description);

/// <param name="Role"><c>manager</c> or <c>member</c>.</param>
public sealed record TeamMemberResponse(UserSummaryResponse User, string Role, DateTimeOffset JoinedAtUtc);

public sealed record AddTeamMemberRequest(Guid UserId, string? Role);

public sealed record ChangeTeamRoleRequest(string? Role);

/// <param name="ChannelId">A partner room.</param>
/// <param name="AccessDays">Phase 76: how long the guest gets access: 7, 30, 90 (when absent) or 365 days from accepting.</param>
public sealed record CreateGuestInvitationRequest(Guid ChannelId, string? Email, int? AccessDays = null);

/// <summary>Phase 76: a guest's new access period in a partner room, counted from now: 7, 30, 90 or 365 days.</summary>
public sealed record SetGuestAccessRequest(int AccessDays);

/// <summary>Phase 76: the member who becomes the host of a partner room (and a manager of it).</summary>
public sealed record SetPartnerRoomHostRequest(Guid UserId);

public sealed record GuestInvitationResponse(Guid Id, string Email, Guid ChannelId, string ChannelName, UserSummaryResponse? InvitedBy, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc,
    int AccessDays);

/// <summary>A guest invitation addressed to the signed-in user's confirmed email address.</summary>
public sealed record MyGuestInvitationResponse(
    Guid Id, Guid OrganizationId, string OrganizationName, Guid ChannelId, string ChannelName, UserSummaryResponse? InvitedBy, DateTimeOffset ExpiresAtUtc,
    int AccessDays);

/// <param name="AccessExpiresAtUtc">Phase 76: when the guest's access to this room ends.</param>
public sealed record GuestChannelResponse(Guid Id, string Name, DateTimeOffset AccessExpiresAtUtc);

public sealed record GuestResponse(UserSummaryResponse User, DateTimeOffset JoinedAtUtc, DateTimeOffset AccessExpiresAtUtc, IReadOnlyList<GuestChannelResponse> Channels);

public sealed record AcceptGuestInvitationResponse(Guid ConversationId);

/// <param name="Status"><c>open</c>, <c>pending</c> (waiting for the customer) or <c>closed</c> (resolved).</param>
/// <param name="Subject">What the conversation is about, set by support staff (redesign 2026-11).</param>
public sealed record SupportConversationResponse(
    Guid ConversationId,
    string VisitorName,
    Guid? WidgetId,
    string? WidgetName,
    string Status,
    UserSummaryResponse? AssignedTo,
    bool Participating,
    int UnreadCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastActivityAtUtc,
    string? Subject = null,
    long? CaseNumber = null,
    string? ReplyEmail = null,
    bool IsTest = false,
    string Priority = "normal",
    IReadOnlyList<string>? Tags = null,
    DateTimeOffset? FirstResponseAtUtc = null,
    DateTimeOffset? FirstResponseDueAtUtc = null,
    bool ViaEmail = false);

/// <summary>First-response targets per priority in minutes (Phase 59; 1 minute to 7 days, wall-clock time).</summary>
public sealed record SupportTargetsResponse(int Low, int Normal, int High, int Urgent);

public sealed record SetSupportTargetsRequest(int? Low, int? Normal, int? High, int? Urgent);

/// <summary>
/// Phase 59: support numbers for cases created in the period, and the queue now (test conversations left out).
/// <paramref name="MedianFirstResponseSeconds"/> is null while no case was answered.
/// </summary>
public sealed record SupportMetricsResponse(
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    int Cases,
    int Responded,
    double? MedianFirstResponseSeconds,
    int WithinTarget,
    int Abandoned,
    int Handoffs,
    SupportQueueResponse Queue,
    SupportTargetsResponse Targets);

/// <summary>Open, unassigned cases now: how many, since when the oldest waits, how many are past their first-response target, and per priority.</summary>
public sealed record SupportQueueResponse(int Waiting, DateTimeOffset? OldestWaitingSinceUtc, int Overdue, IReadOnlyDictionary<string, int> ByPriority);

/// <param name="Priority"><c>low</c>, <c>normal</c>, <c>high</c> or <c>urgent</c>.</param>
public sealed record SetSupportPriorityRequest(string? Priority);

/// <summary>Replaces the case's tags (Phase 58): at most 10, each up to 32 characters; stored in lower case.</summary>
public sealed record SetSupportTagsRequest(IReadOnlyList<string?>? Tags);

/// <summary>A tag used on the organization's support cases and on how many.</summary>
public sealed record SupportTagResponse(string Tag, int Cases);

/// <summary>
/// A saved reply (Phase 58). <paramref name="Body"/> may contain <c>{{customer}}</c>, <c>{{agent}}</c>
/// and <c>{{case}}</c>, which the desk fills in when the reply is inserted.
/// </summary>
public sealed record SavedReplyResponse(Guid Id, string Title, string Body, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

public sealed record SaveSavedReplyRequest(string? Title, string? Body);

/// <param name="AssigneeId">Null unassigns.</param>
/// <param name="ExpectedAssigneeId">Apply only if this is still the assignee (null with <paramref name="ExpectUnassigned"/> = only if nobody has it).</param>
/// <param name="ExpectUnassigned">Apply only if the conversation is still unassigned.</param>
/// <param name="Note">Optional handoff note, saved as an internal note with the change.</param>
public sealed record AssignSupportConversationRequest(Guid? AssigneeId, Guid? ExpectedAssigneeId = null, bool ExpectUnassigned = false, string? Note = null);

/// <param name="Status"><c>open</c>, <c>pending</c> or <c>closed</c>.</param>
public sealed record SetSupportStatusRequest(string? Status);

/// <param name="Subject">Null or blank clears it.</param>
public sealed record SetSupportSubjectRequest(string? Subject);

/// <param name="Text">Message text (may be empty when the message only carries files).</param>
/// <param name="FromCustomer">Written by the customer rather than the support team.</param>
public sealed record SupportPreviewResponse(string Text, bool FromCustomer, DateTimeOffset SentAtUtc);

/// <param name="Title">The subject, or the first message while there is none; null for a conversation without messages.</param>
public sealed record SupportInboxItemResponse(SupportConversationResponse Conversation, string? Title, SupportPreviewResponse? LastMessage);

/// <summary>Conversations per status under the other filters (assignment, search).</summary>
public sealed record SupportInboxCountsResponse(int Open, int Pending, int Closed, int All, int UnassignedOpen = 0);

public sealed record SupportInboxPageResponse(IReadOnlyList<SupportInboxItemResponse> Items, int Total, SupportInboxCountsResponse Counts);

/// <summary>An internal note: visible to the support team, never to the customer.</summary>
/// <summary>Phase 54. <paramref name="Availability"/>: available, away or offline. <paramref name="Online"/>: connected right now.</summary>
public sealed record SupportAgentResponse(UserSummaryResponse User, string Availability, bool Online, int Capacity, int OpenCases, int PendingCases);

public sealed record SupportAgentsResponse(IReadOnlyList<SupportAgentResponse> Agents, bool CanManage);

public sealed record SetSupportAvailabilityRequest(string? Availability);

public sealed record SetSupportCapacityRequest(int? Capacity);

public sealed record SupportNoteResponse(Guid Id, Guid ConversationId, UserSummaryResponse? Author, string Body, DateTimeOffset CreatedAtUtc);

public sealed record CreateSupportNoteRequest(string? Body);
