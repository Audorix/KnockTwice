import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { FakeHub } from '../../test/fakeHub';
import { AuthProvider } from '../auth/AuthContext';
import { ConversationView } from '../conversations/ConversationView';
import { OrganizationDriveSection } from '../organizations/OrganizationDriveSection';
import { RealtimeProvider } from '../realtime/RealtimeContext';
import { DriveDialog } from './DriveDialog';

const drives = '/api/v1/organizations/o1/drives';
const base = `${drives}/microsoft`;
const status = (provider: string, connected: boolean, account: string | null) => ({ provider, available: true, connected, account });
const off = { provider: 'google', available: false, connected: false, account: null };
const file = (id: string, name: string) => ({ driveId: 'd1', id, kind: 'file', name, contentType: 'x', size: 1, modifiedAtUtc: '2026-12-01T10:00:00Z' });
const page = (items: unknown[], nextCursor: string | null = null) => json(200, { items, nextCursor });
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const connected = { [`GET ${drives}`]: () => json(200, [status('microsoft', true, 'ana@contoso.com'), off]) };

describe('Company drives (Phases 81 and 82)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('asks to connect first and goes on by itself afterwards', async () => {
    let done = false;
    mockFetch({
      [`GET ${drives}`]: () => json(200, [status('microsoft', done, done ? 'ana@contoso.com' : null), off]),
      [`GET ${base}/items`]: () => page([file('f1', 'Budget.xlsx')]),
    });
    render(<DriveDialog organizationId="o1" chosen={[]} onClose={() => undefined} onChoose={() => undefined} />);
    expect(await screen.findByRole('link', { name: 'Connect Microsoft account' })).toHaveAttribute('href', `${base}/connect`);
    done = true;
    act(() => void window.dispatchEvent(new Event('focus')));
    expect(await screen.findByRole('checkbox', { name: /Budget\.xlsx/ })).toBeInTheDocument();
  });

  it('browses folders and sites, searches, and keeps the choice on the way', async () => {
    mockFetch({
      ...connected,
      [`GET ${base}/items`]: () => page([{ ...file('p1', 'Plans'), kind: 'folder' }, file('f1', 'Budget.xlsx')], 'more'),
      [`GET ${base}/items?cursor=more`]: () => page([file('f2', 'Later.docx')]),
      [`GET ${base}/items?driveId=d1&itemId=p1`]: () => page([]),
      [`GET ${base}/sites?query=mark`]: () => page([{ ...file('s1', 'Marketing'), driveId: null, kind: 'site' }]),
      [`GET ${base}/libraries?siteId=s1`]: () => page([{ ...file('d2', 'Documents'), driveId: 'd2', kind: 'library' }]),
      [`GET ${base}/items?driveId=d2`]: () => page([{ ...file('f3', 'Flyer.pdf'), driveId: 'd2' }]),
    });
    const user = userEvent.setup();
    const choose = vi.fn();
    render(<DriveDialog organizationId="o1" chosen={[]} onClose={() => undefined} onChoose={choose} />);
    expect(await screen.findByText(/Linking does not give anyone access/)).toBeInTheDocument();
    await user.click(await screen.findByRole('checkbox', { name: /Budget\.xlsx/ }));
    await user.click(screen.getByRole('button', { name: 'Show more' }));
    expect(await screen.findByRole('checkbox', { name: /Later\.docx/ })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Plans' }));
    expect(await screen.findByText('Nothing found here.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'SharePoint sites' }));
    await user.type(screen.getByRole('searchbox', { name: 'Search sites by name' }), 'mark{Enter}');
    await user.click(await screen.findByRole('button', { name: 'Marketing' }));
    await user.click(await screen.findByRole('button', { name: 'Documents' }));
    await user.click(await screen.findByRole('checkbox', { name: /Flyer\.pdf/ }));
    await user.click(screen.getByRole('button', { name: 'Add 2 documents' }));
    expect(choose).toHaveBeenCalledWith([{ provider: 'microsoft', driveId: 'd1', itemId: 'f1', name: 'Budget.xlsx' }, { provider: 'microsoft', driveId: 'd2', itemId: 'f3', name: 'Flyer.pdf' }]);
  });

  it('offers Google next to Microsoft, with its shared drives, and keeps choices from both', async () => {
    const google = `${drives}/google`;
    mockFetch({
      [`GET ${drives}`]: () => json(200, [status('microsoft', true, 'ana@contoso.com'), status('google', true, 'ana@example.com')]),
      [`GET ${base}/items`]: () => page([file('f1', 'Budget.xlsx')]),
      [`GET ${google}/items`]: () => page([]),
      [`GET ${google}/libraries`]: () => page([{ ...file('0A', 'Marketing'), driveId: '0A', kind: 'library' }]),
      [`GET ${google}/items?driveId=0A`]: () => page([{ ...file('g1', 'Plan'), driveId: '0A', contentType: 'application/vnd.google-apps.document' }]),
    });
    const user = userEvent.setup();
    const choose = vi.fn();
    render(<DriveDialog organizationId="o1" chosen={[]} onClose={() => undefined} onChoose={choose} />);
    await user.click(await screen.findByRole('checkbox', { name: /Budget\.xlsx/ }));
    await user.click(screen.getByRole('button', { name: 'Google Drive' }));
    expect(await screen.findByText('Connected as ana@example.com.', { exact: false })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Shared drives' }));
    await user.click(await screen.findByRole('button', { name: 'Marketing' }));
    await user.click(await screen.findByRole('checkbox', { name: /Plan.*Google Docs/ }));
    await user.click(screen.getByRole('button', { name: 'Add 2 documents' }));
    expect(choose).toHaveBeenCalledWith([{ provider: 'microsoft', driveId: 'd1', itemId: 'f1', name: 'Budget.xlsx' }, { provider: 'google', driveId: '0A', itemId: 'g1', name: 'Plan' }]);
  });

  it('stays with a drive whose connection has ended, although the other one is connected', async () => {
    mockFetch({
      [`GET ${drives}`]: () => json(200, [status('microsoft', true, 'ana@contoso.com'), status('google', true, 'ana@example.com')]),
      [`GET ${base}/items`]: () => json(409, { code: 'drive_not_connected' }),
    });
    render(<DriveDialog organizationId="o1" chosen={[]} onClose={() => undefined} onChoose={() => undefined} />);
    expect(await screen.findByRole('link', { name: 'Connect Microsoft account' })).toHaveAttribute('href', `${base}/connect`);
    expect(screen.getByRole('button', { name: 'Google Drive' })).toHaveAttribute('aria-pressed', 'false');
  });

  it('sends a message with a document and shows where it opens', async () => {
    const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
    const sent = vi.fn();
    mockFetch({
      ...csrf,
      ...connected,
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, { ...ana, email: 'ana@example.org', emailConfirmed: true, preferences: { uiLanguage: 'en' }, hasPassword: true, externalProviders: [], roles: [], permissions: [] }),
      'GET /api/v1/conversations/c1': () => json(200, {
        conversation: { id: 'c1', type: 'group', scope: 'organization', organizationId: 'o1', title: 'Work', myRole: 'member', muted: false, lastSequence: 0, lastReadSequence: 0, unreadCount: 0, lastActivityAtUtc: '2026-12-01T10:00:00Z' },
        description: null,
        participants: [{ user: ana, role: 'member', joinedAtUtc: '2026-12-01T10:00:00Z', lastDeliveredSequence: 0, lastReadSequence: 0 }],
      }),
      'GET /api/v1/conversations/c1/history': () => json(200, { items: [], nextCursor: null, hasMore: false }),
      [`GET ${base}/items`]: () => page([file('f1', 'Budget.xlsx')]),
      'POST /api/v1/conversations/c1/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as { clientMessageId: string; documents: unknown };
        sent(body.documents);
        return json(201, {
          id: 'm1', sequence: 1, kind: 'message', actor: ana, subject: null, text: null, body: '', createdAtUtc: '2026-12-01T10:01:00Z', version: 1, clientMessageId: body.clientMessageId,
          documents: [{ provider: 'microsoft', name: 'Budget.xlsx', contentType: 'x', size: 1, url: 'https://contoso.sharepoint.com/b' }],
        });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <RealtimeProvider factory={() => new FakeHub().asHub()}>
          <ConversationView conversationId="c1" onChanged={() => undefined} />
        </RealtimeProvider>
      </AuthProvider>,
    );
    await user.click(await screen.findByRole('button', { name: 'Link a document from a company drive' }));
    await user.click(await screen.findByRole('checkbox', { name: /Budget\.xlsx/ }));
    await user.click(screen.getByRole('button', { name: 'Add 1 document' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Send' }));
    const link = await screen.findByRole('link', { name: 'Open Budget.xlsx at Microsoft' });
    expect(link).toHaveAttribute('href', 'https://contoso.sharepoint.com/b');
    expect(sent).toHaveBeenCalledWith([{ provider: 'microsoft', driveId: 'd1', itemId: 'f1' }]);
  });

  it('saves the app registration without ever showing the secret again', async () => {
    const saved = vi.fn();
    const settings = { configured: false, tenantId: null as string | null, clientId: null as string | null, redirectUri: 'https://chat.example.org/api/v1/drives/microsoft/callback' };
    mockFetch({
      ...csrf,
      [`GET ${base}/settings`]: () => json(200, settings),
      [`PUT ${base}/settings`]: (init) => {
        saved(JSON.parse(String(init?.body)));
        return json(200, { ...settings, configured: true, tenantId: 'contoso.com', clientId: 'app' });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationDriveSection organizationId="o1" provider="microsoft" />);
    expect(await screen.findByLabelText('Redirect URI')).toHaveValue(settings.redirectUri);
    await user.type(screen.getByLabelText('Tenant ID or domain'), 'contoso.com');
    await user.type(screen.getByLabelText('Application (client) ID'), 'app');
    await user.type(screen.getByLabelText('Client secret'), 'top');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(screen.getByLabelText('Replace client secret (optional)')).toHaveValue(''));
    expect(saved).toHaveBeenCalledWith({ tenantId: 'contoso.com', clientId: 'app', clientSecret: 'top' });
    // Another tenant needs its own secret.
    await user.type(screen.getByLabelText('Tenant ID or domain'), '.mx');
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
  });
});
