import type { MessageContextResponse, SavedSearchRequest, SavedSearchResponse, SearchResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Search filters (Phase 14); empty values are left out of the request. */
export interface SearchFilters {
  conversationId?: string;
  senderId?: string;
  /** yyyy-mm-dd in the user's time zone: from the start of that day. */
  fromDate?: string;
  /** yyyy-mm-dd in the user's time zone: up to the end of that day. */
  toDate?: string;
  /** true: only messages with files; false: only messages without (the result tabs). */
  hasFiles?: boolean;
}

export type SearchOrder = 'newest' | 'oldest';

export async function searchMessages(
  query: string, filters: SearchFilters, cursor?: string | null, signal?: AbortSignal, order: SearchOrder = 'newest',
): Promise<SearchResponse> {
  const params = new URLSearchParams({ q: query });
  if (filters.conversationId) params.set('conversationId', filters.conversationId);
  if (filters.senderId) params.set('senderId', filters.senderId);
  if (filters.fromDate) params.set('from', new Date(`${filters.fromDate}T00:00:00`).toISOString());
  if (filters.toDate) params.set('to', new Date(`${filters.toDate}T23:59:59.999`).toISOString());
  if (filters.hasFiles !== undefined) params.set('hasFiles', String(filters.hasFiles));
  if (order === 'oldest') params.set('order', 'oldest');
  if (cursor) params.set('cursor', cursor);
  return (await getJson<SearchResponse>(`/api/v1/search?${params.toString()}`, signal ? { signal } : {})).body ?? { items: [], nextCursor: null };
}

/** A message with up to `size` entries before and after it (the context panel). */
export async function getMessageContext(conversationId: string, messageId: string, size = 3, signal?: AbortSignal): Promise<MessageContextResponse> {
  const path = `/api/v1/conversations/${encodeURIComponent(conversationId)}/messages/${encodeURIComponent(messageId)}/context?size=${size}`;
  return (await getJson<MessageContextResponse>(path, signal ? { signal } : {})).body!;
}

/** The same word rules as the server: lower case, accents removed. */
export function normalizeWord(word: string): string {
  return word.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
}

/** The words of a query, as the server matches them (each one as a prefix). */
export function queryTerms(query: string): string[] {
  return [...new Set((query.match(/[\p{L}\p{N}]+/gu) ?? []).map(normalizeWord))];
}

/** Splits text into parts, marking the words that start with one of the terms. */
export function highlight(text: string, terms: string[]): { text: string; match: boolean }[] {
  if (terms.length === 0) return [{ text, match: false }];
  const parts: { text: string; match: boolean }[] = [];
  let last = 0;
  for (const word of text.matchAll(/[\p{L}\p{N}]+/gu)) {
    const index = word.index ?? 0;
    const normalized = normalizeWord(word[0]);
    if (terms.some((term) => normalized.startsWith(term))) {
      if (index > last) parts.push({ text: text.slice(last, index), match: false });
      parts.push({ text: word[0], match: true });
      last = index + word[0].length;
    }
  }
  if (last < text.length) parts.push({ text: text.slice(last), match: false });
  return parts;
}

// ---- Phase 70: saved search filters ---------------------------------------------------------

export async function listSavedSearches(): Promise<SavedSearchResponse[]> {
  return (await getJson<SavedSearchResponse[]>('/api/v1/search/saved')).body ?? [];
}

export async function createSavedSearch(search: SavedSearchRequest): Promise<SavedSearchResponse> {
  return (await sendJson<SavedSearchResponse>('POST', '/api/v1/search/saved', search))!;
}

export async function updateSavedSearch(id: string, search: SavedSearchRequest): Promise<SavedSearchResponse> {
  return (await sendJson<SavedSearchResponse>('PUT', `/api/v1/search/saved/${encodeURIComponent(id)}`, search))!;
}

export async function deleteSavedSearch(id: string): Promise<void> {
  await sendJson<void>('DELETE', `/api/v1/search/saved/${encodeURIComponent(id)}`);
}
