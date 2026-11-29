import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { SupportAgents } from './SupportAgents';

const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
const bob = { id: 'u-bob', displayName: 'Bob', avatar: { initials: 'B' } };

describe('SupportAgents (Phase 54)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('sets your availability, shows each agent\'s load, and lets managers change capacity', async () => {
    const calls: string[] = [];
    let anaAvailability = 'offline';
    let bobCapacity = 5;
    const agents = () => json(200, {
      canManage: true,
      agents: [
        { user: ana, availability: anaAvailability, online: true, capacity: 5, openCases: 1, pendingCases: 0 },
        { user: bob, availability: 'available', online: false, capacity: bobCapacity, openCases: 5, pendingCases: 2 },
      ],
    });
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/organizations/o-1/support/agents': () => agents(),
      'PUT /api/v1/organizations/o-1/support/me/availability': (init) => {
        calls.push(`availability ${String(init?.body)}`);
        anaAvailability = 'available';
        return json(200, { user: ana, availability: 'available', online: true, capacity: 5, openCases: 1, pendingCases: 0 });
      },
      'PUT /api/v1/organizations/o-1/support/agents/u-bob': (init) => {
        calls.push(`capacity ${String(init?.body)}`);
        bobCapacity = 8;
        return json(200, { user: bob, availability: 'available', online: false, capacity: 8, openCases: 5, pendingCases: 2 });
      },
    });
    const user = userEvent.setup();
    render(<SupportAgents organizationId="o-1" userId="u-ana" />);

    const status = await screen.findByRole('combobox', { name: 'Your status for new conversations' });
    expect(status).toHaveValue('offline');
    await user.selectOptions(status, 'available');
    await waitFor(() => expect(calls).toContain('availability {"availability":"available"}'));
    await waitFor(() => expect(status).toHaveValue('available'));

    // The panel: availability, connection and load; Bob is at capacity and not connected.
    await user.click(screen.getByText('Agents: 2 of 2 available'));
    const list = screen.getByRole('region', { name: 'Support agents' });
    expect(within(list).getByText('Ana (you)')).toBeInTheDocument();
    expect(within(list).getByText('1 of 5 open · 0 pending')).toBeInTheDocument();
    expect(within(list).getByText('5 of 5 open · 2 pending')).toHaveClass('cx-support-agent-full');
    expect(within(list).getByText(/not connected/)).toBeInTheDocument();

    const capacity = within(list).getByLabelText('Most open conversations for Bob');
    await user.clear(capacity);
    await user.type(capacity, '8');
    await user.click(within(capacity.closest('form')!).getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(calls).toContain('capacity {"capacity":8}'));
    expect(await within(list).findByText('5 of 8 open · 2 pending')).toBeInTheDocument();
  });

  it('shows nothing to people who are not support staff', async () => {
    mockFetch({ 'GET /api/v1/organizations/o-1/support/agents': () => json(403, { title: 'Forbidden', status: 403, code: 'forbidden' }) });
    const { container } = render(<SupportAgents organizationId="o-1" userId="u-ben" />);
    await waitFor(() => expect(container).toBeEmptyDOMElement());
  });
});
