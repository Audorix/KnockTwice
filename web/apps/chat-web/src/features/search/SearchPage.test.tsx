import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { SearchPage } from './SearchPage';
import { highlight, queryTerms } from './searchApi';

const ana = {
  id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' }, email: 'ana@example.org', emailConfirmed: true, hasPassword: true,
  externalProviders: [], roles: [], permissions: [], preferences: { uiLanguage: 'en', theme: 'system' },
};
const ben = { id: 'u-ben', displayName: 'Ben', avatar: { initials: 'B' } };
const conversation = (id: string, title: string) => ({
  id, type: 'group', scope: 'personal', organizationId: null, organizationName: null, title, counterpart: null, myRole: 'member', muted: false,
  lastSequence: 5, lastReadSequence: 5, unreadCount: 0, lastActivityAtUtc: '2026-11-23T09:00:00Z',
});

describe('Search (Phase 14)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('marks words that start with a query term, ignoring accents and case', () => {
    const terms = queryTerms('PRESUP cafe');
    expect(terms).toEqual(['presup', 'cafe']);
    expect(highlight('El presupuesto del Café, ya.', terms)).toEqual([
      { text: 'El ', match: false },
      { text: 'presupuesto', match: true },
      { text: ' del ', match: false },
      { text: 'Café', match: true },
      { text: ', ya.', match: false },
    ]);
  });

  it('shows totals per tab, highlighted results, the message context, and applies tabs, order and paging', async () => {
    window.history.replaceState(null, '', '/search?q=presup');
    const requests: string[] = [];
    const entry = (id: string, sequence: number, body: string, extra: Record<string, unknown> = {}) => ({
      id, sequence, kind: 'message', actor: ben, subject: null, text: null, createdAtUtc: '2026-11-23T09:00:00Z', body, ...extra,
    });
    const found = entry('m1', 3, 'El presupuesto del viaje', { attachments: [{ id: 'f1', fileName: 'Presupuesto.pdf', contentType: 'application/pdf', kind: 'file', size: 2048 }] });
    const counts = { total: 2, withFiles: 1 };
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, ana),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/contacts': () => json(200, []),
      'GET /api/v1/conversations': () => json(200, [conversation('c1', 'Presupuestos 2026'), conversation('c2', 'Trip')]),
      'GET /api/v1/search?q=presup': () => {
        requests.push('first');
        return json(200, { items: [{ conversation: { ...conversation('c2', 'Trip'), organizationName: 'Iron Motors' }, message: found }], nextCursor: 'next', counts });
      },
      'GET /api/v1/search?q=presup&cursor=next': () => {
        requests.push('more');
        return json(200, { items: [], nextCursor: null, counts: null });
      },
      'GET /api/v1/search?q=presup&hasFiles=true': () => {
        requests.push('files');
        return json(200, { items: [], nextCursor: null, counts });
      },
      'GET /api/v1/search?q=presup&hasFiles=true&order=oldest': () => {
        requests.push('files-oldest');
        return json(200, { items: [], nextCursor: null, counts });
      },
      'GET /api/v1/conversations/c2/messages/m1/context?size=3': () =>
        json(200, { items: [entry('m0', 2, 'Hola'), found, entry('m2', 4, 'Gracias')], hasOlder: false, hasNewer: true }),
      'GET /api/v1/conversations/c2': () => json(200, { conversation: conversation('c2', 'Trip'), description: null, participants: [{ user: ana }, { user: ben }] }),
      'PUT /api/v1/conversations/c2/messages/m1/saved': (init) => {
        requests.push(`saved ${String(init?.body)}`);
        return new Response(null, { status: 204 });
      },
    });
    const actor = userEvent.setup();
    render(<AuthProvider><SearchPage /></AuthProvider>);

    // Quick jump to a conversation whose name matches.
    expect(await screen.findByRole('link', { name: 'Presupuestos 2026' })).toHaveAttribute('href', '/conversations?id=c1');
    // Totals per tab and the summary line.
    expect(await screen.findByText('2 results for "presup"')).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'All results 2' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: 'Messages 1' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Files 1' })).toBeInTheDocument();
    expect(screen.getByText('Showing 1–1 of 2')).toBeInTheDocument();

    // The result: highlighted words, its file, place, and a link to the message (Phase 18).
    const card = screen.getByRole('button', { name: /^Ben/ });
    expect(within(card).getByText('presupuesto').tagName).toBe('MARK');
    expect(within(card).getByText('Trip · Iron Motors')).toBeInTheDocument();
    expect(screen.getByText('Presupuesto', { selector: '.cx-file-chip mark' })).toBeInTheDocument(); // file names match too
    expect(screen.getByRole('link', { name: 'View in conversation' })).toHaveAttribute('href', '/conversations?id=c2&message=m1');

    // Selecting it shows the messages around it.
    await actor.click(card);
    const context = await screen.findByRole('complementary', { name: 'Message context' });
    expect(await within(context).findByText('Hola')).toBeInTheDocument();
    expect(within(context).getByText('Gracias')).toBeInTheDocument();
    expect(await within(context).findByText('Iron Motors · 2 participants')).toBeInTheDocument();
    expect(within(context).getByRole('link', { name: 'Open conversation' })).toHaveAttribute('href', '/conversations?id=c2&message=m1');
    expect(within(context).getByRole('link', { name: /Download Presupuesto.pdf/ })).toHaveAttribute('href', expect.stringContaining('/attachments/f1/content?download=true'));

    // Save from the result card.
    await actor.click(screen.getByRole('button', { name: 'Save' }));
    await vi.waitFor(() => expect(requests).toContain('saved {"saved":true}'));
    expect(screen.getByRole('button', { name: 'Remove from saved' })).toHaveAttribute('aria-pressed', 'true');

    await actor.click(screen.getByRole('button', { name: 'Load more' }));
    await vi.waitFor(() => expect(requests).toContain('more'));

    // "With files" is the Files tab; the order applies on top.
    await actor.click(screen.getByRole('checkbox', { name: 'With files' }));
    expect(await screen.findByText('No messages match "presup".')).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Files 1' })).toHaveAttribute('aria-selected', 'true');
    await actor.selectOptions(screen.getByRole('combobox', { name: 'Order' }), 'oldest');
    await vi.waitFor(() => expect(requests).toContain('files-oldest'));
    expect(requests.filter((r) => !r.startsWith('saved'))).toEqual(['first', 'more', 'files', 'files-oldest']);
  });

  it('starts filtered to a conversation from the link in a conversation, and clears filters', async () => {
    window.history.replaceState(null, '', '/search?conversation=c2');
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, ana),
      'GET /api/v1/conversations': () => json(200, [conversation('c1', 'Presupuestos 2026'), { ...conversation('c2', 'customers'), type: 'channel' }]),
      'GET /api/v1/conversations/c2': () => json(200, { conversation: conversation('c2', 'customers'), description: null, participants: [{ user: ana }, { user: ben }] }),
      'GET /api/v1/contacts': () => json(200, []),
    });
    const actor = userEvent.setup();
    render(<AuthProvider><SearchPage /></AuthProvider>);

    expect(await screen.findByText('# customers', { selector: '.cx-filter-chip' })).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Conversation' })).toHaveValue('c2');
    await actor.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(screen.getByRole('combobox', { name: 'Conversation' })).toHaveValue('');
    expect(screen.queryByRole('button', { name: 'Clear filters' })).not.toBeInTheDocument();
    window.history.replaceState(null, '', '/');
  });
});

describe('Saved searches (Phase 70)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('saves the current search, runs a saved one with its filters, and removes one', async () => {
    window.history.replaceState(null, '', '/search?q=invoice');
    const requests: string[] = [];
    const invoices = {
      id: 's1', name: 'Invoices in Trip', query: 'invoice', conversationId: 'c2', senderId: null, fromDate: '2026-11-01', toDate: null,
      scope: 'files', order: 'oldest', updatedAtUtc: '2026-12-01T10:00:00Z',
    };
    const empty = () => json(200, { items: [], nextCursor: null, counts: { total: 0, withFiles: 0 } });
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, ana),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/contacts': () => json(200, []),
      'GET /api/v1/conversations': () => json(200, [conversation('c1', 'Presupuestos 2026'), conversation('c2', 'Trip')]),
      'GET /api/v1/conversations/c2': () => json(200, { conversation: conversation('c2', 'Trip'), description: null, participants: [{ user: ana }, { user: ben }] }),
      'GET /api/v1/search/saved': () => json(200, [invoices]),
      'GET /api/v1/search?q=invoice': () => {
        requests.push('plain');
        return empty();
      },
      [`GET /api/v1/search?q=invoice&conversationId=c2&from=${encodeURIComponent(new Date('2026-11-01T00:00:00').toISOString())}&hasFiles=true&order=oldest`]: () => {
        requests.push('saved filters');
        return empty();
      },
      'POST /api/v1/search/saved': (init) => {
        requests.push(`create ${String(init?.body)}`);
        return json(201, { ...invoices, id: 's2', name: 'All invoices', conversationId: null, fromDate: null, scope: 'all', order: 'newest' });
      },
      'PUT /api/v1/search/saved/s1': (init) => {
        requests.push(`replace ${String(init?.body)}`);
        return json(200, { ...invoices, conversationId: null, fromDate: null, scope: 'all', order: 'newest' });
      },
      'DELETE /api/v1/search/saved/s1': () => {
        requests.push('delete');
        return new Response(null, { status: 204 });
      },
    });
    const actor = userEvent.setup();
    render(<AuthProvider><SearchPage /></AuthProvider>);

    const group = await screen.findByRole('group', { name: 'Saved searches' });
    const savedChip = await within(group).findByRole('button', { name: 'Invoices in Trip' });
    expect(savedChip).toHaveAttribute('aria-pressed', 'false');
    await vi.waitFor(() => expect(requests).toContain('plain'));

    // Save the current search under a new name.
    await actor.click(within(group).getByRole('button', { name: 'Save search' }));
    const name = screen.getByRole('textbox', { name: 'Name' });
    expect(name).toHaveValue('invoice');
    await actor.clear(name);
    await actor.type(name, 'All invoices');
    await actor.click(screen.getByRole('button', { name: 'Save' }));
    await vi.waitFor(() => expect(requests.some((r) => r.startsWith('create'))).toBe(true));
    expect(JSON.parse(requests.find((r) => r.startsWith('create'))!.slice(7))).toEqual({
      name: 'All invoices', query: 'invoice', conversationId: null, senderId: null, fromDate: null, toDate: null, scope: 'all', order: 'newest',
    });
    expect(await screen.findByText('Saved “All invoices”.')).toBeInTheDocument();
    // The new chip matches what is on screen, so it shows as active and "Save search" goes away.
    expect(within(group).getByRole('button', { name: 'All invoices' })).toHaveAttribute('aria-pressed', 'true');
    expect(within(group).queryByRole('button', { name: 'Save search' })).not.toBeInTheDocument();

    // Running a saved search applies its words, filters, tab and order.
    await actor.click(within(group).getByRole('button', { name: 'Invoices in Trip' }));
    await vi.waitFor(() => expect(requests).toContain('saved filters'));
    expect(screen.getByRole('tab', { name: /Files/ })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('combobox', { name: 'Order' })).toHaveValue('oldest');
    expect(within(group).getByRole('button', { name: 'Invoices in Trip' })).toHaveAttribute('aria-pressed', 'true');

    // Removing asks first.
    await actor.click(within(group).getByRole('button', { name: 'Remove saved search Invoices in Trip' }));
    const dialog = await screen.findByRole('alertdialog', { name: 'Remove saved search?' });
    await actor.click(within(dialog).getByRole('button', { name: 'Remove' }));
    await vi.waitFor(() => expect(requests).toContain('delete'));
    expect(within(group).queryByRole('button', { name: 'Invoices in Trip' })).not.toBeInTheDocument();
  });

  it('replaces a saved search when saving under a name already in use', async () => {
    window.history.replaceState(null, '', '/search?q=invoice');
    const requests: string[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, ana),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/contacts': () => json(200, []),
      'GET /api/v1/conversations': () => json(200, []),
      'GET /api/v1/search/saved': () =>
        json(200, [{ id: 's1', name: 'Invoices', query: 'old words', conversationId: null, senderId: null, fromDate: null, toDate: null, scope: 'all', order: 'newest', updatedAtUtc: '2026-12-01T10:00:00Z' }]),
      'GET /api/v1/search?q=invoice': () => json(200, { items: [], nextCursor: null, counts: { total: 0, withFiles: 0 } }),
      'PUT /api/v1/search/saved/s1': (init) => {
        requests.push(String(init?.body));
        return json(200, { id: 's1', name: 'Invoices', query: 'invoice', conversationId: null, senderId: null, fromDate: null, toDate: null, scope: 'all', order: 'newest', updatedAtUtc: '2026-12-09T10:00:00Z' });
      },
    });
    const actor = userEvent.setup();
    render(<AuthProvider><SearchPage /></AuthProvider>);

    await actor.click(await screen.findByRole('button', { name: 'Save search' }));
    const name = screen.getByRole('textbox', { name: 'Name' });
    await actor.clear(name);
    await actor.type(name, ' invoices');
    expect(screen.getByText('This replaces your saved search “Invoices”.')).toBeInTheDocument();
    await actor.click(screen.getByRole('button', { name: 'Replace' }));
    await vi.waitFor(() => expect(requests).toHaveLength(1));
    expect(JSON.parse(requests[0]!)).toMatchObject({ name: 'invoices', query: 'invoice' });
    expect(await screen.findByText('Updated “Invoices”.')).toBeInTheDocument();
  });
});
