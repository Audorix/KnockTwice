import type {
  AuthConfigurationResponse,
  ConversationEntryResponse,
  ConversationHistoryResponse,
  ConversationSummaryResponse,
  CurrentUserResponse,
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
      `/api/v1/conversations/${encodeURIComponent(conversationId)}/history${before ? `?before=${encodeURIComponent(before)}` : ''}`,
    )) ?? { items: [], nextCursor: null, hasMore: false },

  /** The same client message id on every retry: the server stores the message once. */
  send: async (api: ApiClient, conversationId: string, clientMessageId: string, body: string) =>
    (await api.send<ConversationEntryResponse>('POST', `/api/v1/conversations/${encodeURIComponent(conversationId)}/messages`, {
      clientMessageId,
      body,
      replyToId: null,
      attachmentIds: [],
      threadRootId: null,
      alsoInConversation: false,
      mentionUserIds: [],
    }))!,

  markRead: (api: ApiClient, conversationId: string, sequence: number) =>
    api.send('POST', `/api/v1/conversations/${encodeURIComponent(conversationId)}/read`, { sequence }),
};
