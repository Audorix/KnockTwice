import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { useTranscription, VoiceText } from './transcripts';

vi.mock('../auth/AuthContext', () => ({ useAuth: () => ({ user: { id: 'ben' } }) }));

const url = '/api/v1/attachments/v1/transcript';
const receiver = { provider: 'OpenAICompatible', host: 'speech.example.org', local: false, shared: false };
const on = { available: true, reason: null, receiver };
const job = { state: 'waiting', text: null as string | null, error: null as string | null, nextAttemptAt: null as string | null, canCancel: true };

function Chat({ text = null, texts = [text] }: { text?: string | null; texts?: (string | null)[] }) {
  const transcription = useTranscription('c1');
  return (
    <>
      {transcription.dialog}
      {texts.map((t, i) => <VoiceText key={i} id="v1" text={t} transcription={transcription} pollMs={20} />)}
    </>
  );
}

function serve(routes: Parameters<typeof mockFetch>[0], availability: () => unknown = () => on) {
  let checks = 0;
  mockFetch({
    'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
    'GET /api/v1/conversations/c1/transcription': () => {
      checks++;
      return json(200, availability());
    },
    ...routes,
  });
  return () => checks;
}

describe('Voice notes as text (Phase 92)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    localStorage.clear();
    await i18n.changeLanguage('en');
  });

  it('asks before the first voice note goes out, waits and shows the text', async () => {
    let state = job;
    let asked = 0;
    serve({
      [`POST ${url}`]: () => {
        asked++;
        state = job;
        return json(202, state);
      },
      [`GET ${url}`]: () => json(200, state),
    });
    const user = userEvent.setup();
    const { unmount } = render(<Chat />);
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    const dialog = screen.getByRole('alertdialog');
    expect(dialog).toHaveTextContent('sent to speech.example.org');
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(asked).toBe(0);

    await user.click(screen.getByRole('button', { name: 'Turn into text' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByText('Waiting for its turn…')).toBeInTheDocument();
    state = { ...job, state: 'running' };
    expect(await screen.findByText('Turning into text…')).toBeInTheDocument();
    state = { ...job, state: 'done', text: 'See you at ten', canCancel: false };
    expect(await screen.findByText('See you at ten')).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    unmount();

    // The same receiver needs no second question.
    render(<Chat />);
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    await waitFor(() => expect(asked).toBe(2));
  });

  it('shows what came with the message without asking the server', async () => {
    const checks = serve({});
    render(<Chat texts={['Hello', '']} />);
    expect(screen.getByText('Hello')).toBeInTheDocument();
    expect(screen.getByText('No words were recognized.')).toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 30));
    expect(checks()).toBe(0);
  });

  it('checks once for a conversation and offers nothing where it is off', async () => {
    const checks = serve({}, () => ({ available: false, reason: 'ai_off', receiver: null }));
    render(<Chat texts={[null, null, null]} />);
    await waitFor(() => expect(checks()).toBe(1));
    await new Promise((resolve) => setTimeout(resolve, 30));
    expect(checks()).toBe(1);
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });

  it('can be cancelled by whoever asked, says why it failed and tries again', async () => {
    localStorage.setItem('chatx.transcription.receiver.ben', 'speech.example.org');
    let state = { ...job, state: 'running', canCancel: false };
    let available = true;
    let refuse = false;
    serve({
      [`POST ${url}`]: () => (refuse ? json(409, { code: 'ai_off' }) : json(202, state)),
      [`GET ${url}`]: () => json(200, state),
      [`POST ${url}/cancel`]: () => {
        state = { ...job, state: 'cancelled', canCancel: false };
        return json(200, state);
      },
    }, () => ({ ...on, available }));
    const user = userEvent.setup();
    render(<Chat />);
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByText('Turning into text…')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cancel' })).not.toBeInTheDocument();
    state = { ...job, state: 'running', canCancel: true };
    await user.click(await screen.findByRole('button', { name: 'Cancel' }));
    state = { ...job, state: 'failed', error: 'ai_key_rejected', canCancel: false };
    await user.click(await screen.findByRole('button', { name: 'Turn into text' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No text. The AI provider did not accept the API key.');

    // Switched off meanwhile: the reason stays, the button goes.
    refuse = true;
    available = false;
    await user.click(screen.getByRole('button', { name: 'Try again' }));
    await waitFor(() => expect(screen.queryByRole('button')).not.toBeInTheDocument());
    expect(screen.getByRole('alert')).toHaveTextContent('switched off');
  });
});
