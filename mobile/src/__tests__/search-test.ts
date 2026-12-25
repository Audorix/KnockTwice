import type { ConversationSummaryResponse } from '@contracts';
import { chatList, conversationDrafts, unreadConversations } from '../activity';
import { ApiClient } from '../api/client';
import { knockTwice } from '../api/knockTwice';
import { conversationName, excerpt, highlight, messageTarget, queryTerms, searchable } from '../search';

describe('search helpers', () => {
  it('matches words by their start, ignoring accents and capitals', () => {
    expect(queryTerms('Café  INFORME café')).toEqual(['cafe', 'informe']);
    expect(highlight('El café del informe final', ['cafe', 'inf'])).toEqual([
      { text: 'El ', match: false },
      { text: 'café', match: true },
      { text: ' del ', match: false },
      { text: 'informe', match: true },
      { text: ' final', match: false },
    ]);
    expect(searchable(' a ')).toBe(false);
    expect(searchable('ab')).toBe(true);
  });

  it('cuts a long message around its first match', () => {
    const text = `${'word '.repeat(60)}budget ${'more '.repeat(40)}`;
    const piece = excerpt(text, ['budget'], 60);
    expect(piece.startsWith('…')).toBe(true);
    expect(piece.endsWith('…')).toBe(true);
    expect(piece).toContain('budget');
    expect(excerpt('short\n\ntext', [])).toBe('short text');
  });

  it('opens a thread reply kept out of the conversation in its thread', () => {
    expect(messageTarget('c1', { id: 'm2', threadRootId: 'm1', shownInConversation: false })).toEqual({
      pathname: '/conversations/[id]/thread/[messageId]',
      params: { id: 'c1', messageId: 'm1' },
    });
    expect(messageTarget('c1', { id: 'm2', threadRootId: 'm1', shownInConversation: true }).params).toEqual({ id: 'c1', messageId: 'm2' });
    expect(messageTarget('c1', { id: 'm3', threadRootId: null }).pathname).toBe('/conversations/[id]');
  });

  it('names conversations as the lists do', () => {
    expect(conversationName({ type: 'channel', title: 'news', counterpart: null })).toBe('# news');
    expect(conversationName({ type: 'direct', title: 'x', counterpart: { id: 'u', displayName: 'Ana' } as never })).toBe('Ana');
  });

  it('sends the query and the files filter', async () => {
    const urls: string[] = [];
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL) => {
      urls.push(String(url));
      return new Response(JSON.stringify({ items: [], nextCursor: null }), { status: 200, headers: { 'content-type': 'application/json' } });
    }) as unknown as typeof fetch);
    await knockTwice.search(api, 'café & co', { hasFiles: true, cursor: 'next 1' });
    expect(urls[0]).toBe('https://x/api/v1/search?q=caf%C3%A9%20%26%20co&hasFiles=true&cursor=next%201');
  });
});

describe('activity helpers', () => {
  const summary = (id: string, change: Partial<ConversationSummaryResponse>) =>
    ({ id, type: 'group', title: id, unreadCount: 0, lastActivityAtUtc: '2026-12-01T10:00:00Z', archivedAtUtc: null, ...change }) as ConversationSummaryResponse;

  it('lists unread conversations newest first, without website or archived ones', () => {
    const list = unreadConversations([
      summary('old', { unreadCount: 2, lastActivityAtUtc: '2026-12-01T09:00:00Z' }),
      summary('new', { unreadCount: 1, lastActivityAtUtc: '2026-12-01T11:00:00Z' }),
      summary('read', {}),
      summary('site', { unreadCount: 3, type: 'website' }),
      summary('gone', { unreadCount: 3, archivedAtUtc: '2026-12-01T00:00:00Z' }),
      summary('mine', { unreadCount: 3, personallyArchived: true }),
    ]);
    expect(list.map((c) => c.id)).toEqual(['new', 'old']);
  });

  it('keeps the personal archive out of the chat list, and lists it on its own', () => {
    const all = [
      summary('old', { lastActivityAtUtc: '2026-12-01T09:00:00Z' }),
      summary('new', { lastActivityAtUtc: '2026-12-01T11:00:00Z' }),
      summary('pin', { lastActivityAtUtc: '2026-11-01T11:00:00Z', pinned: true }),
      summary('closed', { archivedAtUtc: '2026-12-01T00:00:00Z' }),
      summary('mine', { personallyArchived: true }),
      summary('both', { personallyArchived: true, archivedAtUtc: '2026-12-01T00:00:00Z', lastActivityAtUtc: '2026-11-01T11:00:00Z' }),
    ];
    expect(chatList(all, false).map((c) => c.id)).toEqual(['pin', 'new', 'old']);
    expect(chatList(all, true).map((c) => c.id)).toEqual(['mine', 'both']);
  });

  it('shows the newer of the server and device drafts, without thread drafts', () => {
    const server = [
      { conversationId: 'c1', threadRootId: null, body: 'from the web', replyToId: null, updatedAtUtc: '2026-12-01T10:00:00Z' },
      { conversationId: 'c2', threadRootId: null, body: 'old server text', replyToId: null, updatedAtUtc: '2026-12-01T10:00:00Z' },
      { conversationId: 'c3', threadRootId: 'm1', body: 'thread', replyToId: null, updatedAtUtc: '2026-12-01T10:00:00Z' },
    ];
    const later = Date.parse('2026-12-01T11:00:00Z');
    const local = {
      drafts: () => ({
        c1: { body: 'stale copy', replyToId: null, savedAt: later, synced: true },
        c2: { body: '', replyToId: 'm5', savedAt: later, synced: false },
        c4: { body: 'typed offline', replyToId: null, savedAt: later, synced: false },
        'c3/m1': { body: 'thread draft', replyToId: null, savedAt: later, synced: false },
      }),
    };
    expect([...conversationDrafts(server, local)]).toEqual([
      ['c1', 'from the web'],
      ['c4', 'typed offline'],
    ]);
  });
});
