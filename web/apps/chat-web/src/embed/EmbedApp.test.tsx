import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../i18n/i18n';
import { header, json, mockFetch } from '../test/fetchRoutes';
import { EmbedApp, textOn, tokenSubject } from './EmbedApp';
import { HostBridge, isHostCommand, resolveParentOrigin, type HostCommand } from './hostBridge';
import type { VisitorRealtime } from './visitorRealtime';

const widgetId = '01a205e7-68c1-76f1-bcaf-e17aba6f1c76';
const shop = 'https://shop.example.org';
const config = {
  id: widgetId, title: 'Chat with Acme', welcomeMessage: 'Hi! How can we help?', accentColor: '#0b6e66', position: 'right',
  defaultLanguage: 'auto', allowAnonymous: true, maxFileSize: 26214400,
};
const ben = { id: 'u-ben', displayName: 'Ben', avatar: { initials: 'B' } };
const entry = (sequence: number, actorId: string, body: string) => ({
  id: `e-${sequence}`, sequence, kind: 'message', actor: actorId === 'v-user' ? { id: 'v-user', displayName: 'Visitor 1A2B', avatar: { initials: 'V' } } : ben,
  subject: null, text: null, createdAtUtc: '2026-11-23T10:00:00Z', body, version: 1,
});

function fakeBridge() {
  const listeners = new Set<(command: HostCommand) => void>();
  const send = vi.fn();
  return {
    bridge: { onCommand: (l: (c: HostCommand) => void) => (listeners.add(l), () => listeners.delete(l)), send } as unknown as HostBridge,
    send,
    command: (c: HostCommand) => listeners.forEach((l) => l(c)),
  };
}

const fakeRealtime = () => ({ start: vi.fn(async () => {}), stop: vi.fn(async () => {}), join: vi.fn(async () => {}), typing: vi.fn(async () => {}) }) as unknown as VisitorRealtime;

describe('EmbedApp', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    await i18n.changeLanguage('en');
  });

  it('starts an anonymous session only when the visitor opens the chat, then sends messages', async () => {
    let thread = { conversationId: null as string | null, visitorUserId: 'v-user', items: [] as unknown[], nextCursor: null, hasMore: false, responders: [] as unknown[], lastReadSequence: 0 };
    const sessionBodies: unknown[] = [];
    const fetchMock = mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, config),
      [`POST /api/v1/widget/${widgetId}/sessions`]: (init) => {
        sessionBodies.push(JSON.parse(String(init?.body)));
        return json(200, { token: 'tok-1', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-1', displayName: 'Visitor 1A2B', identified: false });
      },
      'GET /api/v1/widget/visitor/conversation': (init) => {
        expect(header(init, 'Authorization')).toBe('Bearer tok-1');
        return json(200, thread);
      },
      'POST /api/v1/widget/visitor/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as { body: string; clientMessageId: string };
        expect(body.clientMessageId).toBeTruthy();
        const sent = entry(1, 'v-user', body.body);
        thread = { ...thread, conversationId: 'c-1', items: [sent], responders: [ben] };
        return json(201, sent);
      },
    });
    const { bridge, send } = fakeBridge();
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={bridge} realtimeFactory={fakeRealtime} />);

    const launcher = await screen.findByRole('button', { name: 'Open chat' });
    expect(send).toHaveBeenCalledWith({ type: 'ready' });
    // Sent from an effect after the launcher renders: wait for it rather than assume it already ran.
    await waitFor(() => expect(send).toHaveBeenCalledWith({ type: 'state', open: false, position: 'right', hidden: false }));
    // A page view alone creates no session.
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/sessions'))).toBe(false);

    await user.click(launcher);
    expect(await screen.findByRole('heading', { name: 'Chat with Acme' })).toBeInTheDocument();
    expect(screen.getByText('Hi! How can we help?')).toBeInTheDocument();
    await waitFor(() => expect(sessionBodies).toEqual([{ parentOrigin: shop, language: 'en' }]));
    await waitFor(() => expect(send).toHaveBeenCalledWith({ type: 'state', open: true, position: 'right', hidden: false }));
    expect(screen.queryByLabelText('Attach a file')).not.toBeInTheDocument();
    expect(screen.getByText(/Messages are kept/)).toBeInTheDocument();
    // The copyright notice the license requires stays visible in the open chat.
    expect(screen.getByRole('link', { name: 'audorix.com' })).toHaveAttribute('href', 'https://audorix.com');
    expect(screen.getByRole('link', { name: 'audorix.com' }).parentElement).toHaveTextContent('Copyright 2026 KnockTwice by audorix.com');

    await user.type(screen.getByLabelText('Write a message'), 'Is this in stock?{Enter}');
    expect(await screen.findByText('Is this in stock?')).toBeInTheDocument();
    expect(await screen.findByText('You are talking to Ben')).toBeInTheDocument();
    expect(JSON.parse(window.localStorage.getItem(`chatx.widget.${widgetId}`)!)).toMatchObject({ token: 'tok-1', identified: false });

    await user.click(screen.getByRole('button', { name: 'Close chat' }));
    expect(await screen.findByRole('button', { name: 'Open chat' })).toBeInTheDocument();
  });

  it('marks an answer that was translated (Phase 90)', async () => {
    const items = [{ ...entry(1, 'u-ben', 'Sale hoy.'), translatedTo: 'es' }, entry(2, 'u-ben', 'Hola')];
    mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, config),
      [`POST /api/v1/widget/${widgetId}/sessions`]: () => json(200, { token: 'tok-1', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-1', displayName: 'Visitor 1A2B', identified: false }),
      'GET /api/v1/widget/visitor/conversation': () => json(200, { conversationId: 'c-1', visitorUserId: 'v-user', items, nextCursor: null, hasMore: false, responders: [ben], lastReadSequence: 2 }),
      'POST /api/v1/widget/visitor/read': () => json(200, {}),
    });
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={fakeBridge().bridge} realtimeFactory={fakeRealtime} />);
    await user.click(await screen.findByRole('button', { name: /^Open chat/ }));
    expect(await screen.findByText('Sale hoy.')).toBeInTheDocument();
    expect(screen.getAllByText('This answer was translated.')).toHaveLength(1);
  });

  it('keeps the visitor\'s draft and sends it again with the same id after a failure (Phase 64)', async () => {
    const ids: string[] = [];
    let fail = true;
    const thread = { conversationId: 'c-1', visitorUserId: 'v-user', items: [] as unknown[], nextCursor: null, hasMore: false, responders: [ben], lastReadSequence: 0 };
    mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, config),
      [`POST /api/v1/widget/${widgetId}/sessions`]: () =>
        json(200, { token: 'tok-1', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-1', displayName: 'Visitor 1A2B', identified: false }),
      'GET /api/v1/widget/visitor/conversation': () => json(200, thread),
      'POST /api/v1/widget/visitor/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as { body: string; clientMessageId: string };
        ids.push(body.clientMessageId);
        return fail ? json(503, { code: 'service_unavailable' }) : json(201, entry(1, 'v-user', body.body));
      },
    });
    const { bridge } = fakeBridge();
    const user = userEvent.setup();
    const first = render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={bridge} realtimeFactory={fakeRealtime} />);
    await user.click(await screen.findByRole('button', { name: 'Open chat' }));
    await user.type(await screen.findByLabelText('Write a message'), 'Do you ship abroad?');
    await user.keyboard('{Enter}');
    await waitFor(() => expect(ids).toHaveLength(1));
    expect(screen.getByLabelText('Write a message')).toHaveValue('Do you ship abroad?');

    fail = false;
    await user.keyboard('{Enter}');
    expect(await screen.findByText('Do you ship abroad?')).toBeInTheDocument();
    expect(ids).toHaveLength(2);
    expect(ids[1]).toBe(ids[0]);

    // Unsent text survives a reload of the host page.
    await user.type(screen.getByLabelText('Write a message'), 'And to Norway?');
    first.unmount();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={bridge} realtimeFactory={fakeRealtime} />);
    await user.click(await screen.findByRole('button', { name: 'Open chat' }));
    expect(await screen.findByLabelText('Write a message')).toHaveValue('And to Norway?');
  });

  it('identifies visitors the host vouches for and reports unread replies to the host', async () => {
    const sessionBodies: Record<string, unknown>[] = [];
    mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, { ...config, position: 'left' }),
      [`POST /api/v1/widget/${widgetId}/sessions`]: (init) => {
        sessionBodies.push(JSON.parse(String(init?.body)) as Record<string, unknown>);
        return json(200, { token: 'tok-2', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-2', displayName: 'Dora', identified: true });
      },
      'GET /api/v1/widget/visitor/conversation': () =>
        json(200, { conversationId: 'c-2', visitorUserId: 'v-user', items: [entry(1, 'v-user', 'Hello'), entry(2, 'u-ben', 'Hi Dora')], nextCursor: null, hasMore: false, responders: [ben], lastReadSequence: 1 }),
      'POST /api/v1/widget/visitor/read': () => json(200, { lastReadSequence: 2, unreadCount: 0 }),
    });
    const { bridge, send, command } = fakeBridge();
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={bridge} realtimeFactory={fakeRealtime} />);
    await screen.findByRole('button', { name: 'Open chat' });

    const token = `h.${btoa(JSON.stringify({ sub: 'customer-7' })).replace(/=+$/, '')}.s`;
    command({ type: 'init', identityToken: token, open: false });
    await waitFor(() => expect(sessionBodies).toEqual([{ parentOrigin: shop, language: 'en', identityToken: token }]));
    expect(await screen.findByRole('button', { name: 'Open chat, 1 unread message' })).toBeInTheDocument();
    await waitFor(() => expect(send).toHaveBeenCalledWith({ type: 'unread', count: 1 }));
    expect(send).toHaveBeenCalledWith({ type: 'state', open: false, position: 'left', hidden: false });

    // The same person again keeps the session.
    command({ type: 'identify', identityToken: token });
    await user.click(screen.getByRole('button', { name: /Open chat/ }));
    expect(await screen.findByText('Hi Dora')).toBeInTheDocument();
    expect(screen.getByLabelText('Attach a file')).toBeInTheDocument();
    expect(screen.getByText('Signed in as Dora. Messages are kept so the team can answer you.')).toBeInTheDocument();
    await waitFor(() => expect(send).toHaveBeenCalledWith({ type: 'unread', count: 0 }));
    expect(sessionBodies).toHaveLength(1);
  });

  it('outside business hours asks for an email with the message and shows the case reference (Phase 56)', async () => {
    window.localStorage.clear();
    const calls: string[] = [];
    let thread = { conversationId: null as string | null, visitorUserId: 'v-user', items: [] as unknown[], nextCursor: null, hasMore: false,
      responders: [] as unknown[], lastReadSequence: 0, case: null as unknown };
    const supportCase = { caseNumber: 7, status: 'open', assignedTo: null, queuePosition: 1, replyEmail: null as string | null };
    mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, { ...config, open: false, opensAtUtc: '2026-11-30T08:00:00Z' }),
      [`POST /api/v1/widget/${widgetId}/sessions`]: () =>
        json(200, { token: 'tok-9', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-9', displayName: 'Visitor 9', identified: false }),
      'GET /api/v1/widget/visitor/conversation': () => json(200, thread),
      'POST /api/v1/widget/visitor/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as { body: string };
        calls.push(`message ${body.body}`);
        const sent = entry(1, 'v-user', body.body);
        thread = { ...thread, conversationId: 'c-7', items: [sent], responders: [ben], case: supportCase };
        return json(201, sent);
      },
      'PUT /api/v1/widget/visitor/reply-address': (init) => {
        const { email } = JSON.parse(String(init?.body)) as { email: string };
        calls.push(`email ${email}`);
        supportCase.replyEmail = email;
        thread = { ...thread, case: supportCase };
        return json(200, supportCase);
      },
    });
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={fakeBridge().bridge} realtimeFactory={fakeRealtime} />);
    await user.click(await screen.findByRole('button', { name: 'Open chat' }));
    expect(await screen.findByText(/We are away right now/)).toBeInTheDocument();

    // The message is not sent without an address to answer at.
    await user.type(screen.getByLabelText('Write a message'), 'Do you ship to Spain?{Enter}');
    expect(await screen.findByRole('alert')).toHaveTextContent('Please enter an email address');
    expect(calls).toEqual([]);

    await user.type(screen.getByLabelText('Your email, so we can answer you'), 'dora@example.org');
    await user.click(screen.getByRole('button', { name: 'Send' }));
    await waitFor(() => expect(calls).toEqual(['message Do you ship to Spain?', 'email dora@example.org']));
    expect(await screen.findByText('Your case: #7')).toBeInTheDocument();
    expect(screen.getByText(/We will also answer at dora@example.org/)).toBeInTheDocument();
  });

  it('shows the place in the queue while waiting and who answers once assigned (Phase 56)', async () => {
    window.localStorage.clear();
    let supportCase: Record<string, unknown> = { caseNumber: 3, status: 'open', assignedTo: null, queuePosition: 2, replyEmail: 'dora@example.org' };
    let onUpdated: (() => void) | undefined;
    const thread = () => ({ conversationId: 'c-3', visitorUserId: 'v-user', items: [entry(1, 'v-user', 'Hello?')], nextCursor: null, hasMore: false,
      responders: [ben], lastReadSequence: 1, case: supportCase });
    mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, { ...config, open: true, opensAtUtc: null }),
      [`POST /api/v1/widget/${widgetId}/sessions`]: () =>
        json(200, { token: 'tok-3', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-3', displayName: 'Visitor 3', identified: false }),
      'GET /api/v1/widget/visitor/conversation': () => json(200, thread()),
    });
    const realtime = (_token: () => string, handlers: { onUpdated?: () => void }) => {
      onUpdated = handlers.onUpdated;
      return fakeRealtime();
    };
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={fakeBridge().bridge} realtimeFactory={realtime} />);
    await user.click(await screen.findByRole('button', { name: 'Open chat' }));
    expect(await screen.findByText('Waiting for an agent. You are number 2 in line.')).toBeInTheDocument();
    expect(screen.getByText('Your case: #3')).toBeInTheDocument();

    // Routing assigned Ben: the case update arrives over the realtime connection.
    supportCase = { ...supportCase, assignedTo: ben, queuePosition: null };
    await waitFor(() => expect(onUpdated).toBeDefined());
    onUpdated!();
    expect(await screen.findByText('Ben is answering you')).toBeInTheDocument();
    expect(screen.queryByText(/Waiting for an agent/)).not.toBeInTheDocument();
  });

  it('stays hidden when the widget is unavailable', async () => {
    mockFetch({ [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(404, { code: 'widget_not_found' }) });
    const { bridge, send } = fakeBridge();
    const { container } = render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={bridge} realtimeFactory={fakeRealtime} />);
    await waitFor(() => expect(send).toHaveBeenCalledWith({ type: 'state', open: false, position: 'right', hidden: true }));
    expect(container).toBeEmptyDOMElement();
  });
});

describe('host bridge', () => {
  it('accepts commands only from the parent window and the embedding origin', () => {
    const frame = document.createElement('iframe');
    document.body.appendChild(frame);
    const parent = frame.contentWindow!;
    const post = vi.spyOn(parent, 'postMessage').mockImplementation(() => undefined);
    const bridge = new HostBridge(shop, parent, window);
    const received: HostCommand[] = [];
    bridge.onCommand((c) => received.push(c));

    const dispatch = (data: unknown, origin: string, source: Window | null) => window.dispatchEvent(new MessageEvent('message', { data, origin, source }));
    dispatch({ source: 'chatx-host', type: 'open' }, 'https://evil.example', parent);
    dispatch({ source: 'chatx-host', type: 'open' }, shop, window);
    dispatch({ source: 'other', type: 'open' }, shop, parent);
    dispatch({ source: 'chatx-host', type: 'identify', identityToken: 42 }, shop, parent);
    dispatch({ source: 'chatx-host', type: 'open' }, shop, parent);
    expect(received).toEqual([{ source: 'chatx-host', type: 'open' }]);

    bridge.send({ type: 'unread', count: 3 });
    expect(post).toHaveBeenCalledWith({ source: 'chatx', type: 'unread', count: 3 }, shop);
    bridge.dispose();
    frame.remove();
  });

  it('validates commands and the parent origin', () => {
    expect(isHostCommand({ source: 'chatx-host', type: 'init', identityToken: null, open: true })).toBe(true);
    expect(isHostCommand({ source: 'chatx-host', type: 'navigate' })).toBe(false);
    expect(resolveParentOrigin(new URLSearchParams('parent=https://shop.example.org/some/page'))).toBe(shop);
    expect(resolveParentOrigin(new URLSearchParams('parent=javascript:alert(1)'))).toBeNull();
    expect(resolveParentOrigin(new URLSearchParams(''))).toBeNull();
  });

  it('reads token subjects and picks readable text colours', () => {
    expect(tokenSubject(`a.${btoa('{"sub":"c-1"}')}.b`)).toBe('c-1');
    expect(tokenSubject('garbage')).toBeNull();
    expect(textOn('#0b6e66')).toBe('#ffffff');
    expect(textOn('#ffd34d')).toBe('#111827');
  });
});

describe('EmbedApp test mode (Phase 57)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  it('chats with the test session the widget settings hand over, never stores it and reports the conversation', async () => {
    window.localStorage.clear();
    let thread = { conversationId: null as string | null, visitorUserId: 'v-user', items: [] as unknown[], nextCursor: null, hasMore: false, responders: [] as unknown[], lastReadSequence: 0, case: null as unknown };
    const fetchMock = mockFetch({
      // The settings page is not one of the widget's websites: no origin is reported.
      [`GET /api/v1/widget/${widgetId}/config`]: () => json(200, config),
      'GET /api/v1/widget/visitor/conversation': (init) => {
        expect(header(init, 'Authorization')).toBe('Bearer test-tok');
        return json(200, thread);
      },
      'POST /api/v1/widget/visitor/messages': (init) => {
        const sent = entry(1, 'v-user', (JSON.parse(String(init?.body)) as { body: string }).body);
        thread = { ...thread, conversationId: 'c-9', items: [sent], case: { caseNumber: 7, status: 'open', assignedTo: null, queuePosition: 1, replyEmail: null } };
        return json(201, sent);
      },
    });
    const { bridge, send, command } = fakeBridge();
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={window.location.origin} language="en" bridge={bridge} test realtimeFactory={fakeRealtime} />);
    await screen.findByRole('button', { name: 'Open chat' });

    command({ type: 'test', session: { token: 'test-tok', displayName: 'Test visitor', expiresAtUtc: '2099-01-01T00:00:00Z' } });
    expect(await screen.findByText('Test conversation: your team sees it marked Test.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Write a message'), 'Testing the chat{Enter}');
    expect(await screen.findByText('Testing the chat')).toBeInTheDocument();
    await waitFor(() => expect(send).toHaveBeenCalledWith({ type: 'conversation', conversationId: 'c-9', caseNumber: 7, waiting: true }));
    expect(screen.getByText('Your case: #7')).toBeInTheDocument();
    expect(window.localStorage.getItem(`chatx.widget.${widgetId}`)).toBeNull();
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes('/sessions'))).toBe(false);
  });

  it('accepts test commands only with a complete session', () => {
    expect(isHostCommand({ source: 'chatx-host', type: 'test', session: { token: 't', displayName: 'Test visitor', expiresAtUtc: '2099-01-01T00:00:00Z' } })).toBe(true);
    expect(isHostCommand({ source: 'chatx-host', type: 'test', session: { token: 't' } })).toBe(false);
    expect(isHostCommand({ source: 'chatx-host', type: 'test' })).toBe(false);
  });

  it('ignores test commands outside test mode', async () => {
    window.localStorage.clear();
    mockFetch({ [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, config) });
    const { bridge, command } = fakeBridge();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={bridge} realtimeFactory={fakeRealtime} />);
    await screen.findByRole('button', { name: 'Open chat' });
    command({ type: 'test', session: { token: 'test-tok', displayName: 'Test visitor', expiresAtUtc: '2099-01-01T00:00:00Z' } });
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(screen.getByRole('button', { name: 'Open chat' })).toBeInTheDocument();
    expect(window.localStorage.getItem(`chatx.widget.${widgetId}`)).toBeNull();
  });
});

describe('EmbedApp customer portal (Phase 60)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    await i18n.changeLanguage('en');
    window.localStorage.clear();
  });

  const caseItem = (id: string, number: number, status: string, current: boolean, canResume: boolean, title: string) => ({
    conversationId: id, caseNumber: number, status, title, createdAtUtc: '2026-11-20T10:00:00Z', lastActivityAtUtc: '2026-11-21T10:00:00Z', current, canResume,
  });

  it('lists a signed-in visitor\'s cases, shows an earlier one and continues it', async () => {
    let current = 'c-2';
    const calls: string[] = [];
    const threadOf = (id: string) => ({
      conversationId: id, visitorUserId: 'v-user', items: [entry(id === 'c-1' ? 1 : 5, 'v-user', id === 'c-1' ? 'Where is my order?' : 'New question')],
      nextCursor: null, hasMore: false, responders: [ben], lastReadSequence: 9, case: null,
    });
    mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, config),
      [`POST /api/v1/widget/${widgetId}/sessions`]: () =>
        json(200, { token: 'tok-d', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-d', displayName: 'Dora', identified: true }),
      'GET /api/v1/widget/visitor/conversation': () => json(200, threadOf(current)),
      'GET /api/v1/widget/visitor/cases': () => json(200, [
        caseItem('c-2', 2, 'open', current === 'c-2', true, 'New question'),
        caseItem('c-1', 1, 'closed', current === 'c-1', true, 'Where is my order?'),
      ]),
      'GET /api/v1/widget/visitor/cases/c-1/history': () =>
        json(200, { items: [entry(1, 'v-user', 'Where is my order?'), entry(2, 'u-ben', 'It ships today.')], nextCursor: null, hasMore: false }),
      'POST /api/v1/widget/visitor/cases/c-1/resume': () => {
        calls.push('resume');
        current = 'c-1';
        return new Response(null, { status: 204 });
      },
    });
    const { bridge, command } = fakeBridge();
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={bridge} realtimeFactory={fakeRealtime} />);
    await screen.findByRole('button', { name: /Open chat/ });
    const token = `h.${btoa(JSON.stringify({ sub: 'customer-7' })).replace(/=+$/, '')}.s`;
    command({ type: 'init', identityToken: token, open: true });
    expect(await screen.findByText('New question')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Your conversations' }));
    expect(await screen.findByRole('heading', { name: 'Your conversations' })).toBeInTheDocument();
    expect(screen.getByText(/Case #2 · Open/)).toBeInTheDocument();
    expect(screen.getByText('Current')).toBeInTheDocument();
    await user.click(screen.getByText('Where is my order?'));
    expect(await screen.findByText('It ships today.')).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Case #1 · Resolved' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Continue this conversation' }));
    await waitFor(() => expect(calls).toEqual(['resume']));
    expect(await screen.findByText('Where is my order?')).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Your conversations' })).not.toBeInTheDocument();
    expect(screen.getByLabelText('Write a message')).toBeInTheDocument();
  });

  it('offers no portal to anonymous visitors', async () => {
    mockFetch({
      [`GET /api/v1/widget/${widgetId}/config?origin=${encodeURIComponent(shop)}`]: () => json(200, config),
      [`POST /api/v1/widget/${widgetId}/sessions`]: () =>
        json(200, { token: 'tok-a', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-a', displayName: 'Visitor 1A2B', identified: false }),
      'GET /api/v1/widget/visitor/conversation': () =>
        json(200, { conversationId: null, visitorUserId: 'v-user', items: [], nextCursor: null, hasMore: false, responders: [], lastReadSequence: 0 }),
    });
    const user = userEvent.setup();
    render(<EmbedApp widgetId={widgetId} parentOrigin={shop} language="en" bridge={fakeBridge().bridge} realtimeFactory={fakeRealtime} />);
    await user.click(await screen.findByRole('button', { name: 'Open chat' }));
    expect(await screen.findByLabelText('Write a message')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Your conversations' })).not.toBeInTheDocument();
  });
});
