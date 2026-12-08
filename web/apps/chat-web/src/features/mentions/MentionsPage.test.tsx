import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { MentionsPage } from './MentionsPage';

const ben = { id: 'u-ben', displayName: 'Ben', avatar: { initials: 'B' } };
const entry = (id: string, body: string, extra: Record<string, unknown> = {}) => ({
  id, sequence: 4, kind: 'message', actor: ben, subject: null, text: null, body, createdAtUtc: '2026-11-23T10:00:00Z', version: 1, ...extra,
});

describe('MentionsPage', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('lists mentions with their place and unread state, and loads older ones', async () => {
    mockFetch({
      'GET /api/v1/mentions': () =>
        json(200, {
          items: [
            { conversationId: 'c1', conversationType: 'channel', conversationTitle: 'general', entry: entry('m1', 'Ana, can you check?'), unread: true },
            { conversationId: 'c2', conversationType: 'direct', conversationTitle: null, entry: entry('m2', 'Thanks @Ana', { threadRootId: 'r1' }), unread: false },
          ],
          nextCursor: 's1:abc',
          hasMore: true,
        }),
      'GET /api/v1/mentions?before=s1%3Aabc': () =>
        json(200, { items: [{ conversationId: 'c3', conversationType: 'group', conversationTitle: 'Team', entry: entry('m3', 'Old one'), unread: false }], nextCursor: null, hasMore: false }),
    });
    const user = userEvent.setup();
    render(<MentionsPage />);

    expect(await screen.findByText('Ana, can you check?')).toBeInTheDocument();
    expect(screen.getByText('# general', { selector: '.cx-mention-place' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: '# general' })).toBeInTheDocument(); // the conversation filter
    expect(screen.getByText('mentioned you in a direct message')).toBeInTheDocument();
    expect(screen.getByText('· in a thread')).toBeInTheDocument();
    expect(screen.getAllByRole('img', { name: 'Unread' })).toHaveLength(1);
    // Redesign: one "Mark as read" per unread mention, and "Mark all as read" while any is unread.
    expect(screen.getAllByRole('button', { name: 'Mark as read' })).toHaveLength(1);
    expect(await screen.findByRole('button', { name: 'Mark all as read' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Load older mentions' }));
    expect(await screen.findByText('Old one')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Load older mentions' })).not.toBeInTheDocument();
  });

  it('lists unread conversations and marks one read (Phase 65)', async () => {
    window.history.replaceState(null, '', '/mentions?tab=unread');
    const reads: string[] = [];
    const summary = (id: string, title: string, unreadCount: number, extra: Record<string, unknown> = {}) => ({
      id, type: 'group', scope: 'personal', organizationId: null, organizationName: null, title, counterpart: null, myRole: 'member', muted: false,
      lastSequence: 9, lastReadSequence: 9 - unreadCount, unreadCount, lastActivityAtUtc: '2026-11-23T10:00:00Z',
      lastMessage: { id: `${id}-last`, author: ben, excerpt: `Latest in ${title}`, deleted: false, createdAtUtc: '2026-11-23T10:00:00Z' }, ...extra,
    });
    let unread = [summary('c1', 'Team', 3), summary('c2', 'Read already', 0), summary('w1', 'Visitor', 2, { type: 'website' })];
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations': () => json(200, unread),
      'POST /api/v1/conversations/c1/read': (init) => {
        reads.push(String(init?.body));
        unread = unread.map((c) => (c.id === 'c1' ? { ...c, unreadCount: 0 } : c));
        return json(200, { lastReadSequence: 9, unreadCount: 0 });
      },
    });
    const user = userEvent.setup();
    render(<MentionsPage />);

    expect(await screen.findByText('Latest in Team')).toBeInTheDocument();
    expect(screen.getByLabelText('3 unread messages')).toBeInTheDocument();
    // Already read, and website chats (the support page's), are left out.
    expect(screen.queryByText('Latest in Read already')).not.toBeInTheDocument();
    expect(screen.queryByText('Latest in Visitor')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Mark as read' }));
    expect(await screen.findByText('No unread conversations.')).toBeInTheDocument();
    expect(reads).toEqual(['{"sequence":9}']);
    window.history.replaceState(null, '', '/');
  });

  it('lists what needs your reply and marks one done (Phase 65)', async () => {
    window.history.replaceState(null, '', '/mentions?tab=replies');
    const done: string[] = [];
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/activity/needs-reply': () =>
        json(200, [
          { conversationId: 'd1', conversationType: 'direct', conversationTitle: null, entry: entry('m1', 'Got a minute?'), reason: 'direct', waiting: 2 },
          { conversationId: 'g1', conversationType: 'channel', conversationTitle: 'ops', entry: entry('m2', 'I do', { sequence: 7 }), reason: 'reply', waiting: 1 },
        ]),
      'PUT /api/v1/conversations/g1/reply-done': (init) => {
        done.push(String(init?.body));
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<MentionsPage />);

    expect(await screen.findByText('Got a minute?')).toBeInTheDocument();
    expect(screen.getByText('wrote to you')).toBeInTheDocument();
    expect(screen.getByText('· 2 messages')).toBeInTheDocument();
    expect(screen.getByText('replied to you in')).toBeInTheDocument();
    expect(screen.getByText('# ops', { selector: '.cx-mention-place' })).toBeInTheDocument();

    await user.click(screen.getAllByRole('button', { name: 'Done, no reply needed' })[1]!);
    expect(await screen.findByText('Got a minute?')).toBeInTheDocument();
    expect(screen.queryByText('I do')).not.toBeInTheDocument();
    expect(done).toEqual(['{"sequence":7}']);
    window.history.replaceState(null, '', '/');
  });

  it('lists saved messages in the second tab and removes one (Phase 18)', async () => {
    window.history.replaceState(null, '', '/mentions?tab=saved');
    const calls: string[] = [];
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/saved': () =>
        json(200, {
          items: [{ conversationId: 'c1', conversationType: 'group', conversationTitle: 'Team', entry: entry('m7', 'Remember the deadline'), savedAtUtc: '2026-11-23T11:00:00Z' }],
          nextCursor: null,
          hasMore: false,
        }),
      'PUT /api/v1/conversations/c1/messages/m7/saved': (init) => {
        calls.push(String(init?.body));
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<MentionsPage />);

    expect(await screen.findByRole('heading', { name: 'Saved messages' })).toBeInTheDocument();
    expect(await screen.findByText('Remember the deadline')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /^Saved messages/ })).toHaveAttribute('aria-current', 'page');
    await user.click(screen.getByRole('button', { name: 'Remove from saved' }));
    expect(calls).toEqual(['{"saved":false}']);
    expect(await screen.findByText(/not saved any messages/)).toBeInTheDocument();
    window.history.replaceState(null, '', '/');
  });
});
