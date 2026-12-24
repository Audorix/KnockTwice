import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch, type Route } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { ChannelPage } from './ChannelPage';
import { ChannelsPage } from './ChannelsPage';
import { SupportPage, supportOrganizations } from './SupportPage';
import { GuestsSection, OrganizationSettingsSection } from './OrganizationBusiness';

const me = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' }, email: 'ana@example.org', emailConfirmed: true, hasPassword: true,
  externalProviders: [], roles: [], permissions: [], preferences: { uiLanguage: 'en' } };
const acme = { id: 'o-1', name: 'Acme', myRole: 'member', createdAtUtc: '2026-11-23T10:00:00Z', myPermissions: [], supportAgent: true, guestsEnabled: true, channelCreation: 'members' };
const channel = (id: string, name: string, joined: boolean, visibility = 'public', extra: Record<string, unknown> = {}) => ({
  id, organizationId: 'o-1', workspaceId: 'w-1', workspaceName: 'General', name, description: null, visibility, memberCount: 2, joined,
  myRole: joined ? 'member' : null, canManage: false, teams: [], createdAtUtc: '2026-11-23T10:00:00Z', lastActivityAtUtc: '2026-11-23T10:00:00Z', ...extra,
});
const signedIn = { 'GET /api/v1/auth/config': () => json(200, authConfig), 'GET /api/v1/users/me': () => json(200, me), 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };

describe('business communication', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('browses a workspace in tabs, filters, restores an archived channel, joins a public channel and accepts a guest invitation', async () => {
    window.history.replaceState(null, '', '/channels');
    const calls: string[] = [];
    let archived = true;
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations': () => json(200, [acme]),
      'GET /api/v1/organizations/o-1/workspaces': () => json(200, [{ id: 'w-1', organizationId: 'o-1', name: 'General', myRole: 'member', createdAtUtc: '2026-11-23T10:00:00Z' }]),
      'GET /api/v1/organizations/o-1/workspaces/w-1/channels': () => json(200, [
        channel('c-1', 'sales', false, 'public', { description: 'Deals and leads', memberCount: 12 }),
        channel('c-2', 'leads', true, 'private', { lastActivityAtUtc: new Date(Date.now() - 5 * 60_000).toISOString() }),
        channel('c-3', 'old-launch', true, 'public', { canManage: true, myRole: 'manager', archivedAtUtc: archived ? '2026-11-23T12:00:00Z' : null }),
      ]),
      'GET /api/v1/guest-invitations': () =>
        json(200, [{ id: 'gi-1', organizationId: 'o-9', organizationName: 'Partner Co', channelId: 'c-9', channelName: 'shared', invitedBy: { id: 'u-x', displayName: 'Xavi', avatar: { initials: 'X' } }, expiresAtUtc: '2026-12-01T00:00:00Z' }]),
      'PUT /api/v1/channels/c-3/archived': (init) => {
        calls.push(`archived ${String(init?.body)}`);
        archived = false;
        return json(200, { channel: channel('c-3', 'old-launch', true), members: [] });
      },
      'POST /api/v1/channels/c-1/join': () => {
        calls.push('join');
        return json(200, { channel: channel('c-1', 'sales', true), members: [] });
      },
      'POST /api/v1/guest-invitations/gi-1/accept': () => {
        calls.push('accept');
        return json(200, { conversationId: 'c-9' });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <ChannelsPage />
      </AuthProvider>,
    );

    expect(await screen.findByText('Xavi invited you to #shared in Partner Co as a guest.')).toBeInTheDocument();
    const sales = (await screen.findByText('sales')).closest('tr')!;
    expect(screen.getByRole('tab', { name: 'All channels 2' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: 'Joined 1' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Discover 1' })).toBeInTheDocument();
    expect(within(sales).getByText('Not joined')).toBeInTheDocument();
    expect(within(sales).getByText('Deals and leads')).toBeInTheDocument();
    expect(within(sales).getByText('12 members')).toBeInTheDocument();
    const leads = screen.getByText('leads').closest('tr')!;
    expect(within(leads).getByText('Private')).toBeInTheDocument();
    expect(within(leads).getByText('5 minutes ago')).toBeInTheDocument();
    expect(within(leads).getByRole('button', { name: 'Open leads' })).toBeInTheDocument();
    expect(screen.queryByText('old-launch')).not.toBeInTheDocument();
    expect(screen.getByText('Showing 2 channels')).toBeInTheDocument();

    // Search and the visibility filter.
    await user.type(screen.getByRole('searchbox', { name: 'Find a channel' }), 'deal');
    expect(screen.getByText('Showing 1 channel')).toBeInTheDocument();
    expect(screen.queryByText('leads')).not.toBeInTheDocument();
    await user.clear(screen.getByRole('searchbox', { name: 'Find a channel' }));
    await user.selectOptions(screen.getByRole('combobox', { name: 'Visibility' }), 'private');
    expect(screen.queryByText('sales')).not.toBeInTheDocument();
    await user.selectOptions(screen.getByRole('combobox', { name: 'Visibility' }), 'all');

    // Archived channels have their own tab; a manager restores one from the "…" menu.
    await user.click(screen.getByRole('tab', { name: 'Archived 1' }));
    const old = screen.getByText('old-launch').closest('tr')!;
    expect(within(old).getByText('Archived')).toBeInTheDocument();
    await user.click(within(old).getByRole('button', { name: 'More actions for old-launch' }));
    await user.click(screen.getByRole('menuitem', { name: 'Restore channel' }));
    expect(calls).toEqual(['archived {"archived":false}']);
    expect(await screen.findByText('No archived channels.')).toBeInTheDocument();
    await user.click(screen.getByRole('tab', { name: 'All channels 3' }));
    calls.length = 0;

    await user.click(within(screen.getByText('sales').closest('tr')!).getByRole('button', { name: 'Join sales' }));
    expect(calls).toEqual(['join']);
    expect(window.location.pathname + window.location.search).toBe('/conversations?id=c-1');

    window.history.replaceState(null, '', '/channels');
    await user.click(screen.getByRole('button', { name: 'Accept' }));
    expect(calls).toEqual(['join', 'accept']);
    expect(window.location.search).toBe('?id=c-9');
  });

  it('opens the organization and workspace of your most recent channel, not simply the first organization', async () => {
    window.history.replaceState(null, '', '/channels');
    const own = { ...acme, id: 'o-0', name: 'Audorix', myRole: 'owner' };
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations': () => json(200, [own, acme]),
      'GET /api/v1/conversations': () => json(200, [
        { id: 'c-old', type: 'channel', organizationId: 'o-1', workspaceId: 'w-1', lastActivityAtUtc: '2026-11-20T10:00:00Z' },
        { id: 'c-new', type: 'channel', organizationId: 'o-1', workspaceId: 'w-2', lastActivityAtUtc: '2026-11-23T10:00:00Z' },
        { id: 'g-1', type: 'group', organizationId: null, workspaceId: null, lastActivityAtUtc: '2026-11-24T10:00:00Z' },
      ]),
      'GET /api/v1/organizations/o-1/workspaces': () => json(200, [
        { id: 'w-1', organizationId: 'o-1', name: 'General', myRole: 'member', createdAtUtc: '2026-11-23T10:00:00Z' },
        { id: 'w-2', organizationId: 'o-1', name: 'Sales', myRole: 'member', createdAtUtc: '2026-11-23T10:00:00Z' },
      ]),
      'GET /api/v1/organizations/o-1/workspaces/w-2/channels': () => json(200, [channel('c-new', 'deals', true)]),
      'GET /api/v1/guest-invitations': () => json(200, []),
    });
    render(
      <AuthProvider>
        <ChannelsPage />
      </AuthProvider>,
    );

    expect(await screen.findByText('deals')).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Organization' })).toHaveValue('o-1');
    expect(screen.getByRole('combobox', { name: 'Workspace' })).toHaveValue('w-2');
  });

  it('creates a channel from the side panel', async () => {
    window.history.replaceState(null, '', '/channels');
    const created: unknown[] = [];
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations': () => json(200, [acme]),
      'GET /api/v1/organizations/o-1/workspaces': () => json(200, [{ id: 'w-1', organizationId: 'o-1', name: 'General', myRole: 'member', createdAtUtc: '2026-11-23T10:00:00Z' }]),
      'GET /api/v1/organizations/o-1/workspaces/w-1/channels': () => json(200, []),
      'GET /api/v1/organizations/o-1/workspaces/w-1/teams': () => json(200, []),
      'GET /api/v1/guest-invitations': () => json(200, []),
      'POST /api/v1/organizations/o-1/workspaces/w-1/channels': (init) => {
        created.push(JSON.parse(String(init?.body)));
        return json(201, { channel: channel('c-7', 'design', true, 'private'), members: [] });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <ChannelsPage />
      </AuthProvider>,
    );

    expect(await screen.findByText('No channels you can see in this workspace yet.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'New channel' }));
    const panel = screen.getByRole('dialog', { name: 'New channel' });
    expect(within(panel).getByText('In the General workspace.')).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'New channel' }));
    const again = screen.getByRole('dialog', { name: 'New channel' });
    await user.type(within(again).getByLabelText('Channel name'), 'design');
    await user.click(within(again).getByRole('radio', { name: /Private/ }));
    await user.click(within(again).getByRole('button', { name: 'Create channel' }));
    expect(created).toEqual([{ name: 'design', description: '', visibility: 'private', teamIds: [] }]);
    expect(window.location.search).toBe('?id=c-7');
  });

  it('creates a partner room from the side panel', async () => {
    window.history.replaceState(null, '', '/channels');
    const created: unknown[] = [];
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations': () => json(200, [acme]),
      'GET /api/v1/organizations/o-1/workspaces': () => json(200, [{ id: 'w-1', organizationId: 'o-1', name: 'General', myRole: 'member', createdAtUtc: '2026-11-23T10:00:00Z' }]),
      'GET /api/v1/organizations/o-1/workspaces/w-1/channels': () => json(200, [channel('c-5', 'suppliers', true, 'private', { partnerRoom: true })]),
      'GET /api/v1/organizations/o-1/workspaces/w-1/teams': () => json(200, []),
      'GET /api/v1/guest-invitations': () => json(200, []),
      'POST /api/v1/organizations/o-1/workspaces/w-1/channels': (init) => {
        created.push(JSON.parse(String(init?.body)));
        return json(201, { channel: channel('c-8', 'launch', true, 'private', { partnerRoom: true }), members: [] });
      },
    });
    const user = userEvent.setup();
    render(<AuthProvider><ChannelsPage /></AuthProvider>);

    const row = (await screen.findByText('suppliers')).closest('tr')!;
    expect(within(row).getByText('Partner room')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'New channel' }));
    const panel = screen.getByRole('dialog', { name: 'New channel' });
    await user.type(within(panel).getByLabelText('Channel name'), 'launch');
    await user.click(within(panel).getByRole('radio', { name: /Partner room/ }));
    await user.click(within(panel).getByRole('button', { name: 'Create channel' }));
    expect(created).toEqual([{ name: 'launch', description: '', visibility: 'private', teamIds: [], partnerRoom: true }]);
  });

  it('lets the managers of a partner room invite, extend and remove guests and change the host', async () => {
    window.history.replaceState(null, '', '/channel?id=c-5');
    const calls: [string, unknown?][] = [];
    const body = (init?: RequestInit) => JSON.parse(String(init?.body)) as unknown;
    const person = (id: string, displayName: string) => ({ id, displayName, avatar: { initials: displayName[0] } });
    const room = (hostUserId = 'u-ana', guests = true) => ({
      channel: channel('c-5', 'suppliers', true, 'private', { partnerRoom: true, hostUserId, canManage: true, myRole: 'manager' }),
      members: [
        { user: person('u-ana', 'Ana'), role: 'manager', joinedAtUtc: '2026-11-23T10:00:00Z' },
        { user: person('u-ben', 'Ben'), role: 'member', joinedAtUtc: '2026-11-23T10:00:00Z' },
        ...(guests ? [{ user: person('u-gina', 'Gina'), role: 'guest', joinedAtUtc: '2026-11-23T10:00:00Z', accessExpiresAtUtc: '2027-03-01T12:00:00Z' }] : []),
      ],
    });
    let guests = true;
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations/o-1': () => json(200, acme),
      'GET /api/v1/organizations/o-1/workspaces/w-1/members': () => json(200, []),
      'GET /api/v1/organizations/o-1/workspaces/w-1/teams': () => json(200, []),
      'GET /api/v1/channels/c-5': () => json(200, room('u-ana', guests)),
      'GET /api/v1/channels/c-5/guests/invitations': () => json(200, [{ id: 'gi-2', email: 'typo@partner.example', channelId: 'c-5', channelName: 'suppliers',
        invitedBy: null, createdAtUtc: '2026-12-01T00:00:00Z', expiresAtUtc: '2026-12-15T00:00:00Z', accessDays: 30 }]),
      'POST /api/v1/organizations/o-1/guests/invitations': (init) => { calls.push(['invite', body(init)]); return json(201, {}); },
      'DELETE /api/v1/organizations/o-1/guests/invitations/gi-2': () => { calls.push(['withdraw']); return new Response(null, { status: 204 }); },
      'PUT /api/v1/channels/c-5/guests/u-gina': (init) => { calls.push(['extend', body(init)]); return json(200, room()); },
      'DELETE /api/v1/channels/c-5/members/u-gina': () => { calls.push(['remove']); guests = false; return new Response(null, { status: 204 }); },
      'PUT /api/v1/channels/c-5/host': (init) => { calls.push(['host', body(init)]); return json(200, room('u-ben', false)); },
    });
    const user = userEvent.setup();
    render(<AuthProvider><ChannelPage /></AuthProvider>);

    expect(await screen.findByText('Host: Ana')).toBeInTheDocument();
    expect(screen.queryByLabelText('Who can find it')).not.toBeInTheDocument();
    const section = screen.getByRole('region', { name: 'Guests' });
    expect(within(section).getByText(/They do not see other channels/)).toBeInTheDocument();
    expect(within(section).getByText(/Access expires 3\/1\/2027/)).toBeInTheDocument();
    expect(await within(section).findByText(/30 days of access/)).toBeInTheDocument();

    await user.type(within(section).getByLabelText(/Email/), 'new@partner.example');
    expect(within(section).getByLabelText('Access for')).toHaveValue('90');
    await user.selectOptions(within(section).getByLabelText('Access for'), '7 days');
    await user.click(within(section).getByRole('button', { name: 'Invite a guest' }));
    await user.click(within(section).getByRole('button', { name: 'Withdraw the invitation to typo@partner.example' }));
    await user.selectOptions(within(section).getByLabelText('Change how long Gina has access'), '365 days from now');
    expect(await within(section).findByText('The end date for Gina was changed.')).toBeInTheDocument();

    await user.click(within(section).getByRole('button', { name: 'Remove Gina' }));
    await user.click(within(await screen.findByRole('alertdialog', { name: 'Remove Gina from this room?' })).getByRole('button', { name: /Remove/ }));
    expect(await within(section).findByText('No guests.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Make Ben the host' }));
    expect(await screen.findByText('Host: Ben')).toBeInTheDocument();
    expect(calls).toEqual([
      ['invite', { channelId: 'c-5', email: 'new@partner.example', accessDays: 7 }], ['withdraw'], ['extend', { accessDays: 365 }], ['remove'], ['host', { userId: 'u-ben' }],
    ]);
  });

  it('lists guests with the end date of each room', async () => {
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations/o-1/guests': () => json(200, [{ user: { id: 'u-gina', displayName: 'Gina', avatar: { initials: 'G' } }, joinedAtUtc: '2026-11-23T10:00:00Z',
        accessExpiresAtUtc: '2027-03-01T12:00:00Z', channels: [{ id: 'c-5', name: 'suppliers', accessExpiresAtUtc: '2027-01-02T12:00:00Z' }, { id: 'c-6', name: 'launch', accessExpiresAtUtc: '2027-03-01T12:00:00Z' }] }]),
      'GET /api/v1/organizations/o-1/guests/invitations': () => json(200, []),
    });
    render(<GuestsSection organizationId="o-1" />);
    expect((await screen.findByRole('link', { name: '#suppliers' })).parentElement).toHaveTextContent('Access expires 1/2/2027');
    expect(screen.getByRole('link', { name: '#launch' }).parentElement).toHaveTextContent('Access expires 3/1/2027');
  });

  it('works the support inbox: tabs, search, notes, replies and status', async () => {
    window.history.replaceState(null, '', '/support');
    const calls: string[] = [];
    let status = 'open';
    const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
    const emma = { id: 'v-emma', displayName: 'Emma Miller', avatar: { initials: 'EM' } };
    const conversation = (id: string, name: string, extra: Record<string, unknown> = {}) => ({
      conversationId: id, visitorName: name, widgetId: 'wg-1', widgetName: 'Website chat', status, assignedTo: null, participating: false,
      unreadCount: 0, createdAtUtc: new Date(Date.now() - 20 * 60_000).toISOString(), lastActivityAtUtc: new Date().toISOString(), subject: null,
      ...(id === 'cv-1' ? { caseNumber: 12, replyEmail: 'emma@example.org' } : {}), ...extra,
    });
    let emmaClaimed = false;
    const items = () => [
      { conversation: conversation('cv-1', 'Emma Miller', { subject: 'Unable to upload a document', unreadCount: 1, ...(emmaClaimed ? { assignedTo: ana, participating: true } : {}) }), title: 'Unable to upload a document',
        lastMessage: { text: 'It stops at 80% every time.', fromCustomer: true, sentAtUtc: new Date(Date.now() - 12 * 60_000).toISOString() } },
      { conversation: conversation('cv-2', 'James Wilson', { assignedTo: ana, widgetName: 'In-app', isTest: true }), title: 'Invite link has expired',
        lastMessage: { text: 'Could you send me a new invitation?', fromCustomer: true, sentAtUtc: new Date(Date.now() - 18 * 60_000).toISOString() } },
    ];
    const page = () => json(200, { items: items(), total: 2, counts: { open: 2, pending: 3, closed: 10, all: 15, unassignedOpen: emmaClaimed ? 0 : 1 } });
    const entry = (id: string, sequence: number, actor: typeof ana, body: string) => ({
      id, sequence, kind: 'message', actor, subject: null, text: null, body, createdAtUtc: new Date(Date.now() - (30 - sequence) * 60_000).toISOString(), attachments: [],
    });
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations': () => json(200, [acme]),
      'GET /api/v1/organizations/o-1/members': () =>
        json(200, { members: [{ user: ana, role: 'member', joinedAtUtc: '2026-11-23T10:00:00Z', supportAgent: true }], pendingInvitations: null }),
      'GET /api/v1/organizations/o-1/support/inbox?status=open&skip=0&take=20': () => page(),
      'GET /api/v1/organizations/o-1/support/inbox?status=open&skip=0&take=20&assignment=unassigned': () =>
        json(200, { items: emmaClaimed ? [] : [items()[0]], total: emmaClaimed ? 0 : 1, counts: { open: emmaClaimed ? 0 : 1, pending: 0, closed: 0, all: emmaClaimed ? 0 : 1, unassignedOpen: emmaClaimed ? 0 : 1 } }),
      'GET /api/v1/organizations/o-1/support/inbox?status=open&skip=0&take=20&q=upload': () => {
        calls.push('search');
        return page();
      },
      'GET /api/v1/organizations/o-1/support/inbox?status=open&skip=0&take=20&assignment=unassigned&q=upload': () => {
        calls.push('search');
        return json(200, { items: [items()[0]], total: 1, counts: { open: 1, pending: 0, closed: 0, all: 1, unassignedOpen: 1 } });
      },
      'GET /api/v1/support/conversations/cv-1/history': () =>
        json(200, { items: [entry('e-1', 2, emma, 'Hi! The upload stops at 80%.'), entry('e-2', 3, ana, 'Which browser are you using?')], nextCursor: null, hasMore: false }),
      'GET /api/v1/support/conversations/cv-1/notes': () =>
        json(200, [{ id: 'n-1', conversationId: 'cv-1', author: ana, body: 'Checking the upload logs.', createdAtUtc: new Date(Date.now() - 26 * 60_000).toISOString() }]),
      'GET /api/v1/attachments/limits': () => json(200, { maxFileSize: 10485760, maxPerMessage: 10, allowedExtensions: ['pdf', 'png'] }),
      'POST /api/v1/support/conversations/cv-1/notes': (init) => {
        calls.push(`note ${String(init?.body)}`);
        return json(201, { id: 'n-2', conversationId: 'cv-1', author: ana, body: 'Asked engineering.', createdAtUtc: new Date().toISOString() });
      },
      'POST /api/v1/support/conversations/cv-1/join': () => {
        calls.push('join');
        return json(200, conversation('cv-1', 'Emma Miller', { participating: true }));
      },
      'POST /api/v1/support/conversations/cv-1/claim': () => {
        calls.push('claim');
        emmaClaimed = true;
        return json(200, conversation('cv-1', 'Emma Miller', { assignedTo: ana, participating: true }));
      },
      'POST /api/v1/conversations/cv-1/messages': (init) => {
        calls.push(`reply ${JSON.parse(String(init?.body)).body as string}`);
        return json(201, entry('e-3', 4, ana, 'Try a smaller file.'));
      },
      'PUT /api/v1/support/conversations/cv-1/status': (init) => {
        calls.push(`status ${String(init?.body)}`);
        status = 'closed';
        return json(200, conversation('cv-1', 'Emma Miller'));
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <SupportPage />
      </AuthProvider>,
    );

    // The list: counts on the tabs, subject, preview, channel and assignment.
    expect(await screen.findByRole('heading', { name: '2 open conversations' })).toBeInTheDocument();
    expect(screen.getByRole('tab', { name: 'Open 2' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getByRole('tab', { name: 'Pending 3' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Unassigned queue 1' })).toBeInTheDocument();
    const james = screen.getByText('James Wilson').closest('button')!;
    expect(within(james).getByText('Invite link has expired')).toBeInTheDocument();
    expect(within(james).getByText('In-app')).toBeInTheDocument();
    expect(within(james).getByText('Assigned to you')).toBeInTheDocument();
    let emmaRow = screen.getByText('Emma Miller').closest('button')!;
    expect(within(emmaRow).getByText('Unassigned')).toBeInTheDocument();
    expect(within(emmaRow).getByText('12 min')).toBeInTheDocument();
    expect(within(emmaRow).getByText('#12')).toBeInTheDocument();
    expect(screen.getByText('Showing 2 of 2')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Unassigned queue 1' }));
    expect(screen.getByRole('button', { name: 'Unassigned queue 1' })).toHaveAttribute('aria-pressed', 'true');
    expect(await screen.findByText('Showing 1 of 1')).toBeInTheDocument();
    expect(screen.queryByText('James Wilson')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Take the conversation with Emma Miller' }));
    await vi.waitFor(() => expect(calls).toContain('claim'));
    expect(await screen.findByRole('heading', { name: '0 open conversations' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Unassigned queue 0' }));
    expect(await screen.findByText('Showing 2 of 2')).toBeInTheDocument();
    emmaRow = screen.getByText('Emma Miller').closest('button')!;
    expect(within(emmaRow).getByText('Assigned to you')).toBeInTheDocument();

    await user.type(screen.getByRole('searchbox', { name: 'Search support conversations' }), 'upload{Enter}');
    await vi.waitFor(() => expect(calls).toContain('search'));

    // The conversation: customer and team messages with the internal note between them.
    await user.click(emmaRow);
    expect(window.location.search).toBe('?org=o-1&id=cv-1');
    expect(await screen.findByRole('heading', { name: 'Unable to upload a document' })).toBeInTheDocument();
    expect(await screen.findByText('Hi! The upload stops at 80%.')).toBeInTheDocument();
    expect(screen.getByText('Checking the upload logs.')).toBeInTheDocument();
    expect(screen.getByText('#12 · Emma Miller · Website chat')).toBeInTheDocument();
    // Phase 57: a test conversation from the widget settings is marked.
    expect(screen.getAllByTitle('Started from the widget settings to try the widget.')[0]).toHaveTextContent('Test');
    expect(screen.getByRole('link', { name: 'emma@example.org' })).toHaveAttribute('href', 'mailto:emma@example.org');

    // An internal note goes to the team only; a reply joins the conversation first.
    await user.click(screen.getByRole('tab', { name: 'Internal note' }));
    expect(screen.getByText('Notes are only visible to your team.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Note for your team'), 'Asked engineering.');
    await user.click(screen.getByRole('button', { name: 'Add note' }));
    await vi.waitFor(() => expect(calls).toContain('note {"body":"Asked engineering."}'));
    await user.click(screen.getByRole('tab', { name: 'Reply' }));
    await user.type(screen.getByLabelText('Reply to Emma'), 'Try a smaller file.');
    await user.click(screen.getByRole('button', { name: 'Send reply' }));
    await vi.waitFor(() => expect(calls).toContain('reply Try a smaller file.'));
    expect(calls.indexOf('claim')).toBeLessThan(calls.indexOf('reply Try a smaller file.'));

    await user.click(screen.getByRole('button', { name: 'Mark resolved' }));
    await vi.waitFor(() => expect(calls).toContain('status {"status":"closed"}'));

    // Only agents and administrators work an inbox.
    expect(supportOrganizations([{ ...acme, supportAgent: false } as never, { ...acme, id: 'o-2', supportAgent: false, myPermissions: ['organization.manage'] } as never])
      .map((o) => o.id)).toEqual(['o-2']);
  });

  it('reports a lost claim with the current owner, and transfers with a handoff note', async () => {
    window.history.replaceState(null, '', '/support');
    const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
    const bob = { id: 'u-bob', displayName: 'Bob', avatar: { initials: 'B' } };
    const calls: string[] = [];
    let emmaOwner: typeof ana | null = null; // Bob takes Emma's case just before Ana tries
    let jamesOwner: typeof ana | null = ana;
    const conversation = (id: string, name: string, owner: typeof ana | null) => ({
      conversationId: id, visitorName: name, widgetId: 'wg-1', widgetName: 'Website chat', status: 'open', assignedTo: owner, participating: owner?.id === 'u-ana',
      unreadCount: 0, createdAtUtc: new Date(Date.now() - 20 * 60_000).toISOString(), lastActivityAtUtc: new Date().toISOString(), subject: null,
    });
    const page = () => {
      calls.push('inbox');
      return json(200, {
        items: [
          { conversation: conversation('cv-1', 'Emma Miller', emmaOwner), title: 'Refund', lastMessage: null },
          { conversation: conversation('cv-2', 'James Wilson', jamesOwner), title: 'Invoice', lastMessage: null },
        ],
        total: 2, counts: { open: 2, pending: 0, closed: 0, all: 2, unassignedOpen: emmaOwner ? 0 : 1 },
      });
    };
    mockFetch({
      ...signedIn,
      'GET /api/v1/organizations': () => json(200, [acme]),
      'GET /api/v1/organizations/o-1/members': () => json(200, {
        members: [ana, bob].map((user) => ({ user, role: 'member', joinedAtUtc: '2026-11-23T10:00:00Z', supportAgent: true })), pendingInvitations: null }),
      'GET /api/v1/organizations/o-1/support/inbox?status=open&skip=0&take=20': () => page(),
      'POST /api/v1/support/conversations/cv-1/claim': () => {
        emmaOwner = bob;
        return json(409, { title: 'Conflict', status: 409, code: 'support_case_already_claimed' });
      },
      'GET /api/v1/support/conversations/cv-2/history': () => json(200, { items: [], nextCursor: null, hasMore: false }),
      'GET /api/v1/support/conversations/cv-2/notes': () => json(200, []),
      'GET /api/v1/attachments/limits': () => json(200, { maxFileSize: 10485760, maxPerMessage: 10, allowedExtensions: ['pdf'] }),
      'PUT /api/v1/support/conversations/cv-2/assignee': (init) => {
        calls.push(`assign ${String(init?.body)}`);
        jamesOwner = bob;
        return json(200, conversation('cv-2', 'James Wilson', bob));
      },
    });
    const user = userEvent.setup();
    render(<AuthProvider><SupportPage /></AuthProvider>);

    // Bob took Emma's case a moment earlier: Ana is told, and the list shows Bob as the owner.
    expect(await screen.findByRole('heading', { name: '2 open conversations' })).toBeInTheDocument();
    const inboxLoads = calls.filter((c) => c === 'inbox').length;
    await user.click(screen.getByRole('button', { name: 'Take the conversation with Emma Miller' }));
    expect(await screen.findByText('Someone else has already taken this conversation. It now shows who has it.')).toBeInTheDocument();
    await vi.waitFor(() => expect(calls.filter((c) => c === 'inbox').length).toBeGreaterThan(inboxLoads));
    expect(await within(screen.getByText('Emma Miller').closest('button')!).findByText('Bob')).toBeInTheDocument();

    // Ana hands her own case to Bob with a note, guarded by who she saw as the owner.
    await user.click(screen.getByText('James Wilson').closest('button')!);
    const assignee = await screen.findByRole('combobox', { name: 'Assigned to' });
    await user.selectOptions(assignee, 'u-bob');
    const dialog = screen.getByRole('alertdialog', { name: 'Transfer to Bob?' });
    await user.type(within(dialog).getByLabelText('Handoff note (optional, internal)'), 'Invoice reissued; waiting for approval.');
    await user.click(within(dialog).getByRole('button', { name: 'Transfer' }));
    await vi.waitFor(() => expect(calls).toContain(
      'assign {"assigneeId":"u-bob","expectedAssigneeId":"u-ana","note":"Invoice reissued; waiting for approval."}'));
    expect(screen.queryByRole('alertdialog', { name: 'Transfer to Bob?' })).not.toBeInTheDocument();
  });

  it('keeps the preferred desktop chat layout and drafts through stacked fallback and resize', async () => {
    window.history.replaceState(null, '', '/support');
    localStorage.clear();
    let workspaceWidth = 1450;
    const originalMatchMedia = window.matchMedia;
    Object.defineProperty(window, 'matchMedia', { configurable: true, value: () => ({ matches: true, addListener: () => undefined, removeListener: () => undefined, addEventListener: () => undefined, removeEventListener: () => undefined }) });
    const originalRect = HTMLElement.prototype.getBoundingClientRect;
    HTMLElement.prototype.getBoundingClientRect = function () {
      if (this.classList?.contains('cx-support-chat-workspace')) return { x: 0, y: 0, width: workspaceWidth, height: 820, top: 0, left: 0, right: workspaceWidth, bottom: 820, toJSON: () => ({}) } as DOMRect;
      return originalRect.call(this);
    };

    const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
    const names = ['Diego Fernández', 'Noah Díaz', 'Emma Martin', 'Rafael Rossi'];
    const ids = ['desk-1', 'desk-2', 'desk-3', 'desk-4'];
    const routedActions: string[] = [];
    const items = names.map((name, index) => ({
      conversation: {
        conversationId: ids[index], visitorName: name, widgetId: 'wg-1', widgetName: 'Website chat', status: 'open',
        assignedTo: ana, participating: true, unreadCount: 0, createdAtUtc: '2026-11-27T10:00:00Z', lastActivityAtUtc: '2026-11-27T10:01:00Z', subject: `Question from ${name}`,
      },
      title: `Question from ${name}`,
      lastMessage: { text: `Message from ${name}`, fromCustomer: true, sentAtUtc: '2026-11-27T10:01:00Z' },
    }));
    const page = (list = items) => json(200, { items: list, total: list.length, counts: { open: 4, pending: 3, closed: 0, all: 7, unassignedOpen: 2 } });
    const history = { items: [{ id: 'event-1', sequence: 1, kind: 'message', actor: ana, subject: null, text: null, body: 'How can I help?', createdAtUtc: '2026-11-27T10:00:00Z', attachments: [] }], nextCursor: null, hasMore: false };
    const routes: Record<string, Route> = {
      ...signedIn,
      'GET /api/v1/organizations': () => json(200, [acme]),
      'GET /api/v1/organizations/o-1/members': () => json(200, { members: [{ user: ana, role: 'member', joinedAtUtc: '2026-11-23T10:00:00Z', supportAgent: true }], pendingInvitations: null }),
      'GET /api/v1/organizations/o-1/support/inbox?status=open&skip=0&take=20&mine=true&assignment=assigned': () => page(),
      'GET /api/v1/organizations/o-1/support/inbox?status=all&skip=0&take=100&mine=true&assignment=assigned&sort=newest': () => page(),
      'GET /api/v1/organizations/o-1/support/inbox?status=open&skip=0&take=1&mine=true&assignment=assigned&sort=newest': () => page(),
      'GET /api/v1/organizations/o-1/support/inbox?status=all&skip=0&take=1&sort=newest': () => page(),
      'GET /api/v1/attachments/limits': () => json(200, { maxFileSize: 10485760, maxPerMessage: 10, allowedExtensions: ['pdf', 'png'] }),
    };
    for (const id of ids) {
      routes[`GET /api/v1/support/conversations/${id}/history`] = () => json(200, history);
      routes[`GET /api/v1/support/conversations/${id}/notes`] = () => json(200, []);
    }
    routes['POST /api/v1/support/conversations/desk-2/notes'] = (init) => {
      routedActions.push(`note:${JSON.parse(String(init?.body)).body as string}`);
      return json(201, { id: 'note-2', conversationId: 'desk-2', author: ana, body: 'Note routed to Noah', createdAtUtc: '2026-11-27T10:05:00Z' });
    };
    routes['POST /api/v1/conversations/desk-2/messages'] = (init) => {
      routedActions.push(`reply:${JSON.parse(String(init?.body)).body as string}`);
      return json(201, { id: 'reply-2', sequence: 3, kind: 'message', actor: ana, subject: null, text: null, body: 'Reply routed to Noah', createdAtUtc: '2026-11-27T10:06:00Z', attachments: [] });
    };
    mockFetch(routes);
    const user = userEvent.setup();
    try {
      render(<AuthProvider><SupportPage /></AuthProvider>);
      await vi.waitFor(() => expect(document.querySelectorAll('.cx-support-chat-pane.is-visible')).toHaveLength(4));
      expect(screen.getByRole('button', { name: 'Show 4 chats', pressed: true })).toBeInTheDocument();
      expect(screen.getByText('2', { selector: '.cx-support-queue-count' })).toBeInTheDocument();
      const reply = screen.getByLabelText('Reply to Diego');
      await user.type(reply, 'Keep this draft while the layout changes');
      // Phase 64: the reply is also kept in this browser, so a reload does not lose it.
      expect(Object.keys(localStorage).some((key) => key.startsWith('chatx.draft.support.') && localStorage.getItem(key)!.includes('Keep this draft'))).toBe(true);

      workspaceWidth = 1000;
      await user.click(screen.getByRole('button', { name: 'Expand inbox' }));
      await vi.waitFor(() => expect(screen.getByText('Showing 2 stacked')).toBeInTheDocument());
      expect(document.querySelectorAll('.cx-support-chat-pane.is-visible')).toHaveLength(2);
      expect(screen.getByLabelText('Reply to Diego')).toHaveValue('Keep this draft while the layout changes');
      const noahPane = document.querySelectorAll('.cx-support-chat-pane.is-visible')[1] as HTMLElement;
      await user.click(within(noahPane).getByRole('tab', { name: 'Internal note' }));
      await user.type(within(noahPane).getByLabelText('Note for your team'), 'Note routed to Noah');
      await user.click(within(noahPane).getByRole('button', { name: 'Add note' }));
      await vi.waitFor(() => expect(routedActions).toContain('note:Note routed to Noah'));
      await user.click(within(noahPane).getByRole('tab', { name: 'Reply' }));
      await user.type(within(noahPane).getByLabelText('Reply to Noah'), 'Reply routed to Noah');
      await user.click(within(noahPane).getByRole('button', { name: 'Send reply' }));
      await vi.waitFor(() => expect(routedActions).toContain('reply:Reply routed to Noah'));
      expect(screen.getByLabelText('Reply to Diego')).toHaveValue('Keep this draft while the layout changes');

      workspaceWidth = 1200;
      window.dispatchEvent(new Event('resize'));
      await vi.waitFor(() => expect(document.querySelectorAll('.cx-support-chat-pane.is-visible')).toHaveLength(4));
      expect(screen.queryByText('Showing 2 stacked')).not.toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: 'Show 2 chats' }));
      await vi.waitFor(() => expect(document.querySelectorAll('.cx-support-chat-pane.is-visible')).toHaveLength(2));
      workspaceWidth = 1000;
      window.dispatchEvent(new Event('resize'));
      expect(await screen.findByText('Showing 2 stacked')).toBeInTheDocument();
      expect(screen.getByRole('button', { name: 'Show 2 chats', pressed: true })).toBeInTheDocument();
      workspaceWidth = 1200;
      window.dispatchEvent(new Event('resize'));
      await vi.waitFor(() => expect(screen.queryByText('Showing 2 stacked')).not.toBeInTheDocument());
      expect(screen.getByLabelText('Reply to Diego')).toHaveValue('Keep this draft while the layout changes');
    } finally {
      HTMLElement.prototype.getBoundingClientRect = originalRect;
      Object.defineProperty(window, 'matchMedia', { configurable: true, value: originalMatchMedia });
    }
  });

  it('changes organization-specific settings', async () => {
    const saved: unknown[] = [];
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'PUT /api/v1/organizations/o-1/settings': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        saved.push(body);
        return json(200, { ...acme, ...body });
      },
    });
    let current = { ...acme, myPermissions: ['organization.manage'] } as never as Parameters<typeof OrganizationSettingsSection>[0]['organization'];
    const user = userEvent.setup();
    const { rerender } = render(<OrganizationSettingsSection organization={current} onSaved={(o) => (current = o)} />);

    await user.click(screen.getByRole('switch', { name: 'Allow guests' }));
    rerender(<OrganizationSettingsSection organization={current} onSaved={(o) => (current = o)} />);
    expect(screen.getByRole('switch', { name: 'Allow guests' })).not.toBeChecked();
    await user.selectOptions(screen.getByLabelText('Who can create channels'), 'administrators');
    expect(saved).toEqual([{ guestsEnabled: false }, { channelCreation: 'administrators' }]);
  });
});
