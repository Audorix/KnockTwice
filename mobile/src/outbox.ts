import type { ConversationEntryResponse } from '@contracts';
import { ApiError, type ApiClient } from './api/client';
import { knockTwice } from './api/knockTwice';
import { isRetryable, type LocalStore, type OutboxMessage } from './localStore';

/**
 * Sends the messages kept in the local store: right away, and again (with the same client message
 * id) when the app starts, comes back to the foreground or reconnects. A message leaves the store
 * once the server has it.
 */
export class Outbox {
  private readonly sending = new Set<string>();
  private readonly deliveredListeners = new Set<(conversationId: string, entry: ConversationEntryResponse) => void>();

  constructor(
    private readonly store: LocalStore,
    private readonly api: ApiClient,
  ) {}

  onDelivered(listener: (conversationId: string, entry: ConversationEntryResponse) => void): () => void {
    this.deliveredListeners.add(listener);
    return () => this.deliveredListeners.delete(listener);
  }

  /** Keeps the message, then sends it. */
  send(conversationId: string, message: Omit<OutboxMessage, 'failed' | 'permanent' | 'errorCode'>): Promise<void> {
    this.store.queue(conversationId, { ...message, failed: false });
    return this.deliver(conversationId, message.clientMessageId);
  }

  /** Sends one kept message (again); does nothing while it is already on its way. */
  async deliver(conversationId: string, clientMessageId: string): Promise<void> {
    const message = this.store.outbox(conversationId).find((m) => m.clientMessageId === clientMessageId);
    if (!message || this.sending.has(clientMessageId)) return;
    this.sending.add(clientMessageId);
    this.store.update(conversationId, clientMessageId, { failed: false, permanent: false });
    try {
      const saved = await knockTwice.send(this.api, conversationId, message);
      this.store.remove(conversationId, [clientMessageId]);
      for (const listener of this.deliveredListeners) listener(conversationId, saved);
    } catch (error) {
      const permanent = !isRetryable(error);
      this.store.update(conversationId, clientMessageId, {
        failed: true,
        permanent,
        ...(permanent && error instanceof ApiError && error.code ? { errorCode: error.code } : {}),
      });
    } finally {
      this.sending.delete(clientMessageId);
    }
  }

  /**
   * Sends everything that failed for a reason that may have passed (the connection, the server),
   * and the drafts the server does not have yet (typed, cleared or sent while offline).
   */
  async flush(): Promise<void> {
    await Promise.all([
      ...this.store
        .allOutbox()
        .filter(({ message }) => !message.permanent)
        .map(({ conversationId, message }) => this.deliver(conversationId, message.clientMessageId)),
      ...Object.entries(this.store.drafts())
        .filter(([, draft]) => !draft.synced)
        .map(([scope]) => this.saveDraft(scope)),
    ]);
  }

  private async saveDraft(scope: string): Promise<void> {
    const draft = this.store.draft(scope);
    if (!draft) return;
    const [conversationId, threadRootId] = scope.split('/') as [string, string | undefined];
    try {
      await knockTwice.saveDraft(this.api, conversationId, { body: draft.body, replyToId: draft.replyToId, threadRootId: threadRootId ?? null });
    } catch {
      return; // tried again at the next flush
    }
    // Only if nothing was typed meanwhile.
    const now = this.store.draft(scope);
    if (now && now.body === draft.body && now.replyToId === draft.replyToId) this.store.setDraft(scope, { body: draft.body, replyToId: draft.replyToId, synced: true });
  }
}
