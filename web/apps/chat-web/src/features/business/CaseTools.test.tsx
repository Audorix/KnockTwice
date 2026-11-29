import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { CaseTags, fillSavedReply, PriorityChip, PrioritySelect, SavedReplies } from './CaseTools';

const org = 'o-1';
const base = `/api/v1/organizations/${org}/support`;
const reply = (id: string, title: string, body: string) => ({ id, title, body, createdAtUtc: '2026-11-29T10:00:00Z', updatedAtUtc: '2026-11-29T10:00:00Z' });

describe('Case tools (Phase 58)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('fills the placeholders of a saved reply', () => {
    expect(fillSavedReply('Hi {{customer}}, {{ agent }} here about {{case}}.', { customer: 'Emma', agent: 'Ana', caseNumber: 12 }))
      .toBe('Hi Emma, Ana here about #12.');
    expect(fillSavedReply('Case {{CASE}}', { customer: 'Emma', agent: 'Ana', caseNumber: null })).toBe('Case ');
  });

  it('changes the priority and marks urgent cases', async () => {
    const onChange = vi.fn();
    const user = userEvent.setup();
    const { rerender } = render(<PrioritySelect value="normal" onChange={onChange} />);
    await user.selectOptions(screen.getByLabelText('Priority'), 'urgent');
    expect(onChange).toHaveBeenCalledWith('urgent');

    rerender(<PriorityChip priority="normal" />);
    expect(screen.queryByText('Normal')).not.toBeInTheDocument();
    rerender(<PriorityChip priority="urgent" />);
    expect(screen.getByText('Urgent')).toHaveClass('is-urgent');
  });

  it('adds tags in lower case with suggestions and removes them', async () => {
    mockFetch({ [`GET ${base}/tags`]: () => json(200, [{ tag: 'billing', cases: 3 }, { tag: 'refund', cases: 1 }]) });
    const onChange = vi.fn(async () => undefined);
    const user = userEvent.setup();
    const { container } = render(<CaseTags organizationId={org} tags={['refund']} onChange={onChange} />);

    const input = screen.getByLabelText('Add a tag');
    await user.click(input);
    await waitFor(() => expect(container.querySelectorAll('datalist option')).toHaveLength(1));
    expect(container.querySelector('datalist option')).toHaveAttribute('value', 'billing');
    await user.type(input, '  Late   Delivery {Enter}');
    expect(onChange).toHaveBeenLastCalledWith(['refund', 'late delivery']);
    await waitFor(() => expect(input).toHaveValue(''));

    await user.click(screen.getByRole('button', { name: 'Remove tag refund' }));
    expect(onChange).toHaveBeenLastCalledWith([]);
  });

  it('lists, searches, inserts, adds and deletes saved replies', async () => {
    let created: unknown = null;
    let deleted = false;
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${base}/saved-replies`]: () => json(200, [reply('r-1', 'Password reset', 'Hi {{customer}}, use the reset link.'), reply('r-2', 'Shipping times', 'Orders ship in two days.')]),
      [`POST ${base}/saved-replies`]: (init) => {
        created = JSON.parse(String(init?.body));
        return json(201, reply('r-3', 'Refunds', 'Refunds take a week.'));
      },
      [`DELETE ${base}/saved-replies/r-2`]: () => {
        deleted = true;
        return new Response(null, { status: 204 });
      },
    });
    const onInsert = vi.fn();
    const user = userEvent.setup();
    render(<SavedReplies organizationId={org} onInsert={onInsert} />);

    await user.click(screen.getByRole('button', { name: 'Saved replies' }));
    const panel = screen.getByRole('dialog', { name: 'Saved replies' });
    expect(await within(panel).findByText('Password reset')).toBeInTheDocument();
    await user.type(within(panel).getByLabelText('Search saved replies'), 'ship');
    expect(within(panel).queryByText('Password reset')).not.toBeInTheDocument();
    await user.clear(within(panel).getByLabelText('Search saved replies'));

    await user.click(within(panel).getByRole('button', { name: 'Insert Password reset' }));
    expect(onInsert).toHaveBeenCalledWith('Hi {{customer}}, use the reset link.');
    expect(screen.queryByRole('dialog', { name: 'Saved replies' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Saved replies' }));
    const again = screen.getByRole('dialog', { name: 'Saved replies' });
    await within(again).findByText('Shipping times');
    await user.click(within(again).getByRole('button', { name: 'New' }));
    expect(within(again).getByText(/You can use \{\{customer\}\}, \{\{agent\}\} and \{\{case\}\}/)).toBeInTheDocument();
    await user.type(within(again).getByLabelText('Title'), 'Refunds');
    await user.type(within(again).getByLabelText('Reply'), 'Refunds take a week.');
    await user.click(within(again).getByRole('button', { name: 'Save' }));
    expect(await within(again).findByText('Refunds')).toBeInTheDocument();
    expect(created).toEqual({ title: 'Refunds', body: 'Refunds take a week.' });

    await user.click(within(again).getByRole('button', { name: 'Delete Shipping times' }));
    await user.click(await screen.findByRole('button', { name: 'Delete' }));
    await waitFor(() => expect(within(again).queryByText('Shipping times')).not.toBeInTheDocument());
    expect(deleted).toBe(true);
  });
});
