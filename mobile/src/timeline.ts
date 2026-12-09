import type { ConversationEntryResponse } from '@contracts';

/**
 * Adds or replaces an entry (by id, keeping the highest version: realtime events arrive at least
 * once and may overtake each other) and keeps the timeline in sequence order.
 */
export function upsertEntry(entries: readonly ConversationEntryResponse[], entry: ConversationEntryResponse): ConversationEntryResponse[] {
  const index = entries.findIndex((e) => e.id === entry.id);
  if (index >= 0) {
    if ((entries[index]!.version ?? 0) > (entry.version ?? 0)) return [...entries];
    const next = [...entries];
    next[index] = entry;
    return next;
  }
  return [...entries, entry].sort((a, b) => a.sequence - b.sequence);
}

/** Main-timeline messages and events; thread replies stay in their thread (shown on the web). */
export const inMainTimeline = (entry: ConversationEntryResponse) => !entry.threadRootId || entry.shownInConversation === true;

/** A random client message id (RFC 4122 version 4 layout). */
export function newClientMessageId(random: () => number = Math.random): string {
  const hex = (n: number) => Array.from({ length: n }, () => Math.floor(random() * 16).toString(16)).join('');
  return `${hex(8)}-${hex(4)}-4${hex(3)}-${((Math.floor(random() * 4) + 8).toString(16))}${hex(3)}-${hex(12)}`;
}

/**
 * Adds a live entry. A thread reply that was not known yet also counts on its first message, so
 * "1 reply" appears without reloading.
 */
export function receiveEntry(entries: readonly ConversationEntryResponse[], entry: ConversationEntryResponse): ConversationEntryResponse[] {
  const isNewReply = !!entry.threadRootId && !entries.some((e) => e.id === entry.id);
  const next = upsertEntry(entries, entry);
  if (!isNewReply) return next;
  return next.map((e) =>
    e.id === entry.threadRootId
      ? {
          ...e,
          thread: {
            replyCount: (e.thread?.replyCount ?? 0) + 1,
            lastReplyAtUtc: entry.createdAtUtc,
            following: e.thread?.following ?? null,
            unread: e.thread?.unread ?? null,
          },
        }
      : e,
  );
}
