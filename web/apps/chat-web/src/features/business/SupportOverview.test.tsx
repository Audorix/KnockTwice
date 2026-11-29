import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { DueChip, formatDuration, SupportOverview } from './SupportOverview';

const org = 'o-1';
const base = `/api/v1/organizations/${org}/support`;
const now = Date.parse('2026-11-29T12:00:00Z');
const metrics = (overrides: Record<string, unknown> = {}) => ({
  fromUtc: '2026-11-22T12:00:00Z', toUtc: '2026-11-29T12:00:00Z', cases: 12, responded: 10, medianFirstResponseSeconds: 540, withinTarget: 8,
  abandoned: 2, handoffs: 3,
  queue: { waiting: 4, oldestWaitingSinceUtc: '2026-11-29T10:30:00Z', overdue: 1, byPriority: { low: 0, normal: 2, high: 1, urgent: 1 } },
  targets: { low: 1440, normal: 240, high: 60, urgent: 15 },
  ...overrides,
});

describe('Support overview (Phase 59)', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('formats durations and shows when the first reply is due', () => {
    const t = i18n.t.bind(i18n);
    expect(formatDuration(42, t)).toBe('42 s');
    expect(formatDuration(540, t)).toBe('9 min');
    expect(formatDuration(3900, t)).toBe('1 h 5 min');
    expect(formatDuration(7200, t)).toBe('2 h');
    expect(formatDuration(86400 * 2 + 3600 * 4, t)).toBe('2 d 4 h');

    const { rerender } = render(<DueChip due="2026-11-29T12:12:00Z" now={now} />);
    expect(screen.getByText('Reply due in 12 min')).not.toHaveClass('is-overdue');
    rerender(<DueChip due="2026-11-29T11:55:00Z" now={now} />);
    expect(screen.getByText('Reply overdue by 5 min')).toHaveClass('is-overdue');
    rerender(<DueChip due={null} now={now} />);
    expect(screen.queryByText(/Reply/)).not.toBeInTheDocument();
  });

  it('shows the queue and the numbers of the period and changes the targets', async () => {
    const asked: string[] = [];
    let saved: unknown = null;
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${base}/metrics?days=7`]: () => { asked.push('7'); return json(200, metrics()); },
      [`GET ${base}/metrics?days=30`]: () => { asked.push('30'); return json(200, metrics({ cases: 40 })); },
      [`PUT ${base}/targets`]: (init) => {
        saved = JSON.parse(String(init?.body));
        return json(200, { low: 1440, normal: 240, high: 60, urgent: 5 });
      },
    });
    const user = userEvent.setup();
    render(<SupportOverview organizationId={org} />);

    await user.click(await screen.findByText('Queue: 4 waiting'));
    const panel = screen.getByRole('region', { name: 'Support overview' });
    const value = (label: string) => within(panel).getByText(label).nextElementSibling;
    expect(value('Waiting for an agent')).toHaveTextContent('4');
    expect(value('Longest wait')).toHaveTextContent('1 h 30 min');
    expect(value('Past first-reply target')).toHaveTextContent('1');
    expect(within(panel).getByText('Urgent: 1 · High: 1 · Normal: 2')).toBeInTheDocument();
    expect(value('Median first reply')).toHaveTextContent('9 min');
    expect(value('First reply within target')).toHaveTextContent('80%');
    expect(value('Abandoned')).toHaveTextContent('2');
    expect(value('Handoffs')).toHaveTextContent('3');
    expect(within(panel).getByText(/Urgent 15 min · High 1 h · Normal 4 h · Low 1 day/)).toBeInTheDocument();

    await user.selectOptions(within(panel).getByLabelText('Period'), '30');
    await waitFor(() => expect(value('Cases')).toHaveTextContent('40'));
    expect(asked).toEqual(['7', '30']);

    await user.click(within(panel).getByRole('button', { name: 'Change' }));
    const urgent = within(panel).getByLabelText('Target for Urgent, in minutes');
    await user.clear(urgent);
    await user.type(urgent, '5');
    await user.click(within(panel).getByRole('button', { name: 'Save targets' }));
    await waitFor(() => expect(saved).toEqual({ low: 1440, normal: 240, high: 60, urgent: 5 }));
  });

  it('shows nothing to people who do not see the whole inbox', async () => {
    mockFetch({ [`GET ${base}/metrics?days=7`]: () => json(403, { code: 'forbidden' }) });
    const { container } = render(<SupportOverview organizationId={org} />);
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(container).toBeEmptyDOMElement();
  });
});
