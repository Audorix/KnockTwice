import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationSpeechSection } from './OrganizationAiSection';
import { SpeechTrial } from './SpeechTrial';

const url = '/api/v1/organizations/o1/ai/speech';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const off = {
  capability: 'speech', source: 'off', canChange: true, provider: null, endpoint: null, model: null, hasKey: false, monthlyTokenLimit: null, monthlyMinuteLimit: null,
  receiver: null, offered: null, error: null, usage: [{ month: '2026-12', inputTokens: 0, outputTokens: 0, requests: 0, audioSeconds: 0 }],
};
const own = {
  ...off, source: 'own', provider: 'OpenAICompatible', endpoint: 'https://speech.example.org/v1', model: 'whisper-1', hasKey: true, monthlyMinuteLimit: 90,
  receiver: { provider: 'OpenAICompatible', host: 'speech.example.org', local: false, shared: false }, usage: [{ month: '2026-12', inputTokens: 0, outputTokens: 0, requests: 3, audioSeconds: 90 }],
};
const job = {
  id: 'j1', state: 'waiting', audioSeconds: 4, attempts: 0, maxAttempts: 3, requestedAt: '2026-12-26T10:00:00Z', nextAttemptAt: null as string | null,
  finishedAt: null, error: null as string | null, text: null as string | null,
};

class FakeRecorder {
  static isTypeSupported = (type: string) => type.startsWith('audio/webm');
  state = 'inactive';
  ondataavailable: ((event: { data: Blob }) => void) | null = null;
  onstop: (() => void) | null = null;
  start() {
    this.state = 'recording';
  }
  stop() {
    this.state = 'inactive';
    this.ondataavailable?.({ data: new Blob(['voice']) });
    this.onstop?.();
  }
}

describe('Speech to text of an organization (Phase 91)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
    vi.stubGlobal('MediaRecorder', FakeRecorder);
    Object.defineProperty(navigator, 'mediaDevices', { configurable: true, value: { getUserMedia: () => Promise.resolve({ getTracks: () => [] }) } });
    URL.createObjectURL = vi.fn(() => 'blob:voice');
    URL.revokeObjectURL = vi.fn();
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('is switched on with a limit in minutes and without a choice of Claude', async () => {
    const sent: unknown[] = [];
    let current: unknown = off;
    mockFetch({
      ...csrf,
      [`GET ${url}`]: () => json(200, current),
      [`GET ${url}/trial`]: () => json(200, { trial: null }),
      [`PUT ${url}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        current = own;
        return json(200, current);
      },
      [`DELETE ${url}`]: () => {
        current = off;
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationSpeechSection organizationId="o1" />);
    expect(await screen.findByText('Off: no recordings are sent to an AI provider.')).toBeInTheDocument();
    expect(screen.queryByLabelText('Service')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Record' })).not.toBeInTheDocument();
    await user.type(screen.getByLabelText('Address (API base URL)'), 'https://speech.example.org/v1');
    await user.type(screen.getByLabelText('Model'), 'whisper-1');
    await user.clear(screen.getByLabelText('Minutes of audio per month'));
    await user.type(screen.getByLabelText('Minutes of audio per month'), '90');
    await user.click(screen.getByRole('button', { name: 'Switch on' }));
    expect(await screen.findByText('On: recordings are sent to speech.example.org.')).toBeInTheDocument();
    expect(sent).toEqual([{ source: 'own', provider: 'OpenAICompatible', endpoint: 'https://speech.example.org/v1', model: 'whisper-1', monthlyMinuteLimit: 90 }]);
    expect(within(screen.getByRole('table', { name: 'This month: 1.5 of 90 minutes' })).getByText('1.5')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Switch off' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Switch off' }));
    expect(await screen.findByText('Off: no recordings are sent to an AI provider.')).toBeInTheDocument();
  });

  it('lets administrators see it, without trying it', async () => {
    mockFetch({ [`GET ${url}`]: () => json(200, { ...own, canChange: false }) });
    render(<OrganizationSpeechSection organizationId="o1" />);
    expect(await screen.findByText('On: recordings are sent to speech.example.org.')).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });

  it('allows voice notes separately, after a question (Phase 92)', async () => {
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${url}`]: () => json(200, { ...own, voiceNotes: false }),
      [`GET ${url}/trial`]: () => json(200, { trial: null }),
      [`PUT ${url}/voice-notes`]: (init) => {
        const { allowed } = JSON.parse(String(init?.body)) as { allowed: boolean };
        sent.push(allowed);
        return json(200, { ...own, voiceNotes: allowed });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationSpeechSection organizationId="o1" />);
    expect(await screen.findByText('Off: voice notes are not sent.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Allow voice notes' }));
    expect(sent).toEqual([]);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Allow voice notes' }));
    expect(await screen.findByText('On: people can have voice notes turned into text.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Stop allowing voice notes' }));
    expect(await screen.findByText('Off: voice notes are not sent.')).toBeInTheDocument();
    expect(sent).toEqual([true, false]);
  });

  it('records, waits, tries again and shows the text', async () => {
    let trial: typeof job | null = null;
    const calls: string[] = [];
    mockFetch({
      ...csrf,
      [`GET ${url}/trial`]: () => json(200, { trial }),
      [`POST ${url}/trial`]: () => {
        trial = job;
        return json(202, { trial });
      },
      [`POST ${url}/trial/j1/retry`]: () => {
        calls.push('retry');
        trial = { ...job, state: 'running', attempts: 1 };
        return json(200, { trial });
      },
      [`DELETE ${url}/trial`]: () => {
        calls.push('remove');
        trial = null;
        return new Response(null, { status: 204 });
      },
    });
    const finished = vi.fn();
    const user = userEvent.setup();
    render(<SpeechTrial organizationId="o1" onFinished={finished} pollMs={20} />);
    await user.click(await screen.findByRole('button', { name: 'Record' }));
    expect(await screen.findByText('Up to 1:00')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Stop' }));
    await user.click(screen.getByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByText('Waiting for its turn…')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Record' })).not.toBeInTheDocument();

    trial = { ...job, attempts: 1, nextAttemptAt: '2026-12-26T10:00:15Z', error: 'ai_provider_unavailable' };
    expect(await screen.findByText(/^Attempt 2 of 3 at /)).toBeInTheDocument();
    expect(screen.getByText('The AI provider did not answer. Check the address, or try again later.')).toBeInTheDocument();
    trial = { ...job, state: 'failed', attempts: 3, error: 'ai_provider_unavailable' };
    expect(await screen.findByText('It did not work')).toBeInTheDocument();
    await waitFor(() => expect(finished).toHaveBeenCalledTimes(1));

    await user.click(screen.getByRole('button', { name: 'Try again' }));
    expect(await screen.findByText('The provider is working on it…')).toBeInTheDocument();
    trial = { ...job, state: 'done', attempts: 1, text: 'Hello everybody' };
    expect(await screen.findByText('Hello everybody')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Delete' }));
    await waitFor(() => expect(screen.queryByText('Hello everybody')).not.toBeInTheDocument());
    expect(calls).toEqual(['retry', 'remove']);
  });

  it('cancels, and says when nobody spoke', async () => {
    let trial = { ...job, state: 'running', attempts: 1 };
    mockFetch({
      ...csrf,
      [`GET ${url}/trial`]: () => json(200, { trial }),
      [`POST ${url}/trial/j1/cancel`]: () => {
        trial = { ...job, state: 'cancelled', attempts: 1 };
        return json(200, { trial });
      },
    });
    const user = userEvent.setup();
    const { unmount } = render(<SpeechTrial organizationId="o1" onFinished={() => undefined} pollMs={20} />);
    await user.click(await screen.findByRole('button', { name: 'Cancel' }));
    expect(await screen.findByText('Cancelled')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Record' })).toBeInTheDocument();
    unmount();

    trial = { ...job, state: 'done', attempts: 1, text: '' };
    render(<SpeechTrial organizationId="o1" onFinished={() => undefined} pollMs={20} />);
    expect(await screen.findByText('No words were recognized.')).toBeInTheDocument();
  });
});
