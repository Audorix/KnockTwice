import type {
  AttachmentLimitsResponse,
  AttachmentResponse,
  AuthConfigurationResponse,
  AwaitingReplyItemResponse,
  ContactRequestResponse,
  ContactResponse,
  ConversationDetailResponse,
  ConversationEntryResponse,
  ConversationHistoryResponse,
  ConversationSummaryResponse,
  CurrentUserResponse,
  MentionPageResponse,
  NativePushConfigurationResponse,
  OrganizationMembersResponse,
  OrganizationResponse,
  QuietHours,
  PinnedFileResponse,
  PinnedMessageResponse,
  ReactionResponse,
  SearchResponse,
  ThreadResponse,
  TranscriptionAvailability,
  TranslationAvailability,
  UserSummary,
  VoiceTranscript,
} from '@contracts';
import { ApiError, type ApiClient } from './client';

const transcriptOf = (attachmentId: string) => `/api/v1/attachments/${encodeURIComponent(attachmentId)}/transcript`;

/** The calls the app makes, typed with the web app's contracts. */
export const knockTwice = {
  /** Answers only on a Knock Twice server: used to check the address before signing in. */
  config: (api: ApiClient) => api.get<AuthConfigurationResponse>('/api/v1/auth/config'),

  async me(api: ApiClient): Promise<CurrentUserResponse | null> {
    try {
      return (await api.get<CurrentUserResponse>('/api/v1/users/me')) ?? null;
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) return null;
      throw error;
    }
  },

  async signIn(api: ApiClient, email: string, password: string): Promise<CurrentUserResponse> {
    const user = await api.send<CurrentUserResponse>('POST', '/api/v1/auth/login', { email, password, rememberMe: true });
    api.resetCsrf();
    return user!;
  },

  async signOut(api: ApiClient): Promise<void> {
    try {
      await api.send('POST', '/api/v1/auth/logout');
    } finally {
      api.resetCsrf();
    }
  },

  conversations: async (api: ApiClient) => (await api.get<ConversationSummaryResponse[]>('/api/v1/conversations')) ?? [],

  // People, contacts and requests (Phase 130).
  contacts: async (api: ApiClient) => (await api.get<ContactResponse[]>('/api/v1/contacts')) ?? [],

  contactRequests: async (api: ApiClient) => (await api.get<ContactRequestResponse[]>('/api/v1/contacts/requests')) ?? [],

  /** Anyone by exact email address; names only match people in your organizations. */
  findPeople: async (api: ApiClient, query: string) => (await api.get<UserSummary[]>(`/api/v1/users/search?q=${encodeURIComponent(query)}`)) ?? [],

  /** Asking someone who already asked you makes you contacts at once. */
  requestContact: async (api: ApiClient, userId: string) =>
    (await api.send<{ status: 'pending' | 'accepted' }>('POST', '/api/v1/contacts/requests', { userId }))!.status,

  acceptContact: (api: ApiClient, requestId: string) => api.send('POST', `/api/v1/contacts/requests/${encodeURIComponent(requestId)}/accept`),

  declineContact: (api: ApiClient, requestId: string) => api.send('POST', `/api/v1/contacts/requests/${encodeURIComponent(requestId)}/reject`),

  cancelContactRequest: (api: ApiClient, requestId: string) => api.send('DELETE', `/api/v1/contacts/requests/${encodeURIComponent(requestId)}`),

  organizations: async (api: ApiClient) => (await api.get<OrganizationResponse[]>('/api/v1/organizations')) ?? [],

  organizationMembers: async (api: ApiClient, organizationId: string) =>
    (await api.get<OrganizationMembersResponse>(`/api/v1/organizations/${encodeURIComponent(organizationId)}/members`))?.members ?? [],

  /** Opens the direct chat, or creates it: personal with a contact, inside the organization with a colleague. */
  openDirect: async (api: ApiClient, userId: string, organizationId: string | null) =>
    (await api.send<ConversationSummaryResponse>('POST', '/api/v1/conversations/direct', { userId, organizationId }))!,

  history: async (api: ApiClient, conversationId: string, before?: string) =>
    (await api.get<ConversationHistoryResponse>(
      `${conversation(conversationId)}/history${before ? `?before=${encodeURIComponent(before)}` : ''}`,
    )) ?? { items: [], nextCursor: null, hasMore: false },

  /** The same client message id on every retry: the server stores the message once. */
  send: async (api: ApiClient, conversationId: string, message: OutgoingMessage) =>
    (await api.send<ConversationEntryResponse>('POST', `${conversation(conversationId)}/messages`, {
      clientMessageId: message.clientMessageId,
      body: message.body,
      replyToId: null,
      attachmentIds: message.attachmentIds ?? [],
      threadRootId: message.threadRootId ?? null,
      alsoInConversation: message.alsoInConversation ?? false,
      mentionUserIds: [],
    }))!,

  markRead: (api: ApiClient, conversationId: string, sequence: number) => api.send('POST', `${conversation(conversationId)}/read`, { sequence }),

  detail: async (api: ApiClient, conversationId: string) => (await api.get<ConversationDetailResponse>(conversation(conversationId)))!,

  // Files (Phase 7 endpoints).
  limits: async (api: ApiClient) => (await api.get<AttachmentLimitsResponse>('/api/v1/attachments/limits'))!,

  /** Uploads a picked file as a multipart form, like the web app. */
  async upload(api: ApiClient, conversationId: string, file: LocalFile): Promise<AttachmentResponse> {
    const form = new FormData();
    // Expo's fetch sends Blob parts (an expo-file-system File is one), not `{ uri }` objects.
    form.append('file', file.blob, file.name);
    return (await api.send<AttachmentResponse>('POST', `${conversation(conversationId)}/attachments`, form))!;
  },

  attachment: async (api: ApiClient, attachmentId: string) => (await api.get<AttachmentResponse>(attachment(attachmentId)))!,

  /** Removes an upload that was not sent. */
  discardUpload: (api: ApiClient, attachmentId: string) => api.send('DELETE', attachment(attachmentId)),

  contentPath: (attachmentId: string) => `${attachment(attachmentId)}/content`,

  // Reactions and threads (Phase 16).
  setReaction: async (api: ApiClient, conversationId: string, messageId: string, emoji: string, reacted: boolean) =>
    (await api.send<ReactionResponse[]>('PUT', `${message(conversationId, messageId)}/reactions`, { emoji, reacted })) ?? [],

  thread: async (api: ApiClient, conversationId: string, messageId: string, before?: string) =>
    (await api.get<ThreadResponse>(`${message(conversationId, messageId)}/thread${before ? `?before=${encodeURIComponent(before)}` : ''}`))!,

  markThreadRead: (api: ApiClient, conversationId: string, messageId: string, sequence: number) =>
    api.send('POST', `${message(conversationId, messageId)}/thread/read`, { sequence }),

  followThread: (api: ApiClient, conversationId: string, messageId: string, following: boolean) =>
    api.send('PUT', `${message(conversationId, messageId)}/thread/follow`, { following }),

  // Pins for everyone (Phases 18 and 71).
  pins: async (api: ApiClient, conversationId: string) => (await api.get<PinnedMessageResponse[]>(`${conversation(conversationId)}/pins`)) ?? [],

  filePins: async (api: ApiClient, conversationId: string) => (await api.get<PinnedFileResponse[]>(`${conversation(conversationId)}/pins/files`)) ?? [],

  /** The person's own archive (Phase 77); nobody else sees it. */
  setArchived: (api: ApiClient, conversationId: string, archived: boolean) =>
    api.send('PUT', `${conversation(conversationId)}/archived`, { archived }),

  setPinned: (api: ApiClient, conversationId: string, messageId: string, pinned: boolean) =>
    api.send('PUT', `${message(conversationId, messageId)}/pin`, { pinned }),

  setFilePinned: (api: ApiClient, conversationId: string, attachmentId: string, pinned: boolean) =>
    api.send('PUT', `${conversation(conversationId)}/files/${encodeURIComponent(attachmentId)}/pin`, { pinned }),

  // Translation (Phases 88 and 89).
  translation: async (api: ApiClient, conversationId: string) => (await api.get<TranslationAvailability>(`${conversation(conversationId)}/translation`)) ?? null,

  /** For this person only, on all their devices. */
  setAutomaticTranslation: async (api: ApiClient, conversationId: string, automatic: boolean) =>
    (await api.send<TranslationAvailability>('PUT', `${conversation(conversationId)}/translation`, { automatic }))!,

  translate: async (api: ApiClient, conversationId: string, messageId: string, targetLanguage: string) =>
    (await api.send<{ translation: string }>('POST', `${message(conversationId, messageId)}/translate`, { targetLanguage }))!.translation,

  // Voice notes as text (Phase 92).
  transcription: async (api: ApiClient, conversationId: string) => (await api.get<TranscriptionAvailability>(`${conversation(conversationId)}/transcription`)) ?? null,

  transcript: async (api: ApiClient, attachmentId: string) => (await api.get<VoiceTranscript>(transcriptOf(attachmentId)))!,

  askForTranscript: async (api: ApiClient, attachmentId: string) => (await api.send<VoiceTranscript>('POST', transcriptOf(attachmentId)))!,

  cancelTranscript: async (api: ApiClient, attachmentId: string) => (await api.send<VoiceTranscript>('POST', `${transcriptOf(attachmentId)}/cancel`))!,

  // Drafts (Phase 20): one per conversation and thread, shared by every device.
  drafts: async (api: ApiClient) => (await api.get<DraftResponse[]>('/api/v1/drafts')) ?? [],

  /** Empty text without a reply target removes the draft. */
  saveDraft: (api: ApiClient, conversationId: string, draft: { body: string; replyToId?: string | null; threadRootId?: string | null }) =>
    api.send('PUT', `${conversation(conversationId)}/draft`, { body: draft.body, replyToId: draft.replyToId ?? null, threadRootId: draft.threadRootId ?? null }),

  // Search (Phase 14): every word may be the start of a word; newest first.
  async search(api: ApiClient, query: string, options: { hasFiles?: boolean; cursor?: string | null } = {}): Promise<SearchResponse> {
    const params = [`q=${encodeURIComponent(query)}`];
    if (options.hasFiles !== undefined) params.push(`hasFiles=${options.hasFiles}`);
    if (options.cursor) params.push(`cursor=${encodeURIComponent(options.cursor)}`);
    return (await api.get<SearchResponse>(`/api/v1/search?${params.join('&')}`)) ?? { items: [], nextCursor: null };
  },

  // Activity (Phases 17 and 65).
  mentions: async (api: ApiClient, before?: string | null) =>
    (await api.get<MentionPageResponse>(`/api/v1/mentions${before ? `?before=${encodeURIComponent(before)}` : ''}`)) ?? { items: [], nextCursor: null, hasMore: false },

  unreadMentions: async (api: ApiClient) => (await api.get<{ unread: number }>('/api/v1/mentions/unread'))?.unread ?? 0,

  needsReply: async (api: ApiClient) => (await api.get<AwaitingReplyItemResponse[]>('/api/v1/activity/needs-reply')) ?? [],

  // Push to this phone (Phase 74).
  pushPlatforms: async (api: ApiClient) => (await api.get<NativePushConfigurationResponse>('/api/v1/notifications/devices'))?.platforms ?? [],

  registerDevice: (api: ApiClient, platform: 'android' | 'ios', token: string) => api.send('POST', '/api/v1/notifications/devices', { platform, token }),

  unregisterDevice: (api: ApiClient, platform: 'android' | 'ios', token: string) => api.send('POST', '/api/v1/notifications/devices/remove', { platform, token }),

  /** Quiet hours, previews and the reading language (Phases 15, 66 and 89); returns the updated user. */
  savePreferences: async (api: ApiClient, change: { quietHours?: QuietHours; notificationPreviews?: boolean; translationLanguage?: string }) =>
    (await api.send<CurrentUserResponse>('PUT', '/api/v1/users/me/preferences', change))!,

  /** Marks what you were sent, up to the sequence, as answered without a reply. */
  markReplyDone: (api: ApiClient, conversationId: string, sequence: number) =>
    api.send('PUT', `${conversation(conversationId)}/reply-done`, { sequence }),
};

/** A saved draft (the web app's planning API; not in the shared contracts file). */
export interface DraftResponse {
  conversationId: string;
  threadRootId: string | null;
  body: string;
  replyToId: string | null;
  updatedAtUtc: string;
}

export interface OutgoingMessage {
  clientMessageId: string;
  body: string;
  attachmentIds?: string[];
  threadRootId?: string | null;
  alsoInConversation?: boolean;
}

/** A picked photo or document, still on the device. */
export interface LocalFile {
  uri: string;
  name: string;
  type: string;
  size?: number;
  /** The file's content (an expo-file-system `File`, read when the request is sent). */
  blob: Blob;
}

const conversation = (id: string) => `/api/v1/conversations/${encodeURIComponent(id)}`;
const message = (conversationId: string, messageId: string) => `${conversation(conversationId)}/messages/${encodeURIComponent(messageId)}`;
const attachment = (id: string) => `/api/v1/attachments/${encodeURIComponent(id)}`;
