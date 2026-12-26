import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationIntegrationsSection } from './OrganizationIntegrationsSection';

const accounts = '/api/v1/organizations/o1/service-accounts';
const webhooks = '/api/v1/organizations/o1/webhooks';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const account = { id: 'a1', name: 'CRM', readMessages: true, keyEnding: 'x9Yz', createdAtUtc: '2026-12-26T10:00:00Z', expiresAtUtc: null, lastUsedAtUtc: null };
const webhook = {
  id: 'w1', name: 'Tickets', url: 'https://tickets.example.org/hook', events: ['case.created', 'case.status_changed'], active: true, failures: 2, pending: 0, failed: 1,
  lastDeliveredAtUtc: null, createdAtUtc: '2026-12-26T10:00:00Z',
};
const delivery = {
  id: 'd1', eventId: 'e1', type: 'case.created', state: 'failed', attempts: 17, status: 500, error: 'webhook_refused', payload: '{"type":"case.created"}',
  createdAtUtc: '2026-12-26T10:00:00Z', lastAttemptAtUtc: '2026-12-29T10:00:00Z', nextAttemptAtUtc: null,
};

describe('Connections to other systems (Phase 85)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('creates a service account, shows its key once and removes it after asking', async () => {
    let all: unknown[] = [];
    let sent: unknown;
    mockFetch({
      ...csrf,
      [`GET ${webhooks}`]: () => json(200, []),
      [`GET ${accounts}`]: () => json(200, all),
      [`POST ${accounts}`]: (init) => {
        sent = JSON.parse(String(init?.body));
        all = [account];
        return json(200, { account, key: 'ktsa_secret-key-x9Yz' });
      },
      [`DELETE ${accounts}/a1`]: () => { all = []; return new Response(null, { status: 204 }); },
    });
    const user = userEvent.setup();
    render(<OrganizationIntegrationsSection organizationId="o1" />);
    const group = within(screen.getByRole('group', { name: 'Service accounts' }));
    expect(await group.findByText('None yet.')).toBeInTheDocument();
    await user.type(group.getByLabelText('Name'), ' CRM ');
    await user.selectOptions(group.getByLabelText('May read'), 'messages');
    await user.selectOptions(group.getByLabelText('Key valid for'), '');
    await user.click(group.getByRole('button', { name: 'Create service account' }));
    expect(await group.findByText('ktsa_secret-key-x9Yz')).toBeInTheDocument();
    expect(sent).toEqual({ name: 'CRM', readMessages: true, expiresInDays: null });
    await user.click(group.getByRole('button', { name: 'I have saved it' }));
    expect(screen.queryByText('ktsa_secret-key-x9Yz')).not.toBeInTheDocument();
    expect(group.getByText(/Cases and their messages · Key ends in x9Yz · no end date/)).toBeInTheDocument();

    await user.click(group.getByRole('button', { name: 'Remove CRM' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Remove' }));
    expect(await group.findByText('None yet.')).toBeInTheDocument();
  });

  it('creates a webhook with the chosen events and explains a refused address', async () => {
    let refuse = true;
    let sent: unknown;
    let all: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${accounts}`]: () => json(200, []),
      [`GET ${webhooks}`]: () => json(200, all),
      [`POST ${webhooks}`]: (init) => {
        if (refuse) return json(400, { code: 'validation_failed', errors: { url: ['webhook_url_invalid'] } });
        sent = JSON.parse(String(init?.body));
        all = [{ ...webhook, failures: 0, failed: 0 }];
        return json(200, { id: 'w1', secret: 'whsec_abc' });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationIntegrationsSection organizationId="o1" />);
    const group = within(screen.getByRole('group', { name: 'Webhooks' }));
    await user.type(await group.findByLabelText('Name'), 'Tickets');
    await user.type(group.getByLabelText('Address (https)'), 'https://tickets.example.org/hook');
    for (const event of ['Assigned or unassigned', 'Priority changed', 'Tags changed', 'New message']) await user.click(group.getByLabelText(event));
    const add = group.getByRole('button', { name: 'Create webhook' });
    await user.click(add);
    expect(await group.findByText('Enter a full https address without a user name.')).toBeInTheDocument();
    refuse = false;
    await user.click(add);
    expect(await group.findByText('whsec_abc')).toBeInTheDocument();
    expect(sent).toEqual({ name: 'Tickets', url: 'https://tickets.example.org/hook', events: ['case.created', 'case.status_changed'] });
    expect(group.getByText('New case, Status changed')).toBeInTheDocument();
    expect(group.getByLabelText('Name')).toHaveValue('');
  });

  it('shows why deliveries failed, sends them again and keeps the events when switching off', async () => {
    let current = { ...webhook };
    let item: Record<string, unknown> = delivery;
    let sent: unknown;
    mockFetch({
      ...csrf,
      [`GET ${accounts}`]: () => json(200, []),
      [`GET ${webhooks}`]: () => json(200, [current]),
      [`GET ${webhooks}/w1/deliveries?state=all&take=10`]: () => json(200, { items: [item], total: 1 }),
      [`POST ${webhooks}/w1/replay`]: () => {
        item = { ...delivery, state: 'pending', attempts: 0, status: null, error: null, nextAttemptAtUtc: '2026-12-30T10:00:00Z' };
        current = { ...current, failed: 0, pending: 1 };
        return json(200, { count: 1 });
      },
      [`PUT ${webhooks}/w1`]: (init) => {
        sent = JSON.parse(String(init?.body));
        current = { ...current, active: false };
        return json(200, [current]);
      },
    });
    const user = userEvent.setup();
    render(<OrganizationIntegrationsSection organizationId="o1" />);
    expect(await screen.findByText(/The last attempts failed/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'History of Tickets' }));
    const history = within(screen.getByRole('group', { name: 'History of Tickets' }));
    expect(await history.findByText(/Failed · 17 attempts · answer 500/)).toBeInTheDocument();
    expect(history.getByText('The other system did not accept it.')).toBeInTheDocument();
    await user.click(history.getByRole('button', { name: 'Send all failed again' }));
    expect(await history.findByText('1 delivery is being sent again.')).toBeInTheDocument();
    expect(await screen.findByText(/1 waiting/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Switch off Tickets' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Switch off' }));
    expect(await screen.findByRole('button', { name: 'Switch on Tickets' })).toBeInTheDocument();
    expect(sent).toEqual({ name: 'Tickets', url: 'https://tickets.example.org/hook', events: ['case.created', 'case.status_changed'], active: false });
    expect(screen.queryByRole('button', { name: 'Send a test to Tickets' })).not.toBeInTheDocument();
  });
});
