import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { ExportDialog } from './ExportDialog';

const path = '/api/v1/conversations/c1/exports';
const base = {
  id: 'e1', from: null, to: null, includeFiles: true, size: 0, messages: 0, files: 0, skippedFiles: 0, requestedAtUtc: '2026-12-25T10:00:00Z', expiresAtUtc: null,
};

describe('ExportDialog (Phase 79)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('requests a period, waits for it, offers the download and deletes it', async () => {
    let items: object[] = [];
    let polls = 0;
    const sent: Record<string, unknown>[] = [];
    const deleted = vi.fn();
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => {
        if (items.length > 0 && ++polls > 1) {
          items = [{ ...base, status: 'ready', size: 2048, messages: 3, files: 1, skippedFiles: 1, expiresAtUtc: '2027-01-01T10:00:00Z' }];
        }
        return json(200, { canExport: true, availableDays: 7, maxFileBytes: 1073741824, items });
      },
      [`POST ${path}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)) as Record<string, unknown>);
        items = [{ ...base, status: 'pending' }];
        return json(202, items[0]);
      },
      [`DELETE ${path}/e1`]: () => {
        deleted();
        items = [];
        return new Response(null, { status: 204 });
      },
    });
    const onClose = vi.fn();
    const user = userEvent.setup();
    render(<ExportDialog conversationId="c1" onClose={onClose} />);
    const dialog = screen.getByRole('dialog', { name: 'Export conversation' });

    await user.type(await within(dialog).findByLabelText('From'), '2026-12-01');
    await user.type(within(dialog).getByLabelText('To (included)'), '2026-12-24');
    await user.click(within(dialog).getByRole('checkbox'));
    expect(within(dialog).getByText('Everyone in this conversation will see that you exported it.')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Create export' }));

    // The last day is included: the period ends at the start of the next one, in local time.
    expect(await within(dialog).findByText(/Waiting/)).toBeInTheDocument();
    expect(sent).toEqual([expect.objectContaining({ from: new Date(2026, 11, 1).toISOString(), to: new Date(2026, 11, 25).toISOString(), includeFiles: false, language: 'en' })]);
    expect(within(dialog).getByRole('button', { name: 'Create export' })).toBeDisabled();
    expect(within(dialog).queryByRole('link', { name: 'Download' })).not.toBeInTheDocument();

    expect(await within(dialog).findByRole('link', { name: 'Download' }, { timeout: 4000 })).toHaveAttribute('href', `${path}/e1/content`);
    expect(within(dialog).getByText(/3 messages · 1 file · 2 KB/)).toBeInTheDocument();
    expect(within(dialog).getByText(/1 file was left out/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }));
    expect(deleted).toHaveBeenCalledOnce();
    await user.keyboard('{Escape}');
    expect(onClose).toHaveBeenCalled();
  });

  it('says so when the person may not export', async () => {
    mockFetch({ [`GET ${path}`]: () => json(200, { canExport: false, availableDays: 7, maxFileBytes: 0, items: [] }) });
    render(<ExportDialog conversationId="c1" onClose={() => undefined} />);
    expect(await screen.findByText('Only people who manage this conversation can export it.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Create export' })).not.toBeInTheDocument();
  });
});
