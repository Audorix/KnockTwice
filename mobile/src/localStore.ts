import { File, Paths } from 'expo-file-system';
import { ApiError } from './api/client';

/**
 * What a person has typed or sent but the server has not stored yet, kept on the device so
 * closing the app or losing the connection does not lose it (the web app's Phase 64, for the app).
 *
 * - Drafts: the composer text per conversation and thread, written on every change. The server
 *   keeps drafts too (Phase 20); the local copy covers the time it could not be reached.
 * - Outbox: messages sent but not confirmed. They are sent again with the same client message id,
 *   so the server stores each one once.
 *
 * One file per server and account; signing out deletes it.
 */
export interface StoredDraft {
  body: string;
  /** Kept from a draft written on the web, which can answer a message; the app does not set one. */
  replyToId: string | null;
  /** When it was typed (ms since epoch). */
  savedAt: number;
  /** True once the server has the same draft. */
  synced: boolean;
}

export interface OutboxMessage {
  clientMessageId: string;
  body: string;
  attachmentIds: string[];
  threadRootId: string | null;
  alsoInConversation: boolean;
  /** The last try failed; with `permanent`, the server refused it and it is not sent again on its own. */
  failed: boolean;
  permanent?: boolean;
  /** The server's error code for a refused message. */
  errorCode?: string;
}

interface Data {
  drafts: Record<string, StoredDraft>;
  outbox: Record<string, OutboxMessage[]>;
}

/** Where the data is kept: a file on the device, or memory in tests. */
export interface Backing {
  read(): string | null;
  write(text: string | null): void;
}

/** A draft's key: the conversation, or the conversation and the thread. */
export const draftScope = (conversationId: string, threadRootId?: string | null) =>
  threadRootId ? `${conversationId}/${threadRootId}` : conversationId;

export class LocalStore {
  private data: Data;
  private readonly listeners = new Set<() => void>();

  constructor(private readonly backing: Backing) {
    this.data = parse(backing.read());
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  draft(scope: string): StoredDraft | null {
    return this.data.drafts[scope] ?? null;
  }

  /** Every draft with text, by scope (for the conversation list). */
  drafts(): Readonly<Record<string, StoredDraft>> {
    return this.data.drafts;
  }

  /**
   * Saves the draft. The time changes only when the text does. An empty draft is removed once the
   * server knows; until then it is kept empty, so the server's older text does not come back
   * (cleared or sent while offline).
   */
  setDraft(scope: string, draft: { body: string; replyToId?: string | null; synced?: boolean }, now: number = Date.now()): void {
    const current = this.data.drafts[scope];
    const replyToId = draft.replyToId ?? null;
    const drafts = { ...this.data.drafts };
    if (!draft.body.trim() && !replyToId && (draft.synced || !current)) {
      if (!current) return;
      delete drafts[scope];
    } else {
      const same = !!current && current.body === draft.body && current.replyToId === replyToId;
      const next: StoredDraft = {
        body: draft.body,
        replyToId,
        savedAt: same ? current.savedAt : now,
        synced: draft.synced ?? (same ? current.synced : false),
      };
      if (same && current.synced === next.synced) return;
      drafts[scope] = next;
    }
    this.save({ ...this.data, drafts });
  }

  outbox(conversationId: string): readonly OutboxMessage[] {
    return this.data.outbox[conversationId] ?? [];
  }

  /** Everything still to send, in every conversation. */
  allOutbox(): { conversationId: string; message: OutboxMessage }[] {
    return Object.entries(this.data.outbox).flatMap(([conversationId, list]) => list.map((message) => ({ conversationId, message })));
  }

  queue(conversationId: string, message: OutboxMessage): void {
    const list = this.outbox(conversationId).filter((m) => m.clientMessageId !== message.clientMessageId);
    this.setOutbox(conversationId, [...list, message]);
  }

  update(conversationId: string, clientMessageId: string, change: Partial<OutboxMessage>): void {
    const list = this.outbox(conversationId);
    if (!list.some((m) => m.clientMessageId === clientMessageId)) return;
    this.setOutbox(conversationId, list.map((m) => (m.clientMessageId === clientMessageId ? { ...m, ...change } : m)));
  }

  remove(conversationId: string, clientMessageIds: readonly string[]): void {
    const list = this.outbox(conversationId);
    const next = list.filter((m) => !clientMessageIds.includes(m.clientMessageId));
    if (next.length !== list.length) this.setOutbox(conversationId, next);
  }

  /** Signing out: nothing typed or unsent stays on the device. */
  clear(): void {
    this.data = { drafts: {}, outbox: {} };
    this.backing.write(null);
    this.notify();
  }

  private setOutbox(conversationId: string, list: OutboxMessage[]): void {
    const outbox = { ...this.data.outbox };
    if (list.length > 0) outbox[conversationId] = list;
    else delete outbox[conversationId];
    this.save({ ...this.data, outbox });
  }

  private save(data: Data): void {
    this.data = data;
    const empty = Object.keys(data.drafts).length === 0 && Object.keys(data.outbox).length === 0;
    try {
      this.backing.write(empty ? null : JSON.stringify(data));
    } catch {
      // Storage full or unavailable: the app still works, only without the safety copy.
    }
    this.notify();
  }

  private notify(): void {
    for (const listener of this.listeners) listener();
  }
}

function parse(text: string | null): Data {
  try {
    const data = text ? (JSON.parse(text) as Partial<Data>) : null;
    return {
      drafts: data?.drafts && typeof data.drafts === 'object' ? data.drafts : {},
      outbox: data?.outbox && typeof data.outbox === 'object' ? data.outbox : {},
    };
  } catch {
    return { drafts: {}, outbox: {} };
  }
}

/** A JSON file in the app's documents folder (removed by the system only with the app's data). */
export function fileBacking(name: string): Backing {
  const file = new File(Paths.document, name);
  return {
    read: () => {
      try {
        return file.exists ? file.textSync() : null;
      } catch {
        return null;
      }
    },
    write: (text) => {
      if (text === null) {
        if (file.exists) file.delete();
        return;
      }
      if (!file.exists) file.create();
      file.writeSync(text);
    },
  };
}

/** The file for one account on one server (the server address is hashed into the name). */
export function storeFileName(server: string, userId: string): string {
  let hash = 5381;
  for (const char of `${server}|${userId}`) hash = ((hash * 33) ^ char.charCodeAt(0)) >>> 0;
  return `local-${hash.toString(16)}.json`;
}

/**
 * A failure worth sending again later: no connection, a timeout or a server error. The server
 * refusing the message (validation, permissions, a closed conversation) is final.
 */
export function isRetryable(error: unknown): boolean {
  if (!(error instanceof ApiError)) return true;
  if (error.kind !== 'http') return true;
  const status = error.status;
  return status === undefined || status === 408 || status === 429 || status >= 500;
}
