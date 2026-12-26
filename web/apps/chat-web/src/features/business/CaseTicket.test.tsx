import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import type { CaseTicketResponse } from '../../shared/api/contracts';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationTicketsSection } from '../organizations/OrganizationTicketsSection';
import { CaseTicket } from './CaseTicket';

const path = '/api/v1/support/conversations/c-1/ticket';
const system = '/api/v1/organizations/o-1/ticket-system';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const none: CaseTicketResponse = { available: true, canManage: true, provider: 'zendesk', ticket: null };
const linked: CaseTicketResponse = {
  ...none, available: false,
  ticket: { state: 'linked', number: '42', url: 'https://acme.zendesk.com/agent/tickets/42', status: 'hold', updated: true, checkedAtUtc: '2026-12-26T10:00:00Z', error: null, nextAttemptAtUtc: null },
};
const creating: CaseTicketResponse = {
  ...none, ticket: { state: 'creating', number: null, url: null, status: null, updated: true, checkedAtUtc: null, error: 'ticket_system_unavailable', nextAttemptAtUtc: '2026-12-26T10:00:00Z' },
};

describe('Tickets (Phase 86)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('shows what is sent, keeps the text after an error and then shows the ticket', async () => {
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, none),
      [`GET ${path}/draft`]: () => json(200, { subject: 'Late', summary: 'Where is it?', fields: [{ name: 'source', value: 'Knock Twice #1 · Ana' }, { name: 'priority', value: 'high' }] }),
      [`POST ${path}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        return sent.length === 1 ? json(409, { code: 'ticket_rejected' }) : json(200, linked);
      },
    });
    const user = userEvent.setup();
    render(<CaseTicket conversationId="c-1" />);
    await user.click(await screen.findByRole('button', { name: 'Create ticket' }));
    const summary = await screen.findByLabelText('Summary');
    expect(summary).toHaveValue('Where is it?');
    expect(screen.getByText('Knock Twice #1 · Ana')).toBeInTheDocument();
    expect(screen.getByText('High')).toBeInTheDocument();
    await user.clear(summary);
    await user.type(summary, 'Please check');
    const submit = () => user.click(screen.getAllByRole('button', { name: 'Create ticket' }).at(-1)!);
    await submit();
    expect(await screen.findByRole('alert')).toHaveTextContent('did not accept');
    expect(summary).toHaveValue('Please check');
    await submit();
    expect(await screen.findByRole('link', { name: 'Zendesk #42' })).toHaveAttribute('href', 'https://acme.zendesk.com/agent/tickets/42');
    expect(screen.getByText('On hold')).toBeInTheDocument();
    expect(sent[1]).toEqual({ subject: 'Late', summary: 'Please check' });
  });

  it('links by number, repeats an unanswered request and unlinks after a question', async () => {
    let state = none;
    mockFetch({
      ...csrf,
      [`GET ${path}`]: () => json(200, state),
      [`PUT ${path}`]: (init) => {
        expect(JSON.parse(String(init?.body))).toEqual({ reference: '42' });
        return json(200, (state = creating));
      },
      [`POST ${path}/retry`]: () => json(200, (state = linked)),
      [`DELETE ${path}`]: () => {
        state = { ...none, available: false };
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    const { container } = render(<CaseTicket conversationId="c-1" />);
    await user.click(await screen.findByRole('button', { name: 'Link ticket' }));
    await user.type(screen.getByLabelText('Ticket number or address'), '42{Enter}');
    expect(await screen.findByRole('status')).toHaveTextContent('tried again');
    await user.click(screen.getByRole('button', { name: 'Try again now' }));
    await screen.findByText('On hold');
    await user.click(screen.getByRole('button', { name: 'Unlink' }));
    await user.click(screen.getAllByRole('button', { name: 'Unlink' }).at(-1)!);
    await waitFor(() => expect(container).toBeEmptyDOMElement()); // No connection, no ticket.
  });

  it('saves the connection and asks for the secret again when the account changes', async () => {
    let body: unknown;
    const value = { provider: 'zendesk', account: 'acme', clientId: 'knock', fields: ['tags'], error: 'ticket_system_sign_in' };
    mockFetch({
      ...csrf,
      [`GET ${system}`]: () => json(200, value),
      [`PUT ${system}`]: (init) => {
        body = JSON.parse(String(init?.body));
        return json(200, { ...value, error: null, fields: ['priority', 'tags'] });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationTicketsSection organizationId="o-1" />);
    expect(await screen.findByRole('alert')).toHaveTextContent('sign-in');
    await user.click(screen.getByLabelText('Priority'));
    await user.click(screen.getByRole('button', { name: 'Check and save' }));
    await waitFor(() => expect(body).toEqual({ account: 'acme', clientId: 'knock', fields: ['tags', 'priority'] }));
    await waitFor(() => expect(screen.queryByText(/sign-in/)).not.toBeInTheDocument());
    await user.type(screen.getByLabelText('Zendesk address'), 'x');
    expect(screen.getByRole('button', { name: 'Check and save' })).toBeDisabled();
    expect(screen.getByLabelText('Client secret')).toBeRequired();
  });
});
