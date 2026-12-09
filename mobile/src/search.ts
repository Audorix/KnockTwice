import type { ConversationEntryResponse, ConversationSummaryResponse } from '@contracts';

/** The same word rules as the server: lower case, accents removed. */
export function normalizeWord(word: string): string {
  return word.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
}

/** The words of a query, as the server matches them (each one as the start of a word). */
export function queryTerms(query: string): string[] {
  return [...new Set((query.match(/[\p{L}\p{N}]+/gu) ?? []).map(normalizeWord))];
}

/** The server searches once the query has two characters. */
export const searchable = (query: string) => query.trim().length >= 2;

/** Splits text into parts, marking the words that start with one of the terms. */
export function highlight(text: string, terms: readonly string[]): { text: string; match: boolean }[] {
  if (terms.length === 0) return [{ text, match: false }];
  const parts: { text: string; match: boolean }[] = [];
  let last = 0;
  for (const word of text.matchAll(/[\p{L}\p{N}]+/gu)) {
    const index = word.index ?? 0;
    if (terms.some((term) => normalizeWord(word[0]).startsWith(term))) {
      if (index > last) parts.push({ text: text.slice(last, index), match: false });
      parts.push({ text: word[0], match: true });
      last = index + word[0].length;
    }
  }
  if (last < text.length) parts.push({ text: text.slice(last), match: false });
  return parts;
}

/**
 * A short piece of a long message around its first match, on one line, so the match shows in a
 * result row.
 */
export function excerpt(text: string, terms: readonly string[], room = 120): string {
  const line = text.replace(/\s+/g, ' ').trim();
  if (line.length <= room) return line;
  const first = highlight(line, terms).reduce<{ at: number; found: number }>(
    (state, part) => (state.found < 0 && part.match ? { at: state.at, found: state.at } : { at: state.at + part.text.length, found: state.found }),
    { at: 0, found: -1 },
  ).found;
  const start = first > room / 3 ? first - Math.floor(room / 3) : 0;
  const piece = line.slice(start, start + room);
  return `${start > 0 ? '…' : ''}${piece}${start + room < line.length ? '…' : ''}`;
}

/** Where a message opens: its thread when it was kept out of the conversation, otherwise the conversation at the message. */
export function messageTarget(conversationId: string, entry: Pick<ConversationEntryResponse, 'id' | 'threadRootId' | 'shownInConversation'>) {
  return entry.threadRootId && !entry.shownInConversation
    ? { pathname: '/conversations/[id]/thread/[messageId]' as const, params: { id: conversationId, messageId: entry.threadRootId } }
    : { pathname: '/conversations/[id]' as const, params: { id: conversationId, messageId: entry.id } };
}

/** A conversation's name as lists show it: the other person in a direct chat, "# name" for a channel. */
export function conversationName(c: Pick<ConversationSummaryResponse, 'type' | 'title' | 'counterpart'>): string {
  if (c.type === 'direct') return c.counterpart?.displayName ?? c.title;
  return c.type === 'channel' ? `# ${c.title}` : c.title;
}
