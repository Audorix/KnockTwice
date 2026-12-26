/**
 * TypeScript mirrors of Audorix.KnockTwice.Contracts wire types. Keep in sync with
 * src/Core/Audorix.KnockTwice.Contracts (until an OpenAPI-generated client replaces them).
 */

export type HealthStatus = 'healthy' | 'degraded' | 'unhealthy';

export interface HealthCheckEntry {
  name: string;
  status: HealthStatus;
}

/** Body of GET /health/live and GET /health/ready. */
export interface HealthReportResponse {
  status: HealthStatus;
  checks: HealthCheckEntry[];
}

/** RFC 9457 problem document returned for API errors. */
export interface ProblemDocument {
  type?: string;
  title?: string;
  status?: number;
  code: string;
  traceId?: string;
  /** Present for validation_failed: request field → field-level error codes. */
  errors?: Record<string, string[]>;
  /** Present for setup_settings_invalid: configuration messages naming settings (never their values). */
  details?: string[];
}

export interface CsrfTokenResponse {
  token: string;
  headerName: string;
}

export interface AuthConfigurationResponse {
  registrationEnabled: boolean;
  requireConfirmedEmail: boolean;
  passwordMinimumLength: number;
  captcha: { provider: 'turnstile' | 'none'; siteKey: string | null };
  externalProviders: ('google' | 'microsoft')[];
  /** Development mode: registration creates a confirmed account and sends no email. */
  autoConfirmEmail: boolean;
  /** Installation administrators may populate demo data (development installations only). */
  demoDataEnabled: boolean;
  /** A branding removal key covers this installation: the copyright notice is hidden. */
  brandingRemoved?: boolean;
}

// ---- Setup wizard (/api/v1/setup) ---------------------------------------------------------

export interface SetupStatusResponse {
  required: boolean;
  completed: boolean;
}

export type DatabaseProvider = 'Sqlite' | 'PostgreSql';
export type EmailProvider = 'Smtp' | 'Postmark';
export type CaptchaProvider = 'Turnstile' | 'None';

export interface SetupConfigurationResponse {
  environment: string;
  database: {
    locked: boolean;
    provider: DatabaseProvider | null;
    supportedProviders: DatabaseProvider[];
    sqlitePath: string;
    postgreSqlHost: string;
    postgreSqlPort: number;
    postgreSqlDatabase: string;
  };
  email: {
    provider: EmailProvider;
    fromAddress: string;
    fromName: string;
    smtpHost: string;
    smtpPort: number;
    smtpSecurity: string;
    smtpSecurityModes: string[];
  };
  options: {
    developmentMode: boolean;
    publicBaseUrl: string | null;
    defaultLanguage: string;
    supportedLanguages: string[];
    captchaProvider: CaptchaProvider;
    captchaKeysConfigured: boolean;
  };
  passwordMinimumLength: number;
}

export interface SetupDatabaseInput {
  provider: DatabaseProvider;
  sqlite?: { path: string };
  postgreSql?: { host: string; port: number; database: string; username: string; password: string; sslMode: string };
}

export interface SetupEmailInput {
  provider: EmailProvider;
  fromAddress: string;
  fromName: string;
  smtp?: { host: string; port: number; security: string; username: string; password: string };
  postmark?: { serverToken: string; messageStream: string };
}

export interface SetupCompleteRequest {
  database: SetupDatabaseInput;
  email: SetupEmailInput;
  administrator: { email: string; displayName: string; password: string };
  options: {
    developmentMode: boolean;
    publicBaseUrl: string;
    defaultLanguage: string;
    captchaProvider: CaptchaProvider;
    captchaSiteKey: string;
    captchaSecretKey: string;
  };
}

export interface SetupDatabaseTestResponse {
  databaseExists: boolean;
  result: 'connected' | 'will_be_created';
}

export interface SetupCompleteResponse {
  administratorEmail: string;
  restarting: boolean;
}

export interface CurrentUserResponse {
  id: string;
  email: string;
  emailConfirmed: boolean;
  displayName: string;
  avatar: AvatarResponse;
  preferences: UserPreferences;
  hasPassword: boolean;
  externalProviders: string[];
  roles: string[];
  permissions: string[];
  /** Display ID, shown as @handle (2026-11-24). */
  handle?: string | null;
}

/** A contact's drawer details (2026-11-24): the email only when they share it. */
export interface ContactDetailsResponse {
  handle: string | null;
  email: string | null;
  emailShared: boolean;
}

/** Initials, and the profile photo's address when the person has one (redesign 2026-11). */
export interface AvatarResponse {
  initials: string;
  photoUrl?: string | null;
  generatedStyle?: string | null;
  generatedSeed?: string | null;
}

export interface UserSummary {
  id: string;
  displayName: string;
  avatar: AvatarResponse;
  /** The account was deleted (Phase 13); the client shows a localized "Deleted user". */
  deleted?: boolean;
}

/** A message found by search (Phase 14), with its conversation. */
export interface SearchResultResponse {
  conversation: ConversationSummaryResponse;
  message: ConversationEntryResponse;
}

export interface SearchResponse {
  /** Newest first (or oldest first with order=oldest). */
  items: SearchResultResponse[];
  nextCursor: string | null;
  /** First page only: all matches, and those with files, whatever the files filter. */
  counts?: SearchCountsResponse | null;
}

/** Phase 70: one of the caller's saved searches. Dates are yyyy-mm-dd. */
export interface SavedSearchResponse {
  id: string;
  name: string;
  query: string;
  conversationId: string | null;
  senderId: string | null;
  fromDate: string | null;
  toDate: string | null;
  scope: 'all' | 'messages' | 'files';
  order: 'newest' | 'oldest';
  updatedAtUtc: string;
}

export type SavedSearchRequest = Omit<SavedSearchResponse, 'id' | 'updatedAtUtc'>;

export interface SearchCountsResponse {
  total: number;
  withFiles: number;
}

/** A message and its neighbours in the main timeline, ascending (redesign 2026-11). */
export interface MessageContextResponse {
  items: ConversationEntryResponse[];
  hasOlder: boolean;
  hasNewer: boolean;
}

/** What deleting the signed-in account involves (Phase 13). */
export interface AccountDeletionCheckResponse {
  canDelete: boolean;
  blockingOrganizations: { organizationId: string; name: string }[];
  lastAdministrator: boolean;
  /** Confirm with the password; otherwise (external sign-in only) with the email address. */
  requiresPassword: boolean;
}

export interface ContactResponse {
  user: UserSummary;
  sinceUtc: string;
  /** Organizations both of you belong to (contacts list; null in the blocked list). */
  sharedOrganizations?: { id: string; name: string }[] | null;
}

export interface ContactRequestResponse {
  id: string;
  direction: 'incoming' | 'outgoing';
  user: UserSummary;
  createdAtUtc: string;
}

export type OrganizationRole = 'owner' | 'administrator' | 'member';
export type WorkspaceRole = 'administrator' | 'member';

// ---- Conversations (/api/v1/conversations, Phase 5) --------------------------------------

export type ParticipantRole = 'owner' | 'administrator' | 'member';

export interface ConversationSummaryResponse {
  id: string;
  /** "website": a visitor from an embedded widget (Phase 10), answered by the widget's responders. */
  type: 'direct' | 'group' | 'website' | 'channel';
  scope: 'personal' | 'organization';
  organizationId: string | null;
  organizationName: string | null;
  /** Group name, or the other person's name for direct conversations. */
  title: string;
  counterpart: UserSummary | null;
  /** "guest" for guests in channels (Phase 11). */
  myRole: ParticipantRole | 'guest';
  muted: boolean;
  lastSequence: number;
  lastReadSequence: number;
  unreadCount: number;
  lastActivityAtUtc: string;
  /** Channels (Phase 11). */
  workspaceId?: string | null;
  visibility?: 'public' | 'private' | null;
  /** Website conversations (Phase 11 support). */
  supportStatus?: 'open' | 'pending' | 'closed' | null;
  /** Phase 17: what notifies you here; `muted` is true for anything but "all". */
  notificationLevel?: NotificationLevel;
  /** Redesign 2026-11: pinned to the top of your own list. */
  pinned?: boolean;
  /** Redesign 2026-11: the newest message you may see (list endpoints only). */
  lastMessage?: ConversationLastMessage | null;
  /** Redesign 2026-11: an archived channel is read-only. */
  archivedAtUtc?: string | null;
  /** Phase 76: a channel shared with guests from outside the organization. */
  partnerRoom?: boolean;
  /** Phase 76: when your own access as a guest ends; null for members. */
  accessExpiresAtUtc?: string | null;
  /** Phase 77: in your own archive. `archivedAtUtc` is the archive of a whole channel. */
  personallyArchived?: boolean;
}

/** Excerpt is plain text; empty for a message with only files; null when deleted. */
export interface ConversationLastMessage {
  id: string;
  author: UserSummary | null;
  excerpt: string | null;
  deleted: boolean;
  createdAtUtc: string;
}

/** A file shared in a conversation (redesign 2026-11). */
export interface SharedFileResponse {
  file: { id: string; fileName: string; contentType: string; kind: string; size: number };
  messageId: string;
  sequence: number;
  author: UserSummary | null;
  sharedAtUtc: string;
  /** Phase 68: the thread a reply kept out of the conversation belongs to. */
  threadRootId?: string | null;
  /** Phase 71: pinned in the conversation for everyone. */
  pinned?: boolean;
}

/** Phase 71: a file pinned in a conversation. */
export interface PinnedFileResponse {
  file: SharedFileResponse;
  pinnedBy: UserSummary | null;
  pinnedAtUtc: string;
}

export interface SharedFilesResponse {
  items: SharedFileResponse[];
  nextCursor: string | null;
  hasMore: boolean;
}

export interface ConversationParticipantResponse {
  user: UserSummary;
  /** "guest" for guests in channels (Phase 11). */
  role: ParticipantRole | 'guest';
  joinedAtUtc: string;
  /** ADR-023 watermarks: received up to / read up to this sequence. */
  lastDeliveredSequence: number;
  lastReadSequence: number;
}

export interface ConversationDetailResponse {
  conversation: ConversationSummaryResponse;
  description: string | null;
  participants: ConversationParticipantResponse[];
}

export type ConversationEntryKind =
  | 'message'
  | 'created'
  | 'member_added'
  | 'member_removed'
  | 'member_left'
  | 'renamed'
  | 'description_changed'
  | 'role_changed'
  | 'assigned'
  | 'status_changed'
  | 'visibility_changed'
  | 'archived'
  | 'pinned'
  | 'host_changed'
  | 'exported'
  | 'imported';

export interface ConversationEntryResponse {
  id: string;
  sequence: number;
  kind: ConversationEntryKind;
  actor: UserSummary | null;
  subject: UserSummary | null;
  text: string | null;
  createdAtUtc: string;
  /** Message text; null for other kinds and deleted messages. */
  body?: string | null;
  /** Phase 90: a support reply that was translated into this language before it was sent. */
  translatedTo?: string | null;
  replyTo?: ReplyPreview | null;
  clientMessageId?: string | null;
  /** Highest version wins (edits and deletion increase it). */
  version?: number;
  editedAtUtc?: string | null;
  deletedAtUtc?: string | null;
  /** Files sent with the message (ready ones only; none on deleted messages). */
  attachments?: MessageAttachmentResponse[] | null;
  /** Phase 16: emoji reactions, in the order they were first used. */
  reactions?: ReactionResponse[] | null;
  /** Phase 16: set on a thread reply (the thread's first message). */
  threadRootId?: string | null;
  /** A thread reply that is also shown in the main conversation. */
  shownInConversation?: boolean;
  /** Set on a message that has a thread. */
  thread?: ThreadSummaryResponse | null;
  /** Phase 17: who the message mentions. */
  mentions?: MentionsResponse | null;
  /** Phase 18: pinned in its conversation. */
  pinned?: boolean;
  /** Phase 18: a forwarded copy; the original's author. */
  forwardedFrom?: UserSummary | null;
  /** Phase 18: saved by you (absent in realtime events). */
  saved?: boolean | null;
  /** Phase 80: the product the message was imported from ("slack"). */
  importedFrom?: string | null;
  /** Phase 81: documents on company drives the message links to. */
  documents?: LinkedDocumentResponse[] | null;
}

/** Phases 81 and 82: the company drives. */
export type DriveProvider = 'microsoft' | 'google';

/** Phase 81: name and type as they were when linked. Opening it needs the reader's own access there. */
export interface LinkedDocumentResponse {
  provider: string;
  name: string;
  contentType: string | null;
  size: number | null;
  url: string;
  /** Phase 84: its author saved a copy as a file of the message. */
  copied?: boolean;
}

/** Phase 81: the organization's app registration at Microsoft or Google; the secret is never returned. */
export interface DriveSettingsResponse {
  configured: boolean;
  /** A Microsoft tenant, or a Google Workspace domain. */
  tenantId: string | null;
  clientId: string | null;
  redirectUri: string;
}

/** Phase 83: a company drive that keeps the organization's documents; the credential is never returned. */
export interface FileStoreResponse {
  id: string;
  provider: DriveProvider;
  name: string;
  address: string;
  tenantId: string;
  clientId: string;
  active: boolean;
  files: number;
  bytes: number;
}

/** Phase 85: another system's access to the organization's support cases. */
export interface ServiceAccountResponse {
  id: string;
  name: string;
  readMessages: boolean;
  keyEnding: string;
  createdAtUtc: string;
  expiresAtUtc: string | null;
  lastUsedAtUtc: string | null;
}

export type WebhookEvent = 'case.created' | 'case.assigned' | 'case.status_changed' | 'case.priority_changed' | 'case.tags_changed' | 'case.message_added';

export interface WebhookResponse {
  id: string;
  name: string;
  url: string;
  events: WebhookEvent[];
  active: boolean;
  /** Failed attempts in a row. */
  failures: number;
  pending: number;
  failed: number;
  lastDeliveredAtUtc: string | null;
  createdAtUtc: string;
}

export interface WebhookDeliveryResponse {
  id: string;
  eventId: string;
  type: WebhookEvent | 'webhook.test';
  state: 'pending' | 'delivered' | 'failed';
  attempts: number;
  status: number | null;
  error: string | null;
  payload: string;
  createdAtUtc: string;
  lastAttemptAtUtc: string | null;
  nextAttemptAtUtc: string | null;
}

/** Phase 84: moving existing documents to where new ones go. Without a target: to the installation's storage. */
export interface FileMoveResponse {
  target: string | null;
  files: number;
  bytes: number;
  tooLarge: number;
  limits: string[];
  latest: FileMoveProgressResponse | null;
}

export interface FileMoveProgressResponse {
  state: 'running' | 'done' | 'stopped' | 'failed';
  files: number;
  bytes: number;
  movedFiles: number;
  movedBytes: number;
  skipped: number;
  /** Why it failed, or why a running move is waiting. */
  error: string | null;
  startedAtUtc: string;
  finishedAtUtc: string | null;
}

export interface DriveStatusResponse {
  provider: DriveProvider;
  /** The organization has set up its drive. */
  available: boolean;
  /** False also when the account has to be connected again. */
  connected: boolean;
  account: string | null;
}

export interface DriveItemResponse {
  driveId: string | null;
  id: string;
  kind: 'file' | 'folder' | 'library' | 'site';
  name: string;
  contentType: string | null;
  size: number | null;
  modifiedAtUtc: string | null;
}

export interface DrivePageResponse {
  items: DriveItemResponse[];
  nextCursor: string | null;
}

export interface PinnedMessageResponse {
  entry: ConversationEntryResponse;
  pinnedBy: UserSummary | null;
  pinnedAtUtc: string;
}

export interface SavedItemResponse {
  conversationId: string;
  conversationType: string;
  conversationTitle: string | null;
  entry: ConversationEntryResponse;
  savedAtUtc: string;
}

export interface SavedPageResponse {
  items: SavedItemResponse[];
  nextCursor: string | null;
  hasMore: boolean;
}

export interface MentionsResponse {
  userIds: string[];
  everyone: boolean;
  here: boolean;
}

export type NotificationLevel = 'all' | 'mentions' | 'nothing';

export interface MentionItemResponse {
  conversationId: string;
  conversationType: string;
  conversationTitle: string | null;
  entry: ConversationEntryResponse;
  unread: boolean;
}

/** Activity, "Needs my reply" (Phase 65): a conversation where someone addressed you and you have not written since. */
export interface AwaitingReplyItemResponse {
  conversationId: string;
  conversationType: string;
  conversationTitle: string | null;
  /** The newest unanswered message. */
  entry: ConversationEntryResponse;
  reason: 'direct' | 'mention' | 'reply';
  /** How many unanswered messages there are. */
  waiting: number;
}

export interface MentionPageResponse {
  items: MentionItemResponse[];
  nextCursor: string | null;
  hasMore: boolean;
}

export interface ReactionResponse {
  emoji: string;
  count: number;
  userIds: string[];
}

export interface ThreadSummaryResponse {
  replyCount: number;
  lastReplyAtUtc: string | null;
  /** The caller's state; absent in realtime events. */
  following: boolean | null;
  unread: number | null;
}

export interface ThreadResponse {
  root: ConversationEntryResponse;
  items: ConversationEntryResponse[];
  nextCursor: string | null;
  hasMore: boolean;
  following: boolean;
  lastReadSequence: number;
}

export interface ReactionChangedEvent {
  version: number;
  conversationId: string;
  messageId: string;
  reactions: ReactionResponse[];
}

export type ThemePreference = 'system' | 'light' | 'dark';

export interface UserPreferences {
  uiLanguage: string;
  /** Missing in responses from servers older than Phase 8. */
  theme?: ThemePreference;
  desktopNotifications?: boolean;
  notificationPreviews?: boolean;
  /** Phase 15: unread-message emails. */
  emailNotifications?: 'batched' | 'daily' | 'off';
  /** Contacts see the email address (2026-11-24; off by default). */
  shareEmailWithContacts?: boolean;
  /** Phase 66: no desktop or push notifications during these hours (emails wait until they end). */
  quietHours?: QuietHours;
  /** Phase 66: a separate alert when a support case is assigned to you (on by default). */
  supportAssignmentAlerts?: boolean;
  /** Phase 89: into which language messages are translated; null is the display language (send "display"). */
  translationLanguage?: string | null;
}

/** Phase 74: the phone platforms a server can push to (those it has FCM or APNs credentials for). */
export interface NativePushConfigurationResponse {
  platforms: ('android' | 'ios')[];
}

/** Phase 66: times are HH:mm in the IANA time zone (the browser's when saved). */
export interface QuietHours {
  enabled: boolean;
  start: string;
  end: string;
  timeZone: string | null;
}

/** Phase 67 adds audio and video, played inline. */
export type AttachmentKind = 'image' | 'audio' | 'video' | 'file';

export interface MessageAttachmentResponse {
  id: string;
  fileName: string;
  /** Detected from the content by the server. */
  contentType: string;
  kind: AttachmentKind;
  size: number;
  /** Phase 92: what is said in a voice note, once somebody has asked for it. */
  transcript?: string | null;
}

export type AttachmentStatus = 'pending_upload' | 'quarantined' | 'ready' | 'rejected' | 'deleted';

export interface AttachmentResponse extends MessageAttachmentResponse {
  conversationId: string;
  status: AttachmentStatus;
  messageId: string | null;
  createdAtUtc: string;
}

export interface AttachmentLimitsResponse {
  maxFileSize: number;
  maxPerMessage: number;
  /** Bytes per person; 0 = unlimited. */
  userQuota: number;
  allowedExtensions: string[];
  scanningEnabled: boolean;
}

/** A private chat: in server memory only, for as long as the initiator's sign-in session lasts. */
export interface PrivateChatResponse {
  id: string;
  status: 'invited' | 'active';
  isInitiator: boolean;
  counterpart: UserSummary | null;
  initiator: UserSummary | null;
  createdAtUtc: string;
  acceptedAtUtc: string | null;
  invitationExpiresAtUtc: string;
  usedBytes: number;
  maxBytes: number;
  maxFileSize: number;
  organizationId?: string | null;
}

export interface PrivateAttachmentResponse {
  id: string;
  fileName: string;
  contentType: string;
  kind: AttachmentKind;
  size: number;
}

export interface PrivateMessageResponse {
  id: string;
  sequence: number;
  author: UserSummary | null;
  authorId: string;
  clientMessageId: string;
  body: string;
  attachments: PrivateAttachmentResponse[];
  createdAtUtc: string;
}

export interface PrivateChatDetailResponse {
  chat: PrivateChatResponse;
  messages: PrivateMessageResponse[];
}

export interface ReplyPreview {
  id: string;
  sequence: number;
  author: UserSummary | null;
  excerpt: string | null;
  deleted: boolean;
}

export interface ConversationHistoryResponse {
  items: ConversationEntryResponse[];
  nextCursor: string | null;
  hasMore: boolean;
}

/** A page of the conversation list (Phase 22). Pass nextCursor as `after` for the next page. */
/** Phase 78: a message you deleted and can still restore. The files open again once it is restored. */
export interface DeletedMessageResponse {
  id: string;
  sequence: number;
  author: UserSummary | null;
  body: string;
  attachments: MessageAttachmentResponse[];
  threadRootId: string | null;
  createdAtUtc: string;
  deletedAtUtc: string;
  restorableUntilUtc: string;
  documents?: LinkedDocumentResponse[] | null;
}

/** Phase 80: an import into an organization, for its owners. */
export interface ImportResponse {
  id: string;
  source: string;
  fileName: string;
  size: number;
  status: 'checking' | 'checked' | 'importing' | 'completed' | 'failed';
  errorCode: string | null;
  canRetry: boolean;
  doneMessages: number;
  totalMessages: number;
  createdAtUtc: string;
  completedAtUtc: string | null;
  expiresAtUtc: string | null;
  /** Only when one import is read, not in the list. */
  report: ImportReportResponse | null;
}

export interface ImportsResponse {
  /** 0 = importing is turned off. */
  maxFileBytes: number;
  messageRetentionDays: number;
  items: ImportResponse[];
}

export interface ImportReportResponse {
  people: number;
  matchedPeople: number;
  unmatched: string[];
  directConversations: number;
  channels: ImportChannelResponse[];
  skipped: { channel: string; at: string | null; reason: string; detail: string | null }[];
}

export interface ImportChannelResponse {
  id: string;
  name: string;
  private: boolean;
  archived: boolean;
  messages: number;
  from: string | null;
  to: string | null;
  reactions: number;
  /** Records left out, by reason. */
  skipped: Record<string, number>;
  selected: boolean;
  state: 'new' | 'partial' | 'imported';
  conversationId: string | null;
}

/** Phase 79: one of your exports of a conversation. */
export interface ConversationExportResponse {
  id: string;
  status: 'pending' | 'running' | 'ready' | 'failed';
  from: string | null;
  /** First moment no longer included. */
  to: string | null;
  includeFiles: boolean;
  size: number;
  messages: number;
  files: number;
  /** Files left out: over the size limit or no longer available. */
  skippedFiles: number;
  requestedAtUtc: string;
  expiresAtUtc: string | null;
}

export interface ConversationExportsResponse {
  canExport: boolean;
  availableDays: number;
  maxFileBytes: number;
  items: ConversationExportResponse[];
}

export interface CreateExportRequest {
  from: string | null;
  to: string | null;
  includeFiles: boolean;
  timeZone: string;
  language: string;
}

export interface DeletedMessagesResponse {
  /** How long deleted messages can be restored; 0 when they are erased at once. */
  windowDays: number;
  items: DeletedMessageResponse[];
}

export interface ConversationListPageResponse {
  items: ConversationSummaryResponse[];
  nextCursor: string | null;
  hasMore: boolean;
  /** Phase 77: conversations in your own archive. */
  archivedCount?: number;
}

export interface ConversationReadResponse {
  lastReadSequence: number;
  unreadCount: number;
}

export interface OrganizationResponse {
  id: string;
  name: string;
  myRole: OrganizationRole;
  createdAtUtc: string;
  myPermissions: string[];
  /** Phase 11: the caller is a support agent; organization configuration. Missing from older servers. */
  supportAgent?: boolean;
  guestsEnabled?: boolean;
  channelCreation?: 'members' | 'administrators';
  privateChatsRequireSharedTeam?: boolean;
  /** Square picture and wide background image (2026-11-24); versioned addresses, null when none. */
  photoUrl?: string | null;
  bannerUrl?: string | null;
}

export interface OrganizationMemberResponse {
  user: UserSummary;
  role: OrganizationRole;
  joinedAtUtc: string;
  supportAgent?: boolean;
}

export interface InvitationResponse {
  id: string;
  email: string;
  role: OrganizationRole;
  createdAtUtc: string;
  expiresAtUtc: string;
}

export interface OrganizationMembersResponse {
  members: OrganizationMemberResponse[];
  invitations: InvitationResponse[] | null;
}

export interface MyInvitationResponse {
  id: string;
  organizationId: string;
  organizationName: string;
  role: OrganizationRole;
  invitedBy: UserSummary | null;
  expiresAtUtc: string;
}

export interface WorkspaceResponse {
  id: string;
  organizationId: string;
  name: string;
  myRole: WorkspaceRole | null;
  createdAtUtc: string;
}

export interface WorkspaceMemberResponse {
  user: UserSummary;
  role: WorkspaceRole;
  joinedAtUtc: string;
}

export interface SessionResponse {
  id: string;
  description: string;
  createdAtUtc: string;
  lastSeenAtUtc: string;
  expiresAtUtc: string;
  persistent: boolean;
  current: boolean;
}

// ---- Website widgets (Phase 10) ------------------------------------------------------------

export type WidgetPosition = 'right' | 'left';
export type WidgetLanguage = 'auto' | 'en' | 'es';

/** A widget as its organization's managers see it; the signing secret is never included. */
export interface WidgetResponse {
  id: string;
  organizationId: string;
  name: string;
  title: string;
  welcomeMessage: string | null;
  accentColor: string;
  position: WidgetPosition;
  defaultLanguage: WidgetLanguage;
  allowAnonymous: boolean;
  enabled: boolean;
  allowedOrigins: string[];
  responders: UserSummary[];
  createdAtUtc: string;
  updatedAtUtc: string;
  /** Phase 56: when the team answers. */
  businessHours?: WidgetBusinessHours;
  /** Phase 57: allowed websites the chat was seen loading on (others: not seen yet). */
  installations?: WidgetInstallation[];
  /** Phase 61: the support email address customers write to; null: no email. */
  inboundEmail?: string | null;
}

/** Phase 57, install check: reported by the visitor's browser when the chat loads; refreshed every few minutes. */
export interface WidgetInstallation {
  origin: string;
  firstSeenAtUtc: string;
  lastSeenAtUtc: string;
}

export type Weekday = 'monday' | 'tuesday' | 'wednesday' | 'thursday' | 'friday' | 'saturday' | 'sunday';

/** One open day; times `HH:mm` (`24:00` closes at midnight). */
export interface WidgetBusinessDay {
  day: Weekday;
  opens: string;
  closes: string;
}

/** Phase 56. `enabled` false: the team answers at any time. Days not listed are closed. */
export interface WidgetBusinessHours {
  enabled: boolean;
  /** IANA id, e.g. Europe/Madrid. */
  timeZone: string;
  days: WidgetBusinessDay[];
}

/** Returned once on creation and on secret rotation. */
export interface WidgetSecretResponse {
  widget: WidgetResponse;
  signingSecret: string;
}

/** Null or missing fields stay unchanged. */
export interface UpdateWidgetRequest {
  name?: string;
  title?: string;
  welcomeMessage?: string;
  accentColor?: string;
  position?: WidgetPosition;
  defaultLanguage?: WidgetLanguage;
  allowAnonymous?: boolean;
  allowedOrigins?: string[];
  enabled?: boolean;
  responderIds?: string[];
  businessHours?: { enabled: boolean; timeZone?: string; days?: WidgetBusinessDay[] };
  /** Phase 61: "" removes it. */
  inboundEmail?: string;
}

export interface WidgetConfigResponse {
  id: string;
  title: string;
  welcomeMessage: string | null;
  accentColor: string;
  position: WidgetPosition;
  defaultLanguage: WidgetLanguage;
  allowAnonymous: boolean;
  /** 0 when attachments are off. */
  maxFileSize: number;
  /** Phase 56: inside business hours (always true without them). */
  open?: boolean;
  /** A branding removal key covers this installation: the copyright notice is hidden. */
  brandingRemoved?: boolean;
  /** Phase 56: the next opening while closed. */
  opensAtUtc?: string | null;
}

/** Phase 60: one of a signed-in visitor's cases (customer portal). */
export interface VisitorCaseSummaryResponse {
  conversationId: string;
  caseNumber: number | null;
  status: SupportStatus;
  /** The visitor's first message, shortened. */
  title: string | null;
  createdAtUtc: string;
  lastActivityAtUtc: string;
  /** The case the chat shows. */
  current: boolean;
  /** False for cases resolved longer ago than the resume window (read-only). */
  canResume: boolean;
}

/** Phase 56: the visitor's case. */
export interface VisitorCaseResponse {
  /** Shown as #1042. */
  caseNumber: number | null;
  status: SupportStatus;
  assignedTo: UserSummary | null;
  /** While waiting for an agent: 1 for the next to be assigned. */
  queuePosition: number | null;
  replyEmail: string | null;
}

export interface VisitorSessionResponse {
  token: string;
  expiresAtUtc: string;
  visitorId: string;
  displayName: string;
  identified: boolean;
}

export interface VisitorConversationResponse {
  conversationId: string | null;
  visitorUserId: string;
  items: ConversationEntryResponse[];
  nextCursor: string | null;
  hasMore: boolean;
  responders: UserSummary[];
  lastReadSequence: number;
  case?: VisitorCaseResponse | null;
}

// ---- Business communication (Phase 11) ----------------------------------------------------

export type ChannelVisibility = 'public' | 'private';

export interface TeamSummary {
  id: string;
  name: string;
}

export interface ChannelResponse {
  id: string;
  organizationId: string;
  workspaceId: string;
  workspaceName: string;
  name: string;
  description: string | null;
  visibility: ChannelVisibility;
  memberCount: number;
  joined: boolean;
  /** manager | member | guest, or null when the caller does not take part. */
  myRole: 'manager' | 'member' | 'guest' | null;
  canManage: boolean;
  teams: TeamSummary[];
  createdAtUtc: string;
  lastActivityAtUtc: string;
  /** Redesign 2026-11: set while the channel is archived (read-only). */
  archivedAtUtc?: string | null;
  /** Phase 76: a private channel shared with guests, and the member responsible for it. */
  partnerRoom?: boolean;
  hostUserId?: string | null;
}

export interface ChannelMemberResponse {
  user: UserSummary;
  role: 'manager' | 'member' | 'guest';
  joinedAtUtc: string;
  /** Phase 76: when a guest's access ends; for managers and the guest. */
  accessExpiresAtUtc?: string | null;
}

/** Phase 76: how long a guest can be let into a partner room, in days. */
export const guestAccessDays = [7, 30, 90, 365] as const;
export const defaultGuestAccessDays = 90;

export interface ChannelDetailResponse {
  channel: ChannelResponse;
  members: ChannelMemberResponse[];
}

export interface TeamResponse {
  id: string;
  workspaceId: string;
  name: string;
  description: string | null;
  memberCount: number;
  myRole: 'manager' | 'member' | null;
  canManage: boolean;
  createdAtUtc: string;
}

export interface TeamMemberResponse {
  user: UserSummary;
  role: 'manager' | 'member';
  joinedAtUtc: string;
}

export interface GuestInvitationResponse {
  id: string;
  email: string;
  channelId: string;
  channelName: string;
  invitedBy: UserSummary | null;
  createdAtUtc: string;
  expiresAtUtc: string;
  /** Phase 76: days of access, counted from accepting. */
  accessDays: number;
}

export interface MyGuestInvitationResponse {
  id: string;
  organizationId: string;
  organizationName: string;
  channelId: string;
  channelName: string;
  invitedBy: UserSummary | null;
  expiresAtUtc: string;
  accessDays: number;
}

export interface GuestResponse {
  user: UserSummary;
  joinedAtUtc: string;
  accessExpiresAtUtc: string;
  /** Partner rooms, each with its own end date (Phase 76). */
  channels: { id: string; name: string; accessExpiresAtUtc: string }[];
}

/** `closed` is shown as "Resolved"; `pending` waits for the customer (redesign 2026-11). */
export type SupportStatus = 'open' | 'pending' | 'closed';

/** Phase 58: how urgent a support case is. */
export type SupportPriority = 'low' | 'normal' | 'high' | 'urgent';

/** Phase 58: a tag in use on the organization's support cases. */
export interface SupportTagResponse {
  tag: string;
  cases: number;
}

/** Phase 58: a saved reply; {{customer}}, {{agent}} and {{case}} are filled in when inserted. */
export interface SavedReplyResponse {
  id: string;
  title: string;
  body: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface SupportConversationResponse {
  conversationId: string;
  visitorName: string;
  widgetId: string | null;
  widgetName: string | null;
  status: SupportStatus;
  assignedTo: UserSummary | null;
  participating: boolean;
  unreadCount: number;
  createdAtUtc: string;
  lastActivityAtUtc: string;
  /** What the conversation is about, set by support staff. */
  subject?: string | null;
  /** Phase 56: readable reference, shown as #1042. */
  caseNumber?: number | null;
  /** Phase 56: where the visitor asked to be answered by email (not verified). */
  replyEmail?: string | null;
  /** Phase 57: started by an owner or administrator from the widget settings. */
  isTest?: boolean;
  /** Phase 58. */
  priority?: SupportPriority;
  /** Phase 58: lower case. */
  tags?: string[];
  /** Phase 59: the team's first reply. */
  firstResponseAtUtc?: string | null;
  /** Phase 59: when the first reply is due, while nobody has answered. */
  firstResponseDueAtUtc?: string | null;
  /** Phase 61: the case started with an email. */
  viaEmail?: boolean;
}

/** Phase 59: first-response targets per priority, in minutes. */
export interface SupportTargetsResponse {
  low: number;
  normal: number;
  high: number;
  urgent: number;
}

/** Phase 59: support numbers for cases created in the period, and the queue now. */
export interface SupportMetricsResponse {
  fromUtc: string;
  toUtc: string;
  cases: number;
  responded: number;
  medianFirstResponseSeconds: number | null;
  withinTarget: number;
  abandoned: number;
  handoffs: number;
  queue: { waiting: number; oldestWaitingSinceUtc: string | null; overdue: number; byPriority: Record<SupportPriority, number> };
  targets: SupportTargetsResponse;
}

export interface SupportInboxItemResponse {
  conversation: SupportConversationResponse;
  /** The subject, or the first message while there is none. */
  title: string | null;
  lastMessage: { text: string; fromCustomer: boolean; sentAtUtc: string } | null;
}

export interface SupportInboxPageResponse {
  items: SupportInboxItemResponse[];
  total: number;
  counts: { open: number; pending: number; closed: number; all: number; unassignedOpen?: number };
}

/** An internal note: visible to the support team, never to the customer. */
export interface SupportNoteResponse {
  id: string;
  conversationId: string;
  author: UserSummary | null;
  body: string;
  createdAtUtc: string;
}

/** Phase 86: what administrators may allow to be sent with a ticket. */
export type TicketField = 'priority' | 'tags' | 'customerName' | 'customerEmail';

/** Who receives text for AI (Phase 88). */
export interface AiReceiver {
  provider: 'OpenAICompatible' | 'Ollama' | 'Anthropic';
  /** Null inside the installation's own network. */
  host: string | null;
  local: boolean;
  /** The installation's provider. */
  shared: boolean;
}

export interface AiCapabilityResponse {
  capability: 'translation' | 'speech';
  source: 'off' | 'own' | 'shared';
  canChange: boolean;
  provider: 'OpenAICompatible' | 'Anthropic' | null;
  endpoint: string | null;
  model: string | null;
  hasKey: boolean;
  monthlyTokenLimit: number | null;
  receiver: AiReceiver | null;
  /** The installation's provider, when organizations may use it. */
  offered: AiReceiver | null;
  error: string | null;
  /** The current month first. */
  usage: { month: string; inputTokens: number; outputTokens: number; requests: number; audioSeconds?: number }[];
  /** Phase 90: support cases are translated both ways. */
  supportCases?: boolean;
  /** Phase 92, for speech: members may have voice notes turned into text. */
  voiceNotes?: boolean;
  /** Phase 91: speech is limited in minutes of audio. */
  monthlyMinuteLimit?: number | null;
}

/** Phase 91: work that waits for an AI provider. */
export interface AiJob {
  id: string;
  state: 'waiting' | 'running' | 'done' | 'failed' | 'cancelled';
  audioSeconds: number;
  attempts: number;
  maxAttempts: number;
  requestedAt: string;
  /** While it waits after a failed attempt. */
  nextAttemptAt: string | null;
  finishedAt: string | null;
  error: string | null;
  /** What was said; empty when nobody speaks. */
  text: string | null;
}

export interface SpeechTrial {
  trial: AiJob | null;
}

/** Phase 92: whether this person can have voice notes of a conversation turned into text. */
export interface TranscriptionAvailability {
  available: boolean;
  reason: string | null;
  receiver: AiReceiver | null;
}

export interface VoiceTranscript {
  state: 'none' | 'waiting' | 'running' | 'done' | 'failed' | 'cancelled';
  text: string | null;
  error: string | null;
  nextAttemptAt: string | null;
  /** Only whoever asked can. */
  canCancel: boolean;
}

export interface TranslationAvailability {
  available: boolean;
  reason: string | null;
  receiver: AiReceiver | null;
  /** Phase 89: this person has the conversation translated as they read it. */
  automatic?: boolean;
  /** Phase 90: a support case of an organization that has cases translated both ways. */
  support?: { customerLanguage: string | null } | null;
}

export interface TicketSystemResponse {
  provider: 'zendesk';
  /** The Zendesk subdomain; null when there is no connection. */
  account: string | null;
  clientId: string | null;
  fields: TicketField[];
  /** Why statuses could not be read the last time. */
  error: string | null;
}

export type TicketStatus = 'new' | 'open' | 'pending' | 'hold' | 'solved' | 'closed' | 'missing' | 'unknown';

export interface ExternalTicketResponse {
  state: 'creating' | 'linked';
  number: string | null;
  url: string | null;
  status: TicketStatus | null;
  /** False when it belongs to an earlier connection. */
  updated: boolean;
  checkedAtUtc: string | null;
  error: string | null;
  nextAttemptAtUtc: string | null;
}

export interface CaseTicketResponse {
  available: boolean;
  canManage: boolean;
  provider: 'zendesk' | null;
  ticket: ExternalTicketResponse | null;
}

export interface TicketDraftResponse {
  subject: string;
  summary: string;
  fields: { name: 'source' | TicketField; value: string }[];
}
