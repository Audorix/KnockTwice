import type { ConversationSummaryResponse } from '@contracts';
import type { DraftResponse } from './api/knockTwice';
import type { LocalStore } from './localStore';

/**
 * The chat list, pinned first and then most recent: without channels archived for everyone and
 * without the person's own archive, or (Phase 77) only that archive.
 */
export const chatList = (all: readonly ConversationSummaryResponse[], archive: boolean) =>
  all
    .filter((c) => (archive ? c.personallyArchived : !c.personallyArchived && !c.archivedAtUtc))
    .sort((a, b) => (b.pinned ? 1 : 0) - (a.pinned ? 1 : 0) || b.lastActivityAtUtc.localeCompare(a.lastActivityAtUtc));

/**
 * Conversations with unread messages, newest first. Website conversations belong to the support
 * page on the web and are left out, as in the web app's Activity.
 */
export const unreadConversations = (all: readonly ConversationSummaryResponse[]) =>
  all
    .filter((c) => c.unreadCount > 0 && c.type !== 'website' && !c.archivedAtUtc && !c.personallyArchived)
    .sort((a, b) => Date.parse(b.lastActivityAtUtc) - Date.parse(a.lastActivityAtUtc));

/**
 * The draft text to show for each conversation in the list: the device's own copy when the server
 * does not have it yet, otherwise the server's (which includes drafts typed on other devices).
 * Thread drafts are not shown.
 */
export function conversationDrafts(server: readonly DraftResponse[], store: Pick<LocalStore, 'drafts'> | null): Map<string, string> {
  const drafts = new Map<string, string>();
  for (const d of server) if (!d.threadRootId && d.body.trim()) drafts.set(d.conversationId, d.body);
  for (const [scope, local] of Object.entries(store?.drafts() ?? {})) {
    if (scope.includes('/')) continue;
    const saved = server.find((d) => d.conversationId === scope && !d.threadRootId);
    const newer = !saved || (!local.synced && local.savedAt > Date.parse(saved.updatedAtUtc));
    if (!newer) continue;
    if (local.body.trim()) drafts.set(scope, local.body);
    else drafts.delete(scope);
  }
  return drafts;
}
