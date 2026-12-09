import type { ConversationSummaryResponse, ReactionResponse } from '@contracts';

/** The emoji offered first; any other emoji someone used can be added from its chip. */
export const quickEmoji = ['👍', '❤️', '😂', '😮', '😢', '🎉'] as const;

/** Who may pin for everyone, as on the web: both people in a direct chat, owners and administrators elsewhere. */
export function canPinIn(conversation: Pick<ConversationSummaryResponse, 'type' | 'myRole'> | null | undefined): boolean {
  if (!conversation || conversation.type === 'website') return false;
  if (conversation.type === 'direct') return true;
  return conversation.myRole === 'owner' || conversation.myRole === 'administrator';
}

export const hasReacted = (reactions: readonly ReactionResponse[] | null | undefined, emoji: string, userId: string | undefined) =>
  !!userId && !!reactions?.some((r) => r.emoji === emoji && r.userIds.includes(userId));

/** Puts a message's new reactions (from a reaction call or a realtime event) on its entry. */
export function withReactions<T extends { id: string; reactions?: ReactionResponse[] | null }>(entries: readonly T[], messageId: string, reactions: ReactionResponse[]): T[] {
  return entries.map((e) => (e.id === messageId ? { ...e, reactions } : e));
}
