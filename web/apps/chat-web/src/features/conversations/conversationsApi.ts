import type {
  AwaitingReplyItemResponse,
  ConversationDetailResponse,
  ConversationEntryResponse,
  ConversationHistoryResponse,
  ConversationExportResponse,
  ConversationExportsResponse,
  CreateExportRequest,
  DeletedMessagesResponse,
  ConversationListPageResponse,
  ConversationReadResponse,
  ConversationSummaryResponse,
  MentionPageResponse,
  NotificationLevel,
  ParticipantRole,
  PinnedFileResponse,
  PinnedMessageResponse,
  SavedPageResponse,
  SharedFilesResponse,
  ReactionResponse,
  TranslationAvailability,
  ThreadResponse,
} from '../../shared/api/contracts';
import { apiUrl, getJson, sendJson } from '../../shared/api/httpClient';

/** Typed calls to /api/v1/conversations. */

const base = (conversationId: string) => `/api/v1/conversations/${encodeURIComponent(conversationId)}`;

export async function listConversations(): Promise<ConversationSummaryResponse[]> {
  return (await getJson<ConversationSummaryResponse[]>('/api/v1/conversations')).body ?? [];
}

/** One page of the conversation list, most recent activity first (Phase 22), or of your own archive (Phase 77). */
export async function listConversationPage(after?: string | null, limit = 50, archived = false): Promise<ConversationListPageResponse> {
  const query = new URLSearchParams({ limit: String(limit) });
  if (archived) query.set('archived', 'true');
  if (after) query.set('after', after);
  return (await getJson<ConversationListPageResponse>(`/api/v1/conversations/page?${query.toString()}`)).body ?? { items: [], nextCursor: null, hasMore: false };
}

/** Redesign 2026-11: pins or unpins a conversation at the top of your own list. */
export async function setConversationPinned(conversationId: string, pinned: boolean): Promise<ConversationSummaryResponse> {
  return (await sendJson<ConversationSummaryResponse>('PUT', `${base(conversationId)}/pinned`, { pinned }))!;
}

/** Redesign 2026-11: files shared in a conversation, newest first; Phase 68: only media or only other files. */
export async function listSharedFiles(conversationId: string, before?: string | null, kind: 'all' | 'media' | 'files' = 'all'): Promise<SharedFilesResponse> {
  const params = new URLSearchParams();
  if (kind !== 'all') params.set('kind', kind);
  if (before) params.set('before', before);
  const query = params.size > 0 ? `?${params.toString()}` : '';
  return (await getJson<SharedFilesResponse>(`${base(conversationId)}/files${query}`)).body ?? { items: [], nextCursor: null, hasMore: false };
}

/** Opens (or creates) the direct conversation; pass organizationId for an organization conversation. */
export async function openDirect(userId: string, organizationId?: string): Promise<ConversationSummaryResponse> {
  return (await sendJson<ConversationSummaryResponse>('POST', '/api/v1/conversations/direct', { userId, organizationId: organizationId ?? null }))!;
}

export async function createGroup(title: string, userIds: string[], organizationId?: string): Promise<ConversationSummaryResponse> {
  return (await sendJson<ConversationSummaryResponse>('POST', '/api/v1/conversations/groups', { title, userIds, organizationId: organizationId ?? null }))!;
}

export async function getConversation(conversationId: string): Promise<ConversationDetailResponse> {
  return (await getJson<ConversationDetailResponse>(base(conversationId))).body!;
}

export async function getHistory(conversationId: string, before?: string): Promise<ConversationHistoryResponse> {
  const query = before ? `?before=${encodeURIComponent(before)}` : '';
  return (await getJson<ConversationHistoryResponse>(`${base(conversationId)}/history${query}`)).body!;
}

export async function updateConversation(conversationId: string, changes: { title?: string; description?: string }): Promise<ConversationDetailResponse> {
  return (await sendJson<ConversationDetailResponse>('PUT', base(conversationId), changes))!;
}

export async function markRead(conversationId: string, sequence: number): Promise<ConversationReadResponse> {
  return (await sendJson<ConversationReadResponse>('POST', `${base(conversationId)}/read`, { sequence }))!;
}

export const setMuted = (conversationId: string, muted: boolean) => sendJson('PUT', `${base(conversationId)}/settings`, { muted });

/** Phase 77: puts a conversation in your own archive, or takes it out. Nobody else sees it. */
export async function setPersonallyArchived(conversationId: string, archived: boolean): Promise<ConversationSummaryResponse> {
  return (await sendJson<ConversationSummaryResponse>('PUT', `${base(conversationId)}/archived`, { archived }))!;
}

/** Phase 17: all messages, only mentions, or nothing. */
export const setNotificationLevel = (conversationId: string, notificationLevel: NotificationLevel) =>
  sendJson('PUT', `${base(conversationId)}/settings`, { notificationLevel });

export async function listMentions(before?: string): Promise<MentionPageResponse> {
  const query = before ? `?before=${encodeURIComponent(before)}` : '';
  return (await getJson<MentionPageResponse>(`/api/v1/mentions${query}`)).body!;
}

// ---- Reconnect catch-up (Phase 22) ----

export interface ChangeSetResponse {
  /** Too much changed or the cursor is too old: reload, then continue from `cursor`. */
  reset: boolean;
  cursor: string;
  conversationIds: string[];
  entries: { conversationId: string; entry: ConversationEntryResponse }[];
}

export async function getChangeCursor(): Promise<string> {
  return (await getJson<{ cursor: string }>('/api/v1/changes/cursor')).body!.cursor;
}

export async function getChanges(since: string): Promise<ChangeSetResponse> {
  return (await getJson<ChangeSetResponse>(`/api/v1/changes?since=${encodeURIComponent(since)}`)).body!;
}

// ---- Message tools (Phase 18) ----

export async function listPins(conversationId: string): Promise<PinnedMessageResponse[]> {
  return (await getJson<PinnedMessageResponse[]>(`${base(conversationId)}/pins`)).body ?? [];
}

export const setPinned = (conversationId: string, messageId: string, pinned: boolean) =>
  sendJson('PUT', `${messageUrl(conversationId, messageId)}/pin`, { pinned });

/** Phase 71: files pinned in the conversation. */
export async function listFilePins(conversationId: string): Promise<PinnedFileResponse[]> {
  return (await getJson<PinnedFileResponse[]>(`${base(conversationId)}/pins/files`)).body ?? [];
}

export const setFilePinned = (conversationId: string, attachmentId: string, pinned: boolean) =>
  sendJson('PUT', `${base(conversationId)}/files/${attachmentId}/pin`, { pinned });

export const setSaved = (conversationId: string, messageId: string, saved: boolean) =>
  sendJson('PUT', `${messageUrl(conversationId, messageId)}/saved`, { saved });

export async function forwardMessage(
  conversationId: string,
  messageId: string,
  forward: { targetConversationId: string; clientMessageId: string; comment?: string },
): Promise<ConversationEntryResponse> {
  return (await sendJson<ConversationEntryResponse>('POST', `${messageUrl(conversationId, messageId)}/forward`, { ...forward, comment: forward.comment ?? null }))!;
}

export async function listSaved(before?: string): Promise<SavedPageResponse> {
  const query = before ? `?before=${encodeURIComponent(before)}` : '';
  return (await getJson<SavedPageResponse>(`/api/v1/saved${query}`)).body!;
}

/** Phase 65: Activity, "Needs my reply". */
export async function listNeedsReply(): Promise<AwaitingReplyItemResponse[]> {
  return (await getJson<AwaitingReplyItemResponse[]>('/api/v1/activity/needs-reply')).body ?? [];
}

/** Phase 65: marks what you were sent, up to the sequence, as answered without a reply. */
export async function markReplyDone(conversationId: string, sequence: number): Promise<void> {
  await sendJson('PUT', `${base(conversationId)}/reply-done`, { sequence });
}

export async function countUnreadMentions(): Promise<number> {
  return (await getJson<{ unread: number }>('/api/v1/mentions/unread')).body?.unread ?? 0;
}

export const addParticipants = (conversationId: string, userIds: string[]) => sendJson('POST', `${base(conversationId)}/participants`, { userIds });

export const removeParticipant = (conversationId: string, userId: string) =>
  sendJson('DELETE', `${base(conversationId)}/participants/${encodeURIComponent(userId)}`);

export const changeParticipantRole = (conversationId: string, userId: string, role: ParticipantRole) =>
  sendJson('PUT', `${base(conversationId)}/participants/${encodeURIComponent(userId)}`, { role });

export const leaveConversation = (conversationId: string) => sendJson('POST', `${base(conversationId)}/leave`);

/** Sends a message. Retrying with the same clientMessageId is safe: the server returns the original. */
export async function sendMessage(
  conversationId: string,
  message: {
    clientMessageId: string;
    body: string;
    replyToId?: string | null;
    attachmentIds?: string[];
    threadRootId?: string | null;
    alsoInConversation?: boolean;
    mentionUserIds?: string[];
    documents?: { provider: string; driveId: string; itemId: string }[];
    /** Phase 90: what the agent wrote, when the body is its translation. */
    originalBody?: string;
    translatedTo?: string;
  },
): Promise<ConversationEntryResponse> {
  return (await sendJson<ConversationEntryResponse>('POST', `${base(conversationId)}/messages`, {
    ...message,
    replyToId: message.replyToId ?? null,
    attachmentIds: message.attachmentIds ?? [],
    threadRootId: message.threadRootId ?? null,
    alsoInConversation: message.alsoInConversation ?? false,
    mentionUserIds: message.mentionUserIds ?? [],
  }))!;
}

const messageUrl = (conversationId: string, messageId: string) => `${base(conversationId)}/messages/${encodeURIComponent(messageId)}`;

/** Phase 88: whether messages here can be translated, and who would receive their text. */
export async function getTranslationAvailability(conversationId: string): Promise<TranslationAvailability> {
  return (await getJson<TranslationAvailability>(`${base(conversationId)}/translation`)).body!;
}

/** Phase 89: for the caller only, on all their devices. */
export async function setAutomaticTranslation(conversationId: string, automatic: boolean): Promise<TranslationAvailability> {
  return (await sendJson<TranslationAvailability>('PUT', `${base(conversationId)}/translation`, { automatic }))!;
}

/** Phase 90, support cases: the customer's language, a reply before it is sent, and what agents wrote. */
export async function recognizeCustomerLanguage(conversationId: string): Promise<string | null> {
  return (await sendJson<{ customerLanguage: string | null }>('POST', `${base(conversationId)}/customer-language/recognize`))!.customerLanguage;
}

export async function setCustomerLanguage(conversationId: string, language: string): Promise<string | null> {
  return (await sendJson<{ customerLanguage: string | null }>('PUT', `${base(conversationId)}/customer-language`, { language }))!.customerLanguage;
}

export async function translateText(conversationId: string, text: string, targetLanguage: string): Promise<string> {
  return (await sendJson<{ translation: string }>('POST', `${base(conversationId)}/translate-text`, { text, targetLanguage }))!.translation;
}

export async function getOriginalReplies(conversationId: string): Promise<{ messageId: string; text: string }[]> {
  return (await getJson<{ messageId: string; text: string }[]>(`${base(conversationId)}/originals`)).body!;
}

export async function translateMessage(conversationId: string, messageId: string, targetLanguage: string): Promise<{ translation: string; targetLanguage: string }> {
  return (await sendJson<{ translation: string; targetLanguage: string }>('POST', `${messageUrl(conversationId, messageId)}/translate`, { targetLanguage }))!;
}

/** Phase 16: adds or removes the caller's reaction; returns the message's reactions. */
export async function setReaction(conversationId: string, messageId: string, emoji: string, reacted: boolean): Promise<ReactionResponse[]> {
  return (await sendJson<ReactionResponse[]>('PUT', `${messageUrl(conversationId, messageId)}/reactions`, { emoji, reacted })) ?? [];
}

export async function getThread(conversationId: string, messageId: string, before?: string): Promise<ThreadResponse> {
  const query = before ? `?before=${encodeURIComponent(before)}` : '';
  return (await getJson<ThreadResponse>(`${messageUrl(conversationId, messageId)}/thread${query}`)).body!;
}

export const markThreadRead = (conversationId: string, messageId: string, sequence: number) =>
  sendJson<{ unread: number }>('POST', `${messageUrl(conversationId, messageId)}/thread/read`, { sequence });

export const setThreadFollowing = (conversationId: string, messageId: string, following: boolean) =>
  sendJson('PUT', `${messageUrl(conversationId, messageId)}/thread/follow`, { following });

export async function editMessage(conversationId: string, messageId: string, body: string): Promise<ConversationEntryResponse> {
  return (await sendJson<ConversationEntryResponse>('PUT', `${base(conversationId)}/messages/${encodeURIComponent(messageId)}`, { body }))!;
}

export const deleteMessage = (conversationId: string, messageId: string) =>
  sendJson('DELETE', `${base(conversationId)}/messages/${encodeURIComponent(messageId)}`);

/** Phase 78: what you deleted here and can still restore, newest first. Nobody else sees it. */
export async function listDeletedMessages(conversationId: string): Promise<DeletedMessagesResponse> {
  return (await getJson<DeletedMessagesResponse>(`${base(conversationId)}/deleted-messages`)).body ?? { windowDays: 0, items: [] };
}

export async function restoreMessage(conversationId: string, messageId: string): Promise<ConversationEntryResponse> {
  return (await sendJson<ConversationEntryResponse>('POST', `${base(conversationId)}/messages/${encodeURIComponent(messageId)}/restore`))!;
}

/** Phase 84: saves a copy of a document your message links to, as a file for everyone in the conversation. */
export async function saveDocumentCopy(conversationId: string, messageId: string, index: number): Promise<ConversationEntryResponse> {
  return (await sendJson<ConversationEntryResponse>('POST', `${messageUrl(conversationId, messageId)}/documents/${index}/copy`, undefined, { timeoutMs: 600000 }))!;
}

/** Erases a deleted message before its restore window ends. */
export const eraseDeletedMessage = (conversationId: string, messageId: string) =>
  sendJson('DELETE', `${base(conversationId)}/deleted-messages/${encodeURIComponent(messageId)}`);

// ---- Exports (Phase 79) ----

const exportsPath = (conversationId: string) => `${base(conversationId)}/exports`;

export async function listExports(conversationId: string): Promise<ConversationExportsResponse> {
  return (await getJson<ConversationExportsResponse>(exportsPath(conversationId))).body!;
}

export const requestExport = (conversationId: string, request: CreateExportRequest) =>
  sendJson<ConversationExportResponse>('POST', exportsPath(conversationId), request);

export const deleteExport = (conversationId: string, exportId: string) => sendJson('DELETE', `${exportsPath(conversationId)}/${encodeURIComponent(exportId)}`);

/** The browser downloads it with the session cookie. */
export const exportUrl = (conversationId: string, exportId: string) => apiUrl(`${exportsPath(conversationId)}/${encodeURIComponent(exportId)}/content`);

/** ADR-023 delivery acknowledgement for this device. */
export const markDelivered = (conversationId: string, sequence: number) => sendJson('POST', `${base(conversationId)}/delivered`, { sequence });
