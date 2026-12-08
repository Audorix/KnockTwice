import { renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { ApiError } from './api/httpClient';
import { clearLocalDrafts, isRetryable, readLocalDraft, readOutbox, useRetryId, writeLocalDraft, writeOutbox } from './localDrafts';

describe('Drafts and unsent messages in this browser (Phase 64)', () => {
  it('keeps a draft until it is emptied and remembers when the server has it', () => {
    writeLocalDraft('u.c1', { body: 'Hello', replyToId: 'm1' });
    expect(readLocalDraft('u.c1')).toMatchObject({ body: 'Hello', replyToId: 'm1', synced: false });
    writeLocalDraft('u.c1', { body: 'Hello', replyToId: 'm1', synced: true });
    writeLocalDraft('u.c1', { body: 'Hello', replyToId: 'm1' });
    expect(readLocalDraft('u.c1')?.synced).toBe(true);
    writeLocalDraft('u.c1', { body: 'Hello again', replyToId: 'm1' });
    expect(readLocalDraft('u.c1')?.synced).toBe(false);
    writeLocalDraft('u.c1', { body: '  ' });
    expect(readLocalDraft('u.c1')).toBeNull();
  });

  it('removes drafts and the outbox, and nothing else, on sign-out', () => {
    writeLocalDraft('u.c1', { body: 'Hello' });
    writeOutbox('u.c1', [{ clientMessageId: 'x' }]);
    localStorage.setItem('chatx.translation.targetLanguage', 'es');
    clearLocalDrafts();
    expect(readLocalDraft('u.c1')).toBeNull();
    expect(readOutbox('u.c1')).toEqual([]);
    expect(localStorage.getItem('chatx.translation.targetLanguage')).toBe('es');
  });

  it('sends again only after failures that may pass', () => {
    expect(isRetryable(new TypeError('Failed to fetch'))).toBe(true);
    expect(isRetryable(new ApiError('network'))).toBe(true);
    expect(isRetryable(new ApiError('http', { status: 503 }))).toBe(true);
    expect(isRetryable(new ApiError('http', { status: 429 }))).toBe(true);
    expect(isRetryable(new ApiError('http', { status: 422 }))).toBe(false);
    expect(isRetryable(new ApiError('http', { status: 403 }))).toBe(false);
  });

  it('reuses one client message id for the same message until it is sent', () => {
    let n = 0;
    const { result } = renderHook(() => useRetryId(() => `id-${++n}`));
    expect(result.current.idFor('a')).toBe('id-1');
    expect(result.current.idFor('a')).toBe('id-1');
    expect(result.current.idFor('b')).toBe('id-2');
    result.current.done();
    expect(result.current.idFor('b')).toBe('id-3');
  });
});
