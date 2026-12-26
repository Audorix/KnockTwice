using Audorix.KnockTwice.Contracts.V1.Users;

namespace Audorix.KnockTwice.Contracts.V1.Conversations;

/// <param name="Type"><c>direct</c> or <c>group</c>.</param>
/// <param name="Scope"><c>personal</c> or <c>organization</c>.</param>
/// <param name="Title">Group name, or the other person's display name for direct conversations.</param>
/// <param name="Counterpart">The other person of a direct conversation.</param>
/// <param name="MyRole"><c>owner</c>, <c>administrator</c> or <c>member</c> (direct participants are members).</param>
/// <param name="LastSequence">Position of the newest history entry (ADR-022 per-conversation sequence).</param>
/// <param name="LastReadSequence">The caller's read position.</param>
/// <param name="PartnerRoom">Phase 76: a channel shared with guests from outside the organization.</param>
/// <param name="AccessExpiresAtUtc">Phase 76: when the caller's own access as a guest ends; null for members.</param>
/// <param name="PersonallyArchived">Phase 77: in the caller's own archive. <c>ArchivedAtUtc</c> is the archive of a whole channel.</param>
public sealed record ConversationSummaryResponse(
    Guid Id,
    string Type,
    string Scope,
    Guid? OrganizationId,
    string? OrganizationName,
    string Title,
    UserSummaryResponse? Counterpart,
    string MyRole,
    bool Muted,
    long LastSequence,
    long LastReadSequence,
    int UnreadCount,
    DateTimeOffset LastActivityAtUtc,
    Guid? WorkspaceId = null,
    string? Visibility = null,
    string? SupportStatus = null,
    UserSummaryResponse? AssignedTo = null,
    string NotificationLevel = "all",
    bool Pinned = false,
    ConversationLastMessageResponse? LastMessage = null,
    DateTimeOffset? ArchivedAtUtc = null,
    bool PartnerRoom = false,
    DateTimeOffset? AccessExpiresAtUtc = null,
    bool PersonallyArchived = false);

/// <summary>
/// The newest message of the conversation's main timeline the caller may see (list endpoints only;
/// redesign 2026-11). <paramref name="Excerpt"/> is plain text (formatting removed), empty for a
/// message with only files, null when deleted.
/// </summary>
public sealed record ConversationLastMessageResponse(Guid Id, UserSummaryResponse? Author, string? Excerpt, bool Deleted, DateTimeOffset CreatedAtUtc);

public sealed record SetConversationPinnedRequest(bool Pinned);

/// <summary>Phase 77: puts the conversation in the caller's own archive, or takes it out.</summary>
public sealed record SetConversationArchivedRequest(bool Archived);

/// <summary>A file shared in a conversation (redesign 2026-11) and the message it came with.</summary>
/// <param name="ThreadRootId">Phase 68: set when the message is a thread reply that is not shown in the conversation, so "Show in chat" opens the thread.</param>
/// <param name="Pinned">Phase 71: the file is pinned in the conversation.</param>
public sealed record SharedFileResponse(
    Attachments.MessageAttachmentResponse File, Guid MessageId, long Sequence, UserSummaryResponse? Author, DateTimeOffset SharedAtUtc, Guid? ThreadRootId = null,
    bool Pinned = false);

/// <summary>Phase 71: a file pinned in a conversation, with who pinned it and when.</summary>
public sealed record PinnedFileResponse(SharedFileResponse File, UserSummaryResponse? PinnedBy, DateTimeOffset PinnedAtUtc);

/// <summary>Newest first; pass <paramref name="NextCursor"/> as <c>before</c> for older files.</summary>
public sealed record SharedFilesResponse(IReadOnlyList<SharedFileResponse> Items, string? NextCursor, bool HasMore);

/// <param name="LastDeliveredSequence">Delivery watermark (ADR-023): one of the person's devices received everything up to here.</param>
/// <param name="LastReadSequence">Read watermark (ADR-023).</param>
public sealed record ConversationParticipantResponse(
    UserSummaryResponse User, string Role, DateTimeOffset JoinedAtUtc, long LastDeliveredSequence, long LastReadSequence);

public sealed record ConversationDetailResponse(
    ConversationSummaryResponse Conversation,
    string? Description,
    IReadOnlyList<ConversationParticipantResponse> Participants);

/// <param name="Kind"><c>message</c>, <c>created</c>, <c>member_added</c>, <c>member_removed</c>, <c>member_left</c>, <c>renamed</c>, <c>description_changed</c> or <c>role_changed</c>.</param>
/// <param name="Actor">Who did it (the author of a message); null if the account no longer exists.</param>
/// <param name="Subject">Whom it concerns (added, removed or role-changed person).</param>
/// <param name="Text">New title or description, or the new role.</param>
/// <param name="Body">Message text (plain, LF line breaks); null for other kinds and deleted messages.</param>
/// <param name="ReplyTo">The quoted message of a reply.</param>
/// <param name="ClientMessageId">The sender's idempotency key (lets the sender match its pending message).</param>
/// <param name="Version">Increases with every edit or deletion; keep the highest.</param>
/// <param name="ImportedFrom">The product the message was imported from, for example <c>slack</c> (Phase 80); null for messages written here.</param>
/// <param name="TranslatedTo">A support reply that was translated into this language before it was sent (Phase 90). The team reads the original at <c>/conversations/{id}/originals</c>.</param>
public sealed record ConversationEntryResponse(
    Guid Id,
    long Sequence,
    string Kind,
    UserSummaryResponse? Actor,
    UserSummaryResponse? Subject,
    string? Text,
    DateTimeOffset CreatedAtUtc,
    string? Body = null,
    ReplyPreviewResponse? ReplyTo = null,
    string? ClientMessageId = null,
    int Version = 1,
    DateTimeOffset? EditedAtUtc = null,
    DateTimeOffset? DeletedAtUtc = null,
    IReadOnlyList<Attachments.MessageAttachmentResponse>? Attachments = null,
    IReadOnlyList<ReactionResponse>? Reactions = null,
    Guid? ThreadRootId = null,
    bool ShownInConversation = false,
    ThreadSummaryResponse? Thread = null,
    MentionsResponse? Mentions = null,
    bool Pinned = false,
    UserSummaryResponse? ForwardedFrom = null,
    bool? Saved = null,
    string? ImportedFrom = null,
    IReadOnlyList<LinkedDocumentResponse>? Documents = null,
    string? TranslatedTo = null);

/// <summary>A document on a company drive (Phase 81): name and type as they were when it was linked. Opening it needs the reader's own access there.</summary>
/// <param name="Provider"><c>microsoft</c> or <c>google</c>.</param>
/// <param name="Copied">Its author saved a copy as a file of the message (Phase 84).</param>
public sealed record LinkedDocumentResponse(string Provider, string Name, string? ContentType, long? Size, string Url, bool Copied = false);

/// <summary>A pinned message (Phase 18).</summary>
public sealed record PinnedMessageResponse(ConversationEntryResponse Entry, UserSummaryResponse? PinnedBy, DateTimeOffset PinnedAtUtc);

public sealed record SetPinnedRequest(bool Pinned);

public sealed record SetSavedRequest(bool Saved);

/// <summary>Explicitly requests translation of one visible message; its original remains unchanged.</summary>
public sealed record TranslateMessageRequest(string? TargetLanguage);

public sealed record TranslateMessageResponse(string Translation, string TargetLanguage);

/// <param name="ClientMessageId">Idempotency key of the copy in the target conversation (1-62 characters).</param>
/// <param name="Comment">Optional text sent just before the forwarded copy.</param>
public sealed record ForwardMessageRequest(Guid TargetConversationId, string? ClientMessageId, string? Comment);

public sealed record SavedItemResponse(Guid ConversationId, string ConversationType, string? ConversationTitle, ConversationEntryResponse Entry, DateTimeOffset SavedAtUtc);

/// <summary>Saved messages, most recently saved first. Pass <paramref name="NextCursor"/> as <c>before</c> for older ones.</summary>
public sealed record SavedPageResponse(IReadOnlyList<SavedItemResponse> Items, string? NextCursor, bool HasMore);

/// <summary>Who a message mentions (Phase 17): people by name, and whether it used <c>@everyone</c> or <c>@here</c>.</summary>
public sealed record MentionsResponse(IReadOnlyList<Guid> UserIds, bool Everyone, bool Here);

/// <param name="Unread">The mentioning message is still unread (in the conversation, or in its thread).</param>
public sealed record MentionItemResponse(Guid ConversationId, string ConversationType, string? ConversationTitle, ConversationEntryResponse Entry, bool Unread);

/// <summary>Mentions of the caller, newest first. Pass <paramref name="NextCursor"/> as <c>before</c> for older ones.</summary>
public sealed record MentionPageResponse(IReadOnlyList<MentionItemResponse> Items, string? NextCursor, bool HasMore);

public sealed record MentionCountResponse(int Unread);

/// <summary>
/// Activity, "Needs my reply" (Phase 65): a conversation where someone addressed the caller and the
/// caller has not written since.
/// </summary>
/// <param name="Entry">The newest unanswered message.</param>
/// <param name="Reason">"direct", "mention" or "reply" (to one of the caller's messages or threads).</param>
/// <param name="Waiting">How many unanswered messages there are in the conversation.</param>
public sealed record AwaitingReplyItemResponse(
    Guid ConversationId, string ConversationType, string? ConversationTitle, ConversationEntryResponse Entry, string Reason, int Waiting);

/// <summary>Marks what the caller was sent, up to <paramref name="Sequence"/>, as answered without a reply.</summary>
public sealed record MarkReplyDoneRequest(long Sequence);

/// <summary>One emoji on a message (Phase 16); <paramref name="UserIds"/> are who reacted, first first.</summary>
public sealed record ReactionResponse(string Emoji, int Count, IReadOnlyList<Guid> UserIds);

/// <summary>A thread on its first message (Phase 16). <paramref name="Following"/> and <paramref name="Unread"/> are the caller's (absent in realtime events).</summary>
public sealed record ThreadSummaryResponse(int ReplyCount, DateTimeOffset? LastReplyAtUtc, bool? Following, int? Unread);

/// <summary>A thread: its first message and a page of replies in ascending order.</summary>
public sealed record ThreadResponse(ConversationEntryResponse Root, IReadOnlyList<ConversationEntryResponse> Items, string? NextCursor, bool HasMore, bool Following, long LastReadSequence);

/// <param name="Reacted">True adds the caller's reaction, false removes it.</param>
public sealed record SetReactionRequest(string? Emoji, bool Reacted);

public sealed record ThreadFollowRequest(bool Following);

public sealed record ThreadReadResponse(int Unread);

/// <param name="Excerpt">Up to 140 characters of the quoted message; null when it was deleted.</param>
public sealed record ReplyPreviewResponse(Guid Id, long Sequence, UserSummaryResponse? Author, string? Excerpt, bool Deleted);

/// <param name="ClientMessageId">Sender-generated id (for example a UUID), 1-64 characters. Retrying with the same id returns the original message; a different body is a 409 <c>idempotency_conflict</c>.</param>
/// <param name="ReplyToId">A message of the same conversation to reply to.</param>
/// <param name="AttachmentIds">Ready attachments the sender uploaded into this conversation (up to 10 by default). With attachments the body may be empty.</param>
/// <param name="ThreadRootId">Phase 16: reply in this message's thread.</param>
/// <param name="AlsoInConversation">With <paramref name="ThreadRootId"/>: also show the reply in the main conversation.</param>
/// <param name="MentionUserIds">Phase 17: participants the message mentions by name (the text should contain their <c>@Name</c>). <c>@everyone</c> and <c>@here</c> are read from the text.</param>
/// <param name="OriginalBody">Phase 90, support replies only: what the agent wrote when <paramref name="Body"/> is its translation. The customer never gets it.</param>
/// <param name="TranslatedTo">With <paramref name="OriginalBody"/>: the language of <paramref name="Body"/>.</param>
public sealed record SendMessageRequest(
    string? ClientMessageId, string? Body, Guid? ReplyToId, IReadOnlyList<Guid>? AttachmentIds = null, Guid? ThreadRootId = null, bool AlsoInConversation = false,
    IReadOnlyList<Guid>? MentionUserIds = null, IReadOnlyList<DocumentReferenceRequest>? Documents = null,
    string? OriginalBody = null, string? TranslatedTo = null);

/// <summary>A file on a company drive to link (Phases 81 and 82). The server reads its name and address there, as the sender.</summary>
/// <param name="Provider"><c>microsoft</c> or <c>google</c>.</param>
public sealed record DocumentReferenceRequest(string Provider, string DriveId, string ItemId);

public sealed record EditMessageRequest(string? Body);

/// <summary>Phase 79: asks for a copy of a conversation.</summary>
/// <param name="From">First moment included; null = from the start (or the caller's join).</param>
/// <param name="To">First moment no longer included; null = up to now.</param>
/// <param name="TimeZone">IANA name for the times on the readable page; default UTC.</param>
/// <param name="Language">Language of the readable page, <c>en</c> or <c>es</c>.</param>
public sealed record CreateExportRequest(DateTimeOffset? From, DateTimeOffset? To, bool IncludeFiles, string? TimeZone, string? Language);

/// <param name="CanExport">Whether the caller may export this conversation.</param>
/// <param name="Items">The caller's own exports of this conversation, newest first.</param>
public sealed record ConversationExportsResponse(bool CanExport, int AvailableDays, long MaxFileBytes, IReadOnlyList<ConversationExportResponse> Items);

/// <param name="Status"><c>pending</c>, <c>running</c>, <c>ready</c> or <c>failed</c>.</param>
/// <param name="SkippedFiles">Files left out: over the size limit or no longer available.</param>
/// <param name="ExpiresAtUtc">When it is erased; null until it is finished.</param>
public sealed record ConversationExportResponse(
    Guid Id, string Status, DateTimeOffset? From, DateTimeOffset? To, bool IncludeFiles, long Size, int Messages, int Files, int SkippedFiles,
    DateTimeOffset RequestedAtUtc, DateTimeOffset? ExpiresAtUtc);

/// <summary>Phase 78: what the caller deleted in a conversation and can still restore, newest first.</summary>
/// <param name="WindowDays">How long deleted messages can be restored; 0 when they are erased at once.</param>
public sealed record DeletedMessagesResponse(int WindowDays, IReadOnlyList<DeletedMessageResponse> Items);

/// <param name="Attachments">Names only; the files cannot be opened until the message is restored.</param>
public sealed record DeletedMessageResponse(
    Guid Id, long Sequence, UserSummaryResponse? Author, string Body, IReadOnlyList<Attachments.MessageAttachmentResponse> Attachments, Guid? ThreadRootId,
    DateTimeOffset CreatedAtUtc, DateTimeOffset DeletedAtUtc, DateTimeOffset RestorableUntilUtc, IReadOnlyList<LinkedDocumentResponse>? Documents = null);

public sealed record MarkConversationDeliveredRequest(long Sequence);

public sealed record ConversationDeliveredResponse(long LastDeliveredSequence);

/// <summary>A page of the conversation list (Phase 22), most recent activity first. Pass <paramref name="NextCursor"/> as <c>after</c> for the next page.</summary>
/// <param name="ArchivedCount">Phase 77: conversations in the caller's own archive.</param>
public sealed record ConversationListPageResponse(IReadOnlyList<ConversationSummaryResponse> Items, string? NextCursor, bool HasMore,
    int ArchivedCount = 0);

/// <summary>A page of history in ascending order. Pass <paramref name="NextCursor"/> as <c>before</c> to load older entries.</summary>
public sealed record ConversationHistoryResponse(IReadOnlyList<ConversationEntryResponse> Items, string? NextCursor, bool HasMore);

/// <summary>A message and its neighbours in the main timeline, ascending (redesign 2026-11).</summary>
/// <param name="HasOlder">More visible entries exist before the first item.</param>
/// <param name="HasNewer">More entries exist after the last item.</param>
public sealed record MessageContextResponse(IReadOnlyList<ConversationEntryResponse> Items, bool HasOlder, bool HasNewer);

/// <param name="OrganizationId">Set for an organization conversation; omit for a personal one.</param>
public sealed record OpenDirectConversationRequest(Guid UserId, Guid? OrganizationId);

public sealed record CreateGroupConversationRequest(string? Title, Guid? OrganizationId, IReadOnlyList<Guid>? UserIds);

/// <summary>Null fields are left unchanged; an empty description clears it.</summary>
public sealed record UpdateConversationRequest(string? Title, string? Description);

public sealed record AddParticipantsRequest(IReadOnlyList<Guid>? UserIds);

/// <param name="Role"><c>owner</c>, <c>administrator</c> or <c>member</c>.</param>
public sealed record ChangeParticipantRoleRequest(string? Role);

public sealed record MarkConversationReadRequest(long Sequence);

public sealed record ConversationReadResponse(long LastReadSequence, int UnreadCount);

/// <param name="NotificationLevel">Phase 17: <c>all</c>, <c>mentions</c> or <c>nothing</c>. Takes precedence over <paramref name="Muted"/>.</param>
/// <param name="Muted">Before Phase 17: true sets <c>mentions</c>, false sets <c>all</c>.</param>
public sealed record ConversationSettingsRequest(bool? Muted = null, string? NotificationLevel = null);
