import type {
  AttachmentLimitsResponse,
  AttachmentResponse,
  AuthConfigurationResponse,
  ConversationDetailResponse,
  ConversationEntryResponse,
  ConversationHistoryResponse,
  ConversationSummaryResponse,
  CurrentUserResponse,
  PinnedFileResponse,
  PinnedMessageResponse,
  ReactionResponse,
  ThreadResponse,
} from '@contracts';
import { ApiError, type ApiClient } from './client';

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

  setPinned: (api: ApiClient, conversationId: string, messageId: string, pinned: boolean) =>
    api.send('PUT', `${message(conversationId, messageId)}/pin`, { pinned }),

  setFilePinned: (api: ApiClient, conversationId: string, attachmentId: string, pinned: boolean) =>
    api.send('PUT', `${conversation(conversationId)}/files/${encodeURIComponent(attachmentId)}/pin`, { pinned }),
};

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
