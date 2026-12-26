import { act } from 'react';
import { afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import i18n, { initI18n } from '../i18n/i18n';
import { resetCsrfToken } from '../shared/api/httpClient';
import { setThemePreference } from '../shared/theme';
import { authConfig, json, mockFetch } from '../test/fetchRoutes';
import { FakeHub } from '../test/fakeHub';
import { AuthProvider } from '../features/auth/AuthContext';
import { RealtimeProvider } from '../features/realtime/RealtimeContext';
import { NotificationsProvider } from '../features/notifications/NotificationsContext';
import { AppShell } from './AppShell';

const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
const ben = { id: 'u-ben', displayName: 'Ben', avatar: { initials: 'B' } };
const me = (theme: string) => ({
  ...ana, email: 'ana@example.org', emailConfirmed: true, hasPassword: true, externalProviders: [], roles: [], permissions: [],
  preferences: { uiLanguage: 'en', theme, desktopNotifications: false, notificationPreviews: true },
});

const summary = (id: string, title: string, unread: number, muted = false, type = 'direct') => ({
  id, type, scope: 'personal', organizationId: null, organizationName: null, title, counterpart: type === 'direct' ? ben : null, myRole: 'member',
  muted, lastSequence: 5, lastReadSequence: 5 - unread, unreadCount: unread, lastActivityAtUtc: '2026-11-22T10:00:00Z',
});

const message = (conversationId: string, eventId: string, body: string) => ({
  version: 1, eventId, conversationId,
  entry: { id: `m-${eventId}`, sequence: 6, kind: 'message', actor: ben, subject: null, text: null, body, createdAtUtc: new Date().toISOString(), version: 1 },
});

describe('AppShell (signed in)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
    document.title = 'Knock Twice';
    window.history.replaceState(null, '', '/contacts');
  });

  afterEach(() => setThemePreference('system'));

  it('shows unread counts in the navigation and the tab title, notifies outside the open chat and applies the saved theme', async () => {
    const hub = new FakeHub();
    let requests: unknown[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me('dark')),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations': () => json(200, [summary('c1', 'Ben', 2), summary('c2', 'Noisy group', 7, true, 'group')]),
      'GET /api/v1/private-chats': () => json(200, []),
      'GET /api/v1/contacts': () => json(200, []),
      'GET /api/v1/contacts/requests': () => json(200, requests),
      'GET /api/v1/contacts/blocked': () => json(200, []),
      'POST /api/v1/conversations/c1/delivered': () => json(200, { lastDeliveredSequence: 6 }),
      'POST /api/v1/conversations/c2/delivered': () => json(200, { lastDeliveredSequence: 6 }),
    });
    render(
      <AuthProvider>
        <RealtimeProvider factory={() => hub.asHub()}>
          <NotificationsProvider>
            <AppShell />
          </NotificationsProvider>
        </RealtimeProvider>
      </AuthProvider>,
    );

    // Chat-first navigation with the unread count of conversations that are not muted.
    const chats = await screen.findByRole('link', { name: /Chats/ });
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    expect(await within(chats).findByLabelText('2 unread messages')).toHaveTextContent('2');
    expect(within(nav).getByRole('link', { name: /Profile/ })).toHaveAttribute('href', '/account');
    // Set from an effect, after the badge renders (and after any title reset on a language change).
    await waitFor(() => expect(document.title).toBe('(2) Knock Twice'));

    // The copyright notice the license requires, on every signed-in page: under the page, not in the navigation.
    const notice = screen.getByText((_, element) => element?.tagName === 'P' && element.textContent === 'Copyright 2026 KnockTwice by audorix.com');
    expect(notice).toHaveClass('cx-app-copyright');
    expect(nav).not.toContainElement(notice);
    expect(within(notice).getByRole('link', { name: 'audorix.com' })).toHaveAttribute('href', 'https://audorix.com');

    // The account's saved theme wins over the system setting.
    expect(document.documentElement.getAttribute('data-bs-theme')).toBe('dark');

    // A message in a conversation that is not open: an in-app toast.
    await act(async () => hub.emit('MessageCreated', message('c1', 'e1', 'Lunch at noon?')));
    const toasts = screen.getByRole('region', { name: 'Notifications' });
    expect(await within(toasts).findByText('Lunch at noon?')).toBeInTheDocument();
    expect(within(toasts).getByText('Ben')).toBeInTheDocument();

    // Muted conversations never notify.
    await act(async () => hub.emit('MessageCreated', message('c2', 'e2', 'Spam spam spam')));
    expect(within(toasts).queryByText('Spam spam spam')).not.toBeInTheDocument();

    // Private messages never show their text outside the private chat.
    await act(async () =>
      hub.emit('PrivateMessageCreated', {
        version: 1, chatId: 'p1',
        message: { id: 'pm1', sequence: 1, author: ben, authorId: ben.id, clientMessageId: 'x', body: 'top secret', attachments: [], createdAtUtc: new Date().toISOString() },
      }),
    );
    expect(await within(toasts).findByText('Private message from Ben')).toBeInTheDocument();
    expect(screen.queryByText('top secret')).not.toBeInTheDocument();

    // Phase 130: a contact request shows as a count on Contacts, live, and as an alert away from that page.
    const contactsLink = within(nav).getByRole('link', { name: /Contacts/ });
    const request = (id: string, name: string) => ({ id, direction: 'incoming', user: { id: `u-${id}`, displayName: name, avatar: { initials: name[0] } }, createdAtUtc: '2026-12-01T10:00:00Z' });
    requests = [request('r1', 'Carl'), { ...request('r0', 'Eve'), direction: 'outgoing' }];
    await act(async () => hub.emit('ContactsChanged', { version: 1 }));
    expect(await within(contactsLink).findByLabelText('1 contact request')).toHaveTextContent('1');
    expect(within(toasts).queryByText('Contact request')).not.toBeInTheDocument();
    await act(async () => within(nav).getByRole('link', { name: /Search/ }).click());
    requests = [...requests, request('r2', 'Dana')];
    await act(async () => hub.emit('ContactsChanged', { version: 1 }));
    expect(await within(toasts).findByText('Dana wants to add you as a contact')).toBeInTheDocument();
    expect(within(toasts).queryByText('Carl wants to add you as a contact')).not.toBeInTheDocument();
    expect(within(contactsLink).getByLabelText('2 contact requests')).toBeInTheDocument();
    requests = [];
    await act(async () => hub.emit('ContactsChanged', { version: 1 }));
    await waitFor(() => expect(within(contactsLink).queryByLabelText(/contact request/)).not.toBeInTheDocument());

    // Phase 66: a support case assigned to you has its own alert, linking to the case.
    await act(async () => hub.emit('SupportCaseAssigned', { version: 1, conversationId: 'w1', organizationId: 'o1', title: 'Visitor 12', routed: false }));
    expect(await within(toasts).findByText('Support case assigned to you')).toBeInTheDocument();
    await act(async () => within(toasts).getByText('Visitor 12').closest('button')!.click());
    expect(window.location.pathname + window.location.search).toBe('/support?org=o1&id=w1');
  });
});
