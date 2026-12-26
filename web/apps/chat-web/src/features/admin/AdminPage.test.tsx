import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { AdminPage, StorageMigrationDryRun } from './AdminPage';

const allPermissions = [
  'installation.read', 'installation.manage', 'installation.demo_data', 'users.read', 'users.manage', 'organizations.read', 'organizations.manage', 'audit.read',
  'roles.read', 'roles.manage', 'permissions.read', 'permissions.manage', 'groups.read', 'groups.manage', 'providers.read', 'providers.manage', 'settings.read', 'settings.manage',
];
const me = (permissions: string[], roles: string[]) => ({
  id: 'u-admin', displayName: 'Admin', avatar: { initials: 'A' }, email: 'admin@example.org', emailConfirmed: true, hasPassword: true,
  externalProviders: [], roles, permissions, preferences: { uiLanguage: 'en' },
});
const ana = (disabled: boolean) => ({
  id: 'u-ana', email: 'ana@example.org', displayName: 'Ana', initials: 'A', emailConfirmed: true, disabled, lockedOut: false, roles: [],
  createdAtUtc: '2026-11-20T10:00:00Z', lastSignInAtUtc: '2026-11-22T10:00:00Z', activeSessions: disabled ? 0 : 2, organizations: 1,
});

const settings = [
  { key: 'PrivateChats:Enabled', group: 'features', kind: 'boolean', value: true, source: 'appsettings', locked: false, min: null, max: null, choices: null },
  { key: 'Conversations:MaxGroupParticipants', group: 'limits', kind: 'integer', value: 300, source: 'environment', locked: true, min: 2, max: 10000, choices: null },
];

describe('AdminPage', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  afterEach(() => vi.unstubAllGlobals());

  it('offers source cleanup only after the rollback window and reports what was removed', async () => {
    const job = (overrides: Record<string, unknown>) => ({
      id: 'job-1', sourceProvider: 'Local', destinationProvider: 'S3', state: 'CutoverComplete', totalFiles: 3, copiedFiles: 3, failedFiles: 0,
      skippedFiles: 0, pendingFiles: 0, createdAtUtc: '2026-11-20T10:00:00Z', updatedAtUtc: '2026-11-21T10:00:00Z', lastError: null,
      sourceCleanupAvailableAtUtc: null, sourceDeletedFiles: 0, sourceKeptFiles: 0, sourceCleanupFailedFiles: 0, ...overrides,
    });
    let current = job({ sourceCleanupAvailableAtUtc: '2999-01-01T00:00:00Z' });
    const cleaned: string[] = [];
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/storage-migrations': () => json(200, [current]),
      'POST /api/v1/admin/storage-migrations/job-1/clean-up-source': () => {
        cleaned.push('job-1');
        current = job({ state: 'SourceCleanedWithWarnings', sourceDeletedFiles: 2, sourceKeptFiles: 1 });
        return json(200, current);
      },
    });
    const confirm = vi.fn(() => true);
    vi.stubGlobal('confirm', confirm);
    const user = userEvent.setup();
    const { unmount } = render(<StorageMigrationDryRun canManage activeProvider="S3" />);

    // During the rollback window the copies are kept and the action is disabled.
    expect(await screen.findByText(/kept for rollback until/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Remove copies from Local' })).toBeDisabled();
    unmount();

    current = job({ sourceCleanupAvailableAtUtc: '2026-11-22T10:00:00Z' });
    render(<StorageMigrationDryRun canManage activeProvider="S3" />);
    expect(await screen.findByText(/The rollback window has ended/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Remove copies from Local' }));
    expect(confirm).toHaveBeenCalledOnce();
    expect(cleaned).toEqual(['job-1']);
    expect(await screen.findByText(/2 removed · 1 kept · 0 failed/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Remove copies from Local' })).not.toBeInTheDocument();
  });

  it('names the files a copy job could not copy and says they stay on the source', async () => {
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/storage-migrations': () => json(200, [{
        id: 'job-2', sourceProvider: 'Local', destinationProvider: 'AzureBlob', state: 'CompletedWithErrors', totalFiles: 30, copiedFiles: 27, failedFiles: 3,
        skippedFiles: 0, pendingFiles: 0, createdAtUtc: '2026-12-01T10:00:00Z', updatedAtUtc: '2026-12-01T10:05:00Z', lastError: null,
        sourceCleanupAvailableAtUtc: null, sourceDeletedFiles: 0, sourceKeptFiles: 0, sourceCleanupFailedFiles: 0,
        failedItems: [
          { attachmentId: 'a-1', fileName: 'contract.pdf', size: 2048, attempts: 5, error: 'IOException: destination_verification_failed' },
          { attachmentId: 'a-2', fileName: 'photo.png', size: 4096, attempts: 5, error: null },
        ],
      }]),
    });
    render(<StorageMigrationDryRun canManage activeProvider="Local" />);

    expect(await screen.findByText('Files not copied (3)')).toBeInTheDocument();
    expect(screen.getByText('contract.pdf')).toBeInTheDocument();
    expect(screen.getByText(/destination_verification_failed/)).toBeInTheDocument();
    expect(screen.getByText('photo.png')).toBeInTheDocument();
    expect(screen.getByText('and 1 more')).toBeInTheDocument();
    expect(screen.getByText(/These files stay on Local and are still served from there/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Switch to/ })).not.toBeInTheDocument();
  });

  it('lets an administrator disable a user after confirming', async () => {
    window.history.replaceState(null, '', '/admin?tab=users');
    const calls: string[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(allPermissions, ['InstallationAdministrator'])),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/users?filter=all&skip=0&take=8': () => json(200, { items: [ana(false)], total: 1 }),
      'GET /api/v1/admin/users?filter=disabled&skip=0&take=8': () => {
        calls.push('filtered');
        return json(200, { items: [], total: 0 });
      },
      'GET /api/v1/admin/users/u-ana/access-review?scope=installation': () => json(200, {
        userId: 'u-ana', scope: 'installation', organizationId: null, workspaceId: null,
        groups: [{ id: 'g-review', name: 'Directory Reviewers', scope: 'installation', roles: ['User directory reader'] }],
        permissions: [{ key: 'users.read', outcome: 'allowed', source: 'group_allow', decisions: ['Directory Reviewers / User directory reader: allow'] }],
      }),
      'GET /api/v1/admin/users/u-ana/access-review-contexts': () => json(200, [
        { scope: 'installation', organizationId: null, workspaceId: null, name: 'Installation' },
        { scope: 'organization', organizationId: 'org-a', workspaceId: null, name: 'Acme' },
      ]),
      'GET /api/v1/admin/users/u-ana/access-review?scope=organization&organizationId=org-a': () => json(200, {
        userId: 'u-ana', scope: 'organization', organizationId: 'org-a', workspaceId: null,
        groups: [{ id: 'g-org', name: 'Organization Reviewers', scope: 'organization', roles: ['Member Support'] }],
        permissions: [{ key: 'support.access', outcome: 'allowed', source: 'group_allow', decisions: ['organization / Organization Reviewers / Member Support: allow'] }],
      }),
      'POST /api/v1/admin/users/u-ana/disable': () => {
        calls.push('disable');
        return json(200, ana(true));
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    const row = (await screen.findByText('ana@example.org')).closest('tr')!;
    expect(screen.getByRole('heading', { name: 'Users 1' })).toBeInTheDocument();
    expect(within(row).getByText('Enabled')).toBeInTheDocument();
    expect(within(row).getByTitle('2 active sessions')).toHaveTextContent('2');
    expect(screen.getByText('Showing 1–1 of 1 user')).toBeInTheDocument();

    // The "…" menu: disable after confirming.
    await user.click(within(row).getByRole('button', { name: 'More actions for Ana' }));
    expect(screen.getByRole('menuitem', { name: 'View details' })).toBeInTheDocument();
    await user.click(screen.getByRole('menuitem', { name: 'Disable account' }));
    // A dialog asks first (not the browser's confirm box); Cancel has focus.
    const dialog = screen.getByRole('alertdialog', { name: 'Disable Ana?' });
    expect(within(dialog).getByRole('button', { name: 'Cancel' })).toHaveFocus();
    expect(calls).toEqual([]);
    await user.click(within(dialog).getByRole('button', { name: 'Disable account' }));
    expect(await within(row).findByText('Disabled')).toBeInTheDocument();
    await user.click(within(row).getByRole('button', { name: 'More actions for Ana' }));
    expect(screen.getByRole('menuitem', { name: 'Enable account' })).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(calls).toEqual(['disable']);

    // Users are not assigned roles from their details panel.
    await user.click(within(row).getByRole('button', { name: 'Manage Ana' }));
    const panel = screen.getByRole('dialog', { name: 'Details of Ana' });
    expect(within(panel).queryByRole('switch')).not.toBeInTheDocument();
    await user.click(within(panel).getByRole('button', { name: 'Review effective access' }));
    expect(await within(panel).findByText('Directory Reviewers')).toBeInTheDocument();
    expect(within(panel).getByText('Directory Reviewers / User directory reader: allow')).toBeInTheDocument();
    await user.selectOptions(within(panel).getByRole('combobox', { name: 'Review scope' }), 'organization:org-a:');
    expect(await within(panel).findByText('Organization Reviewers')).toBeInTheDocument();
    expect(within(panel).getByText('organization / Organization Reviewers / Member Support: allow')).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    // User filtering covers account status; permission assignments are managed through groups.
    await user.selectOptions(screen.getByRole('combobox', { name: 'Status' }), 'disabled');
    expect(await screen.findByText('Nothing found.')).toBeInTheDocument();
    expect(calls).toContain('filtered');
    // Every section the administrator may use is offered.
    expect(screen.getAllByRole('link').slice(0, 9).map((l) => l.textContent)).toEqual(['Overview', 'Users', 'Organizations', 'Roles', 'Groups', 'Settings', 'Providers', 'Branding', 'Audit log']);
  });

  it('saves live settings and shows locked ones as read-only', async () => {
    window.history.replaceState(null, '', '/admin?tab=settings');
    const saved: unknown[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(allPermissions, ['InstallationAdministrator'])),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/settings': () => json(200, settings),
      'PUT /api/v1/admin/settings': (init) => {
        saved.push(JSON.parse(String(init?.body)));
        return json(200, [{ ...settings[0], value: false, source: 'database' }, settings[1]]);
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    // The first group with settings opens; the save bar counts changes.
    const privateChats = await screen.findByRole('switch', { name: 'Private chats' });
    expect(screen.getByText('No unsaved changes')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeDisabled();
    await user.click(privateChats);
    expect(screen.getByText('1 unsaved change')).toBeInTheDocument();

    // Groups are listed on the side; locked values say where they come from.
    await user.click(screen.getByRole('button', { name: 'Limits' }));
    expect(screen.getByLabelText('Maximum group size')).toBeDisabled();
    expect(screen.getByText(/Set by the environment/)).toBeInTheDocument();
    expect(screen.getByText('members')).toBeInTheDocument();

    // Searching finds settings in every group.
    await user.type(screen.getByRole('searchbox', { name: 'Find a setting' }), 'private');
    expect(screen.getByRole('switch', { name: 'Private chats' })).toBeInTheDocument();
    await user.clear(screen.getByRole('searchbox', { name: 'Find a setting' }));

    await user.click(screen.getByRole('button', { name: 'Save changes' }));
    expect(await screen.findByText(/The new settings apply now/)).toBeInTheDocument();
    expect(saved).toEqual([{ values: { 'PrivateChats:Enabled': false } }]);
    await user.click(screen.getByRole('button', { name: 'Features' }));
    expect(screen.getByRole('button', { name: 'Reset to default' })).toBeInTheDocument();
  });

  it('adds a branding removal key, explains a refused one and removes it after confirming', async () => {
    window.history.replaceState(null, '', '/admin?tab=branding');
    const none = { status: 'none', brandingRemoved: false, keyId: null, licensee: null, domains: [], issuedOn: null, expiresOn: null, host: 'chat.acme.example', source: 'default', locked: false };
    const active = { ...none, status: 'active', brandingRemoved: true, keyId: 'acme-1', licensee: 'Acme Ltd', domains: ['*.acme.example'], issuedOn: '2026-12-07', expiresOn: null, source: 'database' };
    const sent: unknown[] = [];
    let config: typeof authConfig & { brandingRemoved?: boolean } = authConfig;
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, config),
      'GET /api/v1/users/me': () => json(200, me(allPermissions, ['InstallationAdministrator'])),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/branding': () => json(200, none),
      'PUT /api/v1/admin/branding': (init) => {
        const body = JSON.parse(String(init?.body)) as { removalKey: string };
        sent.push(body);
        if (body.removalKey === 'KT1.other') return json(400, { code: 'validation_failed', errors: { removalKey: ['branding_key_wrong_domain'] } });
        config = { ...authConfig, brandingRemoved: true };
        return json(200, active);
      },
      'DELETE /api/v1/admin/branding': () => json(200, none),
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    expect(await screen.findByText('No key')).toBeInTheDocument();
    expect(screen.getByText(/shows on every page, as the license requires/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Remove key' })).not.toBeInTheDocument();

    // A key for another domain is refused with the reason.
    await user.type(screen.getByLabelText('Branding removal key'), 'KT1.other');
    await user.click(screen.getByRole('button', { name: 'Save key' }));
    expect(await screen.findByText(/This branding removal key is for another domain/)).toBeInTheDocument();

    // The right key: saved, and the page shows who it is for.
    await user.clear(screen.getByLabelText('Branding removal key'));
    await user.type(screen.getByLabelText('Branding removal key'), 'KT1.acme');
    await user.click(screen.getByRole('button', { name: 'Save key' }));
    expect(await screen.findByText('Key saved. The copyright notice is hidden.')).toBeInTheDocument();
    expect(screen.getByText('Key active')).toBeInTheDocument();
    expect(screen.getByText('Acme Ltd')).toBeInTheDocument();
    expect(screen.getByText('*.acme.example')).toBeInTheDocument();
    expect(screen.getByLabelText('Branding removal key')).toHaveValue('');
    expect(sent).toEqual([{ removalKey: 'KT1.other' }, { removalKey: 'KT1.acme' }]);

    await user.click(screen.getByRole('button', { name: 'Remove key' }));
    const dialog = screen.getByRole('alertdialog', { name: 'Remove the branding removal key?' });
    await user.click(within(dialog).getByRole('button', { name: 'Remove key' }));
    expect(await screen.findByText('Key removed. The copyright notice shows again.')).toBeInTheDocument();
    expect(screen.getByText('No key')).toBeInTheDocument();
  });

  it('shows providers as cards and configures the selected one, with a test beside it', async () => {
    window.history.replaceState(null, '', '/admin?tab=providers');
    const tested: unknown[] = [];
    const savedQueue: unknown[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(allPermissions, ['InstallationAdministrator'])),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/overview': () => json(200, {
        installationId: null, version: '0.1.0', environment: 'Development', users: 3, disabledUsers: 0, organizations: 1,
        databaseProvider: 'Sqlite', storageProvider: 'Local', scanningEnabled: false, registrationMode: 'open', restartRequiredFor: [],
      }),
      'GET /api/v1/admin/providers': () => json(200, [
        {
          name: 'email', restartRequired: false, fields: [
            { key: 'Email:Provider', kind: 'choice', value: 'Smtp', hasValue: true, source: 'file', locked: false, choices: ['None', 'Smtp', 'Postmark'] },
            { key: 'Email:FromName', kind: 'text', value: 'ChatX', hasValue: true, source: 'file', locked: false, choices: null },
            { key: 'Email:Smtp:Host', kind: 'text', value: 'smtp.example.com', hasValue: true, source: 'file', locked: false, choices: null },
            { key: 'Email:Smtp:Password', kind: 'secret', value: null, hasValue: true, source: 'file', locked: false, choices: null },
            { key: 'Email:Postmark:ServerToken', kind: 'secret', value: null, hasValue: false, source: 'default', locked: false, choices: null },
          ],
        },
        { name: 'scanning', restartRequired: false, fields: [{ key: 'Scanning:Provider', kind: 'choice', value: 'None', hasValue: true, source: 'default', locked: false, choices: ['None', 'ClamAv'] }] },
        { name: 'queue', restartRequired: false, fields: [
          { key: 'SupportQueue:Provider', kind: 'choice', value: 'Database', hasValue: true, source: 'appsettings', locked: false, choices: ['Database', 'Redis'] },
          { key: 'SupportQueue:Redis:ConnectionString', kind: 'secret', value: null, hasValue: false, source: 'default', locked: false, choices: null },
          { key: 'SupportQueue:Redis:StreamPrefix', kind: 'text', value: 'knocktwice-support', hasValue: true, source: 'appsettings', locked: false, choices: null },
        ] },
        { name: 'storage', restartRequired: true, fields: [
          { key: 'Storage:Provider', kind: 'choice', value: 'Local', hasValue: true, source: 'appsettings', locked: false, choices: ['Local', 'S3', 'AzureBlob'] },
          { key: 'Storage:Local:Path', kind: 'text', value: 'App_Data/attachments', hasValue: true, source: 'appsettings', locked: false, choices: null },
          { key: 'Storage:AzureBlob:ConnectionString', kind: 'secret', value: null, hasValue: false, source: 'default', locked: false, choices: null },
          { key: 'Storage:AzureBlob:Container', kind: 'text', value: 'chatx-files', hasValue: true, source: 'appsettings', locked: false, choices: null },
          { key: 'Storage:AzureBlob:Prefix', kind: 'text', value: 'attachments', hasValue: true, source: 'appsettings', locked: false, choices: null },
        ] },
      ]),
      'GET /api/v1/admin/search': () => json(200, { provider: 'Database', enabled: true, pending: 0 }),
      'POST /api/v1/admin/providers/email/test': (init) => {
        tested.push(JSON.parse(String(init?.body)));
        return json(200, { outcome: 'sent' });
      },
      'PUT /api/v1/admin/providers/queue': (init) => {
        const body = JSON.parse(String(init?.body)) as { values: Record<string, unknown> };
        savedQueue.push(body.values);
        return json(200, { name: 'queue', restartRequired: true, fields: [
          { key: 'SupportQueue:Provider', kind: 'choice', value: 'Redis', hasValue: true, source: 'file', locked: false, choices: ['Database', 'Redis'] },
          { key: 'SupportQueue:Redis:ConnectionString', kind: 'secret', value: null, hasValue: true, source: 'file', locked: false, choices: null },
          { key: 'SupportQueue:Redis:StreamPrefix', kind: 'text', value: 'knocktwice-support', hasValue: true, source: 'file', locked: false, choices: null },
        ] });
      },
      'PUT /api/v1/admin/providers/storage': (init) => {
        const body = JSON.parse(String(init?.body)) as { values: Record<string, unknown> };
        savedQueue.push(body.values);
        return json(200, { name: 'storage', restartRequired: true, fields: [
          { key: 'Storage:Provider', kind: 'choice', value: 'AzureBlob', hasValue: true, source: 'file', locked: false, choices: ['Local', 'S3', 'AzureBlob'] },
          { key: 'Storage:AzureBlob:ConnectionString', kind: 'secret', value: null, hasValue: true, source: 'file', locked: false, choices: null },
          { key: 'Storage:AzureBlob:Container', kind: 'text', value: 'chatx-files', hasValue: true, source: 'file', locked: false, choices: null },
          { key: 'Storage:AzureBlob:Prefix', kind: 'text', value: 'attachments', hasValue: true, source: 'file', locked: false, choices: null },
        ] });
      },
      'POST /api/v1/admin/providers/queue/test': (init) => {
        tested.push(JSON.parse(String(init?.body)));
        return json(200, { outcome: 'ok' });
      },
      'POST /api/v1/admin/storage-migrations/dry-run': (init) => {
        tested.push(JSON.parse(String(init?.body)));
        return json(200, {
          sourceProvider: 'Local', destinationProvider: 'S3', totalFiles: 3, totalBytes: 1200,
          files: [{ id: 'file-1', fileName: 'brief.pdf', size: 1200, status: 'Ready', blockers: [] }],
          filesTruncated: false, destinationReachable: true, capacityAssessment: 'unknown', blockers: [],
          warnings: ['Provider capacity or quota is not exposed by the storage interface; destination capacity was not measured.'],
        });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    // Cards; the database is selected first and is read-only.
    expect(await screen.findByRole('heading', { name: /Database configuration/ })).toBeInTheDocument();
    expect(screen.getAllByText('SQLite').length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText('The database answered')).toBeInTheDocument();
    expect(screen.getByRole('note')).toHaveTextContent('Malware scanning is disabled');

    // Mail: only the chosen provider's fields; the test goes to your own address.
    await user.click(screen.getByRole('button', { name: 'Configure Email' }));
    expect(screen.getByRole('heading', { name: 'Email configuration' })).toBeInTheDocument();
    expect(screen.getByLabelText('SMTP host')).toHaveValue('smtp.example.com');
    expect(screen.queryByLabelText('Postmark server token')).not.toBeInTheDocument();
    expect(screen.getByLabelText('Recipient email')).toHaveValue('admin@example.org');
    await user.click(screen.getByRole('button', { name: 'Send test email' }));
    expect(tested).toEqual([{ values: {} }]);
    expect(await screen.findAllByText('The test email was sent to your address.')).not.toHaveLength(0);

    // The warning leads to the scanning configuration.
    await user.click(screen.getByRole('button', { name: /Review scanning/ }));
    expect(screen.getByRole('heading', { name: 'Malware scanning configuration' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Configure Support routing queue' }));
    expect(screen.getByRole('heading', { name: 'Support routing queue configuration' })).toBeInTheDocument();
    expect(screen.getByLabelText('Queue provider')).toHaveValue('Database');
    await user.selectOptions(screen.getByLabelText('Queue provider'), 'Redis');
    await user.type(screen.getByLabelText('Redis connection string'), 'localhost:6379');
    await user.click(screen.getByRole('button', { name: 'Save configuration' }));
    expect(savedQueue).toEqual([{ 'SupportQueue:Provider': 'Redis', 'SupportQueue:Redis:ConnectionString': 'localhost:6379' }]);
    expect(await screen.findAllByText('Restart required')).not.toHaveLength(0);

    await user.click(screen.getByRole('button', { name: 'Configure File storage' }));
    expect(screen.getByRole('heading', { name: /File storage configuration/ })).toBeInTheDocument();
    expect(screen.getByRole('region', { name: /File storage configuration/ })).toHaveTextContent('Supports upload, download and deletion');
    await user.selectOptions(screen.getByLabelText('Provider'), 'AzureBlob');
    expect(screen.getByLabelText('Azure Storage connection string')).toBeInTheDocument();
    expect(screen.getByLabelText('Azure Blob container')).toHaveValue('chatx-files');
    await user.type(screen.getByLabelText('Azure Storage connection string'), 'UseDevelopmentStorage=true');
    await user.click(screen.getByRole('button', { name: 'Save configuration' }));
    expect(savedQueue[1]).toEqual({
      'Storage:Provider': 'AzureBlob',
      'Storage:AzureBlob:ConnectionString': 'UseDevelopmentStorage=true',
    });
    await user.click(screen.getByRole('button', { name: 'Run dry run' }));
    expect(await screen.findByText('3 files · 1.2 KB')).toBeInTheDocument();
    expect(screen.getByText('brief.pdf')).toBeInTheDocument();
    expect(tested.at(-1)).toEqual({ sourceProvider: 'Local', destinationProvider: 'S3' });
  });

  it('pages, searches, filters and expands the audit log', async () => {
    window.history.replaceState(null, '', '/admin?tab=audit');
    const entry = (id: string, action: string, extra: Record<string, unknown> = {}) => ({
      id, occurredAtUtc: '2026-11-24T12:21:00Z', action, succeeded: true, actorUserId: 'u-admin', actorName: 'Admin',
      targetType: 'User', targetId: '01a204e1-7781-77d3-8886-8d0ffebbf3ad', ipAddress: '::1', details: null, ...extra,
    });
    const requests: string[] = [];
    const page = (items: unknown[], total: number) => json(200, { items, nextBefore: null, total });
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(['installation.read', 'audit.read'], ['Auditor'])),
      'GET /api/v1/admin/settings': () => json(200, [{ key: 'Audit:RetentionDays', group: 'audit', kind: 'integer', value: 365, source: 'default', locked: false, min: 7, max: 3650, choices: null }]),
      'GET /api/v1/admin/audit?skip=0&limit=8': () => page([entry('a1', 'auth.sign_in'), entry('a2', 'admin.demo_data.populated', { targetType: null, targetId: null, details: '{"users":300}' })], 13),
      'GET /api/v1/admin/audit?skip=8&limit=8': () => {
        requests.push('page2');
        return page([entry('a9', 'admin.user.disabled', { succeeded: false })], 13);
      },
      'GET /api/v1/admin/audit?q=demo&skip=0&limit=8': () => {
        requests.push('search');
        return page([], 0);
      },
      'GET /api/v1/admin/audit?q=demo&action=auth.&succeeded=false&order=oldest&skip=0&limit=8': () => {
        requests.push('filtered');
        return page([], 0);
      },
      // Clearing the filters keeps the chosen order.
      'GET /api/v1/admin/audit?order=oldest&skip=0&limit=8': () => page([entry('a1', 'auth.sign_in')], 13),
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    const signIn = (await screen.findByText('Sign-in')).closest('tr')!;
    expect(within(signIn).getByText('auth.sign_in')).toBeInTheDocument();
    expect(within(signIn).getByText(/User · 01a204e1…/)).toBeInTheDocument();
    expect(screen.getByText('Demo data populated').closest('tr')!).toHaveTextContent('Installation');
    expect(screen.getByText('Showing 1–8 of 13 events')).toBeInTheDocument();
    expect(screen.getByText('Audit retention: 365 days')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Manage retention/ })).toHaveAttribute('href', '/admin?tab=settings&group=audit');

    // Expanding shows every recorded fact.
    await user.click(within(signIn).getByRole('button', { name: 'Show details' }));
    expect(screen.getByText('01a204e1-7781-77d3-8886-8d0ffebbf3ad')).toBeInTheDocument();
    expect(screen.getByText('::1')).toBeInTheDocument();
    expect(screen.getByText('No additional metadata')).toBeInTheDocument();
    await user.click(within(screen.getByText('Demo data populated').closest('tr')!).getByRole('button', { name: 'Show details' }));
    expect(screen.getByText('users: 300')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Page 2' }));
    expect(await screen.findByText('User disabled')).toBeInTheDocument();
    expect(screen.getByText('failed')).toBeInTheDocument();

    await user.type(screen.getByRole('searchbox', { name: 'Search the audit log' }), 'demo');
    await user.click(screen.getByRole('button', { name: 'Search' }));
    expect(await screen.findByText('Nothing found.')).toBeInTheDocument();
    await user.selectOptions(screen.getByRole('combobox', { name: 'Action' }), 'auth.');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Outcome' }), 'failure');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Sort' }), 'oldest');
    await vi.waitFor(() => expect(requests).toContain('filtered'));
    expect(requests.slice(0, 2)).toEqual(['page2', 'search']);
    await user.click(screen.getByRole('button', { name: 'Clear filters' }));
    expect(await screen.findByText('Sign-in')).toBeInTheDocument();
  });

  it('shows the installation overview with counts, providers, details and shortcuts', async () => {
    window.history.replaceState(null, '', '/admin');
    const overview = {
      installationId: null, version: '0.1.0', environment: 'Development', users: 301, disabledUsers: 0, organizations: 51,
      databaseProvider: 'SQLite', storageProvider: 'Local', scanningEnabled: false, registrationMode: 'open', restartRequiredFor: [],
    };
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(allPermissions, ['InstallationAdministrator'])),
      'GET /api/v1/admin/overview': () => json(200, overview),
      'GET /api/v1/admin/recovery': () => json(200, {
        maxAgeHours: 48, recent: [],
        database: { state: 'good', lastReportAtUtc: '2026-12-26T02:00:00Z', lastGoodAtUtc: '2026-12-26T02:00:00Z', note: null },
        files: { state: 'failed', lastReportAtUtc: '2026-12-26T02:00:00Z', lastGoodAtUtc: null, note: 'disk full' },
        lastRestoreCheck: {
          succeeded: false, reportedAtUtc: '2026-12-20T02:00:00Z', checkedAtUtc: '2026-12-20T02:00:00Z', dataUntilUtc: '2026-12-19T23:00:00Z',
          messages: 12, files: 3, fileBytes: 2048, filesElsewhere: 0, problems: [{ code: 'files_missing', blocking: true, count: 2 }],
        },
      }),
    });
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    expect(await screen.findByRole('heading', { name: 'Installation overview' })).toBeInTheDocument();
    expect(await screen.findByText('301')).toBeInTheDocument();
    expect(screen.getByText('51')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Manage users/ })).toHaveAttribute('href', '/admin?tab=users');
    expect(screen.getByRole('link', { name: /Manage organizations/ })).toHaveAttribute('href', '/admin?tab=organizations');
    expect(screen.getByRole('link', { name: /Review registration settings/ })).toHaveAttribute('href', '/admin?tab=settings');
    expect(screen.getByText('SQLite')).toBeInTheDocument();
    expect(screen.getByText('Local')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'View provider: Database' })).toHaveAttribute('href', '/admin?tab=providers');
    expect(await screen.findByText('disk full')).toBeInTheDocument();
    expect(screen.getByText('Files missing: 2')).toBeInTheDocument();
    expect(screen.getAllByRole('note').map((n) => n.textContent)).toEqual([expect.stringContaining('Malware scanning is off'), expect.stringContaining('within 48 hours')]);
    expect(screen.getAllByText('Development').length).toBeGreaterThanOrEqual(2); // header badge and details
    expect(screen.getByText('v0.1.0')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /Roles & permissions/ })).toHaveAttribute('href', '/admin?tab=roles');
    expect(screen.getByRole('link', { name: /Review administrative actions/ })).toHaveAttribute('href', '/admin?tab=audit');
  });

  it('only links to sections the administrator may open', async () => {
    window.history.replaceState(null, '', '/admin');
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(['installation.read', 'settings.read'], ['Operator'])),
      'GET /api/v1/admin/overview': () => json(200, {
        installationId: null, version: '0.1.0', environment: 'Production', users: 3, disabledUsers: 1, organizations: 1,
        databaseProvider: 'PostgreSql', storageProvider: 'Local', scanningEnabled: true, registrationMode: 'closed', restartRequiredFor: [],
      }),
    });
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    expect(await screen.findByText('1 disabled')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Manage users/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Audit log/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('note')).not.toBeInTheDocument(); // scanning is on
    expect(screen.getByRole('link', { name: /Application settings/ })).toBeInTheDocument();
  });

  it('gives auditors a read-only view', async () => {
    window.history.replaceState(null, '', '/admin?tab=users');
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(['installation.read', 'users.read', 'organizations.read', 'audit.read'], ['Auditor'])),
      'GET /api/v1/admin/users?filter=all&skip=0&take=8': () => json(200, { items: [ana(false)], total: 1 }),
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    const row = (await screen.findByText('ana@example.org')).closest('tr')!;
    await user.click(within(row).getByRole('button', { name: 'More actions for Ana' }));
    expect(screen.getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['View details']);
    await user.keyboard('{Escape}');
    await user.click(within(row).getByRole('button', { name: 'Manage Ana' }));
    const panel = screen.getByRole('dialog', { name: 'Details of Ana' });
    expect(within(panel).queryByRole('switch')).not.toBeInTheDocument();
    expect(within(panel).queryByText('Installation roles')).not.toBeInTheDocument();
    expect(within(panel).queryByRole('button', { name: 'Delete account' })).not.toBeInTheDocument();
    expect(screen.getByText('Read only')).toBeInTheDocument();
  });

  it('lists organizations with members and shows them in a side panel', async () => {
    window.history.replaceState(null, '', '/admin?tab=organizations');
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(['installation.read', 'organizations.read'], ['Auditor'])),
      'GET /api/v1/admin/organizations?skip=0&take=8': () =>
        json(200, { items: [{ id: 'o-1', name: 'Blue Bakery', createdAtUtc: '2026-10-23T12:50:00Z', members: 13, owners: 1 }], total: 51 }),
      'GET /api/v1/admin/organizations?sort=members&skip=0&take=8': () => json(200, { items: [], total: 51 }),
      'GET /api/v1/admin/organizations/o-1': () => json(200, {
        organization: { id: 'o-1', name: 'Blue Bakery', createdAtUtc: '2026-10-23T12:50:00Z', members: 1, owners: 1 },
        members: [{ userId: 'u-ana', displayName: 'Ana', initials: 'A', email: 'ana@example.org', role: 'owner', joinedAtUtc: '2026-10-23T12:50:00Z' }],
      }),
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    const row = (await screen.findByText('Blue Bakery')).closest('tr')!;
    expect(screen.getByRole('heading', { name: 'Organizations 51' })).toBeInTheDocument();
    expect(within(row).getByText('13 members')).toBeInTheDocument();
    expect(screen.getByText('Showing 1–8 of 51 organizations')).toBeInTheDocument();
    await user.click(within(row).getByRole('button', { name: 'View members of Blue Bakery' }));
    const panel = screen.getByRole('dialog', { name: 'Members of Blue Bakery' });
    expect(await within(panel).findByText('ana@example.org')).toBeInTheDocument();
    expect(within(panel).getByText('Owner')).toBeInTheDocument();
    expect(within(panel).queryByRole('button', { name: 'Rename' })).not.toBeInTheDocument(); // read-only
    await user.keyboard('{Escape}');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Sort' }), 'members');
    expect(await screen.findByText('Nothing found.')).toBeInTheDocument();
  });

  it('compares the installation roles and says that none grants conversation access', async () => {
    window.history.replaceState(null, '', '/admin?tab=roles');
    const submittedRoles: unknown[] = [];
    const fetchSpy = mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(allPermissions, ['InstallationAdministrator'])),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/roles': () => json(200, [
        { name: 'InstallationAdministrator', permissions: allPermissions, members: 1 },
        { name: 'Auditor', permissions: ['installation.read', 'users.read', 'organizations.read', 'audit.read'], members: 0 },
      ]),
      'GET /api/v1/admin/permissions/catalog': () => json(200, [
        { key: 'private_chats.use', area: 'privateChats', scope: 'organization', state: 'planned', description: 'Use private chats where the organization grants access.' },
        { key: 'users.read', area: 'installation', scope: 'installation', state: 'implemented', description: 'Search and view user accounts.' },
      ]),
      'GET /api/v1/admin/access-control/roles': () => json(200, [{ id: 'role-1', name: 'Directory reader', description: 'Can read users', scope: 'installation', permissions: [{ key: 'users.read', effect: 'allow' }], groups: 1 }]),
      'GET /api/v1/admin/access-control/groups': () => json(200, [{ id: 'group-1', name: 'Reviewers', description: '', memberIds: [], roleIds: ['role-1'] }]),
      'GET /api/v1/admin/users?filter=enabled&skip=0&take=100': () => json(200, { items: [ana(false)], total: 1 }),
      'POST /api/v1/admin/access-control/roles': (init) => {
        submittedRoles.push(JSON.parse(String(init?.body)));
        return json(201, { id: 'role-2', name: 'Restricted', description: '', scope: 'installation', permissions: [{ key: 'users.read', effect: 'deny' }], groups: 0 });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <AdminPage />
      </AuthProvider>,
    );

    expect(await screen.findByText('1 person')).toBeInTheDocument();
    expect(screen.getByText('0 people')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: 'Manage assignments' }).some(link => link.getAttribute('href') === '/admin?tab=groups')).toBe(true);
    const change = screen.getByRole('row', { name: /Change settings and providers/ });
    expect(within(change).getAllByRole('cell').map((c) => c.textContent)).toEqual(['Allowed', 'Not granted']);
    const demo = screen.getByRole('row', { name: /Populate demo data/ });
    expect(within(demo).getByText('Development only')).toBeInTheDocument();
    const catalogEntry = screen.getByRole('row', { name: /private_chats\.use/ });
    expect(within(catalogEntry).getByText('Planned')).toBeInTheDocument();
    expect(within(catalogEntry).getByText('Organization')).toBeInTheDocument();
    const conversations = screen.getByRole('row', { name: /Access conversations or message content/ });
    expect(within(conversations).getAllByRole('cell').map((c) => c.textContent)).toEqual(['Not granted', 'Not granted']);
    expect(screen.getByText('Administration does not grant conversation access')).toBeInTheDocument();
    const accessHeading = screen.getByRole('heading', { name: 'Granular access management' });
    const comparisonHeading = screen.getByRole('heading', { name: 'Permission comparison' });
    expect(accessHeading).toBeInTheDocument();
    expect(screen.getByText(/Users belong to groups; groups receive roles/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Assign role to user' })).not.toBeInTheDocument();
    expect(accessHeading.compareDocumentPosition(comparisonHeading) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect((await screen.findAllByText('Directory reader')).length).toBeGreaterThanOrEqual(1);
    expect(await screen.findByRole('button', { name: 'Create role' })).toBeInTheDocument();
    await user.selectOptions(screen.getByRole('combobox', { name: 'Decision for users.read' }), 'deny');
    const roleName = screen.getByLabelText('Name', { selector: '#access-role-name' });
    await user.type(roleName, 'Restricted');
    expect(roleName).toHaveValue('Restricted');
    await user.click(screen.getByRole('button', { name: 'Create role' }));
    await vi.waitFor(() => expect(fetchSpy.mock.calls.map(([input, init]) => `${init?.method ?? 'GET'} ${String(input)}`)).toContain('POST /api/v1/admin/access-control/roles'));
    await vi.waitFor(() => expect(submittedRoles).toEqual([{ name: 'Restricted', description: '', permissions: [{ key: 'users.read', effect: 'deny' }] }]));
    await user.click(screen.getAllByRole('link', { name: 'Manage assignments' }).find(link => link.getAttribute('href') === '/admin?tab=groups')!);
    expect(await screen.findByRole('heading', { name: 'Groups' })).toBeInTheDocument();
    expect((await screen.findAllByText('Reviewers')).length).toBeGreaterThanOrEqual(1);
  });

  it('opens the separate groups menu for assignments and lets group creation include users', async () => {
    window.history.replaceState(null, '', '/admin?tab=groups');
    let group: { id: string; name: string; description: string; memberIds: string[]; roleIds: string[] } | null = null;
    const calls: string[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me(allPermissions, ['InstallationAdministrator'])),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/admin/access-control/groups': () => json(200, group ? [group] : []),
      'GET /api/v1/admin/access-control/roles': () => json(200, []),
      'GET /api/v1/admin/users?filter=enabled&skip=0&take=100': () => json(200, { items: [ana(false)], total: 1 }),
      'POST /api/v1/admin/access-control/groups': () => {
        calls.push('create-group');
        group = { id: 'group-2', name: 'Support operators', description: 'Support', memberIds: [], roleIds: [] };
        return json(201, group);
      },
      'POST /api/v1/admin/access-control/groups/group-2/members/u-ana': () => {
        calls.push('add-user-to-group');
        group = { ...group!, memberIds: ['u-ana'] };
        return json(200, group);
      },
    });
    const user = userEvent.setup();
    render(<AuthProvider><AdminPage /></AuthProvider>);

    expect(await screen.findByText('No groups created yet.')).toBeInTheDocument();
    expect(screen.getByRole('navigation', { name: 'Administration sections' }).querySelector('a[href="/admin?tab=groups"]')).toHaveTextContent('Groups');
    await user.type(screen.getByLabelText('Name', { selector: '#access-group-name' }), 'Support operators');
    await user.type(screen.getByLabelText('Description', { selector: '#access-group-description' }), 'Support');
    await user.selectOptions(screen.getByLabelText('Add users to this group'), 'u-ana');
    await user.click(screen.getByRole('button', { name: 'Create group' }));

    expect(await screen.findByRole('heading', { name: 'Support operators' })).toBeInTheDocument();
    expect(await screen.findByRole('region', { name: 'Manage group Support operators' })).toHaveTextContent('ana@example.org');
    expect(calls).toEqual(['create-group', 'add-user-to-group']);
  });
});
