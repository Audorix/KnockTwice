import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationImportsSection } from './OrganizationImportsSection';

const path = '/api/v1/organizations/o1/imports';
const workspaces = [{ id: 'w1', organizationId: 'o1', name: 'General', myRole: 'administrator' as const, createdAtUtc: '2026-12-01T10:00:00Z' }];
const item = {
  id: 'i1', source: 'slack', fileName: 'slack.zip', size: 2048, status: 'checked', errorCode: null, canRetry: false, doneMessages: 0, totalMessages: 0,
  createdAtUtc: '2026-12-25T10:00:00Z', completedAtUtc: null, expiresAtUtc: '2027-01-01T10:00:00Z', report: null,
};
const channel = {
  id: 'C1', name: 'general', private: false, archived: false, messages: 12, from: '2020-01-01T10:00:00Z', to: '2020-02-01T10:00:00Z', reactions: 2,
  skipped: { file: 1, system: 3 }, selected: false, state: 'new', conversationId: null,
};
const report = {
  people: 3, matchedPeople: 2, unmatched: ['Eve S'], directConversations: 1,
  channels: [channel, { ...channel, id: 'C2', name: 'done-before', state: 'imported', conversationId: 'c-2' }, { ...channel, id: 'C3', name: 'random', skipped: {} }],
  skipped: [{ channel: 'general', at: '2020-01-02T10:00:00Z', reason: 'file', detail: 'plan.pdf' }],
};

describe('OrganizationImportsSection (Phase 80)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('uploads, shows the report, imports the chosen channels and follows the progress', async () => {
    let current: Record<string, unknown> | null = null;
    const started = vi.fn();
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, { maxFileBytes: 1048576, messageRetentionDays: 30, items: current ? [current] : [] }),
      [`GET ${path}/i1`]: () => json(200, { ...current, report: current?.status === 'completed'
        ? { ...report, channels: [{ ...channel, selected: true, state: 'imported', conversationId: 'c-1' }, ...report.channels.slice(1)] } : report }),
      [`POST ${path}`]: () => json(202, (current = { ...item })),
      [`POST ${path}/i1/start`]: (init) => {
        started(JSON.parse(String(init?.body)));
        current = { ...item, status: 'completed', expiresAtUtc: null, doneMessages: 12, totalMessages: 12, completedAtUtc: '2026-12-25T11:00:00Z' };
        return json(202, current);
      },
    });
    const user = userEvent.setup();
    render(<OrganizationImportsSection organizationId="o1" workspaces={workspaces} />);
    await user.upload(await screen.findByLabelText('Slack export (ZIP, up to 1 MB)'), new File(['x'], 'slack.zip', { type: 'application/zip' }));

    expect(await screen.findByText('2 of 3 authors are members here, matched by email address.')).toBeInTheDocument();
    expect(screen.queryByLabelText(/Slack export/)).not.toBeInTheDocument();
    expect(screen.getByText('Eve S')).toBeInTheDocument();
    expect(within(screen.getByRole('row', { name: /general/ })).getByText('1 file, 3 system notes')).toBeInTheDocument();
    expect(screen.getByText(/plan\.pdf/)).toBeInTheDocument();
    expect(screen.getByText(/deletes messages after 30 days/)).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'done-before' })).toBeDisabled();
    await user.click(screen.getByRole('checkbox', { name: 'random' }));
    await user.click(screen.getByRole('button', { name: 'Import 1 channel' }));

    expect(await screen.findByRole('link', { name: 'general' })).toHaveAttribute('href', '/conversations?id=c-1');
    expect(started).toHaveBeenCalledWith({ workspaceId: 'w1', channelIds: ['C1'] });
    expect(screen.getByText(/12 of 12 messages/)).toBeInTheDocument();
    expect(screen.getByLabelText(/Slack export/)).toBeInTheDocument();
  });

  it('offers to continue a stopped import', async () => {
    let status = 'failed';
    const retried = vi.fn();
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, { maxFileBytes: 1048576, messageRetentionDays: 0, items: [{ ...item, status, errorCode: 'import_failed', canRetry: status === 'failed', doneMessages: 5, totalMessages: 12 }] }),
      [`GET ${path}/i1`]: () => json(200, { ...item, report }),
      [`POST ${path}/i1/retry`]: () => {
        retried();
        status = 'importing';
        return json(202, item);
      },
    });
    const user = userEvent.setup();
    render(<OrganizationImportsSection organizationId="o1" workspaces={workspaces} />);
    expect(await screen.findByText(/trying again continues from there/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByRole('progressbar', { name: 'Being imported' })).toHaveAttribute('value', '5');
    expect(retried).toHaveBeenCalledOnce();
    expect(screen.getByRole('button', { name: 'Stop and delete' })).toBeInTheDocument();
  });
});
