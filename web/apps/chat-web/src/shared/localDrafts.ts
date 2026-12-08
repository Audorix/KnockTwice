import { useRef } from 'react';
import { ApiError } from './api/httpClient';

/**
 * Phase 64: what a person has typed or sent but the server has not stored yet, kept in this
 * browser so a reload, a closed tab or a lost connection does not lose it.
 *
 * - Drafts: the composer text per conversation, written on every change. Chats also keep their
 *   draft on the server (Phase 20); the local copy covers the time the server could not be reached.
 * - Outbox: messages sent but not confirmed. They are sent again with the same client message id,
 *   so the server stores each one once.
 *
 * Everything is removed when the person signs out in this browser.
 */
const DRAFT = 'chatx.draft.';
const OUTBOX = 'chatx.outbox.';

export interface LocalDraft {
  body: string;
  replyToId?: string | null;
  /** When it was typed (ms since epoch). */
  savedAt: number;
  /** True once the server has the same draft. */
  synced?: boolean;
}

function read<T>(key: string): T | null {
  try {
    const raw = localStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

function write(key: string, value: unknown): void {
  try {
    if (value === null) localStorage.removeItem(key);
    else localStorage.setItem(key, JSON.stringify(value));
  } catch {
    /* storage full or blocked: the composer still works, only without the safety copy */
  }
}

export function readLocalDraft(scope: string): LocalDraft | null {
  const draft = read<LocalDraft>(DRAFT + scope);
  return draft && typeof draft.body === 'string' && typeof draft.savedAt === 'number' ? draft : null;
}

/** Saves the draft; an empty one is removed. */
export function writeLocalDraft(scope: string, draft: { body: string; replyToId?: string | null; synced?: boolean }): void {
  if (!draft.body.trim() && !draft.replyToId) {
    write(DRAFT + scope, null);
    return;
  }
  const current = readLocalDraft(scope);
  const same = current && current.body === draft.body && (current.replyToId ?? null) === (draft.replyToId ?? null);
  write(DRAFT + scope, {
    body: draft.body,
    replyToId: draft.replyToId ?? null,
    savedAt: same ? current.savedAt : Date.now(),
    synced: draft.synced ?? (same ? current.synced === true : false),
  } satisfies LocalDraft);
}

export function readOutbox<T>(scope: string): T[] {
  const items = read<T[]>(OUTBOX + scope);
  return Array.isArray(items) ? items : [];
}

export function writeOutbox<T>(scope: string, items: readonly T[]): void {
  write(OUTBOX + scope, items.length > 0 ? items : null);
}

/** Signing out removes this browser's drafts and unsent messages. */
export function clearLocalDrafts(): void {
  try {
    for (let i = localStorage.length - 1; i >= 0; i--) {
      const key = localStorage.key(i);
      if (key && (key.startsWith(DRAFT) || key.startsWith(OUTBOX))) localStorage.removeItem(key);
    }
  } catch {
    /* nothing stored */
  }
}

/**
 * A failure worth sending again later: no connection, a timeout or a server error. The server
 * refusing the message (validation, permissions, a closed conversation) is final.
 */
export function isRetryable(error: unknown): boolean {
  if (!(error instanceof ApiError)) return true;
  const status = error.status;
  return status === undefined || status === 408 || status === 429 || status >= 500;
}

/**
 * One client message id per message: sending the same text and files again after a failure reuses
 * the id, so a request that reached the server before the connection dropped is not stored twice.
 */
export function useRetryId(newId: () => string = () => crypto.randomUUID()) {
  const current = useRef<{ key: string; id: string } | null>(null);
  return {
    idFor(key: string): string {
      if (current.current?.key !== key) current.current = { key, id: newId() };
      return current.current.id;
    },
    done(): void {
      current.current = null;
    },
  };
}
