import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { FakeHub } from '../../test/fakeHub';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { AuthProvider } from '../auth/AuthContext';
import { RealtimeProvider } from '../realtime/RealtimeContext';
import { ConversationView } from './ConversationView';

const path = '/api/v1/conversations/c1';
const ana = { id: 'a', displayName: 'Ana', avatar: { initials: 'A' } };
const dora = { id: 'v', displayName: 'Dora', avatar: { initials: 'D' } };
const me = {
  id: 'a', email: 'ana@example.org', emailConfirmed: true, displayName: 'Ana', status: 'active', requiresPasswordChange: false,
  preferences: { uiLanguage: 'en' }, roles: [], permissions: [],
};
const conversation = {
  id: 'c1', type: 'website', organizationId: 'o1', organizationName: 'Shop', title: 'Dora', counterpart: null, myRole: 'member', muted: false,
  lastSequence: 1, lastReadSequence: 1, unreadCount: 0, lastActivityAtUtc: '2026-12-22T10:00:00Z', supportStatus: 'open',
};
const participant = (user: typeof ana) => ({ user, role: 'member', joinedAtUtc: '2026-12-22T09:00:00Z', lastDeliveredSequence: 1, lastReadSequence: 1 });
const question = { id: 'm1', sequence: 1, kind: 'message', actor: dora, subject: null, text: null, body: '¿Dónde está mi pedido?', createdAtUtc: '2026-12-22T09:01:00Z', version: 1 };

describe('support cases in two languages (Phase 90)', () => {
  let state: { available: boolean; automatic: boolean; support: { customerLanguage: string | null } | null; [key: string]: unknown };
  let calls: string[];
  let sent: Record<string, unknown>[];
  let translate: (text: string, language: string) => Response;

  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    localStorage.clear();
    resetCsrfToken();
    await i18n.changeLanguage('en');
    calls = [];
    sent = [];
    state = {
      available: true, reason: null, receiver: { provider: 'Anthropic', host: 'api.anthropic.com', local: false, shared: false }, automatic: true,
      support: { customerLanguage: null },
    };
    translate = (text, language) => json(200, { translation: `[${language}] ${text}`, targetLanguage: language });
  });

  const show = () => {
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, { conversation, description: null, participants: [participant(ana), participant(dora)] }),
      [`GET ${path}/history`]: () => json(200, { items: [question], nextCursor: null, hasMore: false }),
      [`GET ${path}/translation`]: () => json(200, state),
      [`PUT ${path}/translation`]: (init) => json(200, (state = { ...state, ...(JSON.parse(String(init?.body)) as object) })),
      [`POST ${path}/customer-language/recognize`]: () => {
        calls.push('recognize');
        return json(200, { customerLanguage: 'es' });
      },
      [`PUT ${path}/customer-language`]: (init) => {
        const { language } = JSON.parse(String(init?.body)) as { language: string };
        calls.push(`language ${language}`);
        return json(200, { customerLanguage: language });
      },
      [`POST ${path}/messages/m1/translate`]: () => {
        calls.push('translate m1');
        return json(200, { translation: 'Where is my order?', targetLanguage: 'en' });
      },
      [`POST ${path}/translate-text`]: (init) => {
        const { text, targetLanguage } = JSON.parse(String(init?.body)) as { text: string; targetLanguage: string };
        calls.push(`${targetLanguage}: ${text}`);
        return translate(text, targetLanguage);
      },
      [`POST ${path}/messages`]: (init) => {
        const message = JSON.parse(String(init?.body)) as Record<string, unknown>;
        sent.push(message);
        return json(201, { ...question, id: `s${sent.length}`, sequence: 1 + sent.length, actor: ana, body: message.body, translatedTo: message.translatedTo ?? null, clientMessageId: message.clientMessageId });
      },
      [`GET ${path}/originals`]: () => json(200, sent.flatMap((m, i) => (m.originalBody ? [{ messageId: `s${i + 1}`, text: m.originalBody }] : []))),
      'GET /api/v1/drafts': () => json(200, []),
      'GET /api/v1/changes/cursor': () => json(200, { cursor: 'cur-1' }),
    });
    return render(
      <AuthProvider>
        <RealtimeProvider factory={() => new FakeHub().asHub()}>
          <ConversationView conversationId="c1" onChanged={() => undefined} />
        </RealtimeProvider>
      </AuthProvider>,
    );
  };
  const box = () => screen.getByPlaceholderText(/^Message|^Write/);

  it('reads the case translated and sends a reply only after the agent has checked it', async () => {
    const user = userEvent.setup();
    show();
    // No question first: the organization has decided.
    expect(await screen.findByText('Where is my order?')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByLabelText('Customer writes in')).toHaveDisplayValue('Español'));
    expect(calls.filter((c) => c === 'recognize')).toHaveLength(1);

    await user.type(box(), 'It ships today.{Enter}');
    const check = await screen.findByRole('group', { name: 'Check the translation before it is sent' });
    const translation = await within(check).findByLabelText('The customer gets (Español)');
    expect(translation).toHaveValue('[es] It ships today.');
    expect(sent).toHaveLength(0);

    await user.click(within(check).getByRole('button', { name: 'Translate back to check' }));
    expect(await within(check).findByText('[en] [es] It ships today.')).toBeInTheDocument();
    await user.clear(translation);
    await user.type(translation, 'Sale hoy.');
    expect(within(check).queryByText('[en] [es] It ships today.')).not.toBeInTheDocument(); // It belonged to the text before.
    await user.click(within(check).getByRole('button', { name: 'Send translation' }));

    expect(await screen.findByText('Sale hoy.')).toBeInTheDocument();
    expect(sent).toMatchObject([{ body: 'Sale hoy.', originalBody: 'It ships today.', translatedTo: 'es' }]);
    expect(screen.queryByRole('group', { name: 'Check the translation before it is sent' })).not.toBeInTheDocument();
    expect(await screen.findByText('Sent as a translation: Español')).toBeInTheDocument();
    await user.click(await screen.findByRole('button', { name: 'Show what was written' }));
    expect(screen.getByText('It ships today.')).toBeInTheDocument();
  });

  it('sends as written, goes back to the draft, and says why there is no translation', async () => {
    state.support = { customerLanguage: 'es' };
    translate = () => json(503, { code: 'ai_provider_unavailable', status: 503 });
    const user = userEvent.setup();
    show();
    await screen.findByText('Where is my order?');
    expect(calls).not.toContain('recognize');
    await user.type(box(), 'Hello{Enter}');
    expect(await screen.findByText(/The AI provider did not answer/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Change my text' }));
    expect(box()).toHaveValue('Hello');
    await user.type(box(), ' Dora{Enter}');
    await user.click(await screen.findByRole('button', { name: 'Send as written' }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0]).toMatchObject({ body: 'Hello Dora' });
    expect(sent[0]).not.toHaveProperty('originalBody');
  });

  it('asks nothing about a text that already is in the customer’s language', async () => {
    state.support = { customerLanguage: 'es' };
    translate = (text, language) => json(200, { translation: text, targetLanguage: language });
    const user = userEvent.setup();
    show();
    await screen.findByText('Where is my order?');
    await user.type(box(), 'Sale hoy.{Enter}');
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0]).not.toHaveProperty('translatedTo');
  });

  it('translates nothing when the customer writes in the agent’s language', async () => {
    state.support = { customerLanguage: 'es' };
    const user = userEvent.setup();
    show();
    await screen.findByText('Where is my order?');
    await user.selectOptions(screen.getByLabelText('Customer writes in'), 'en');
    await waitFor(() => expect(calls).toContain('language en'));
    await user.type(box(), 'Hello{Enter}');
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(calls).not.toContain('en: Hello');
  });

  it('stays as written for an agent who wants that, and where cases are not translated', async () => {
    state = { ...state, automatic: false, support: { customerLanguage: 'es' } };
    const user = userEvent.setup();
    const { unmount } = show();
    const start = await screen.findByRole('button', { name: 'Translate support cases for me' });
    expect(screen.getByText('¿Dónde está mi pedido?')).toBeInTheDocument();
    await user.type(box(), 'Hola{Enter}');
    await waitFor(() => expect(sent).toHaveLength(1));
    await user.click(start);
    expect(await screen.findByText('Where is my order?')).toBeInTheDocument();
    unmount();

    state = { ...state, automatic: false, support: null };
    show();
    expect(await screen.findByText('¿Dónde está mi pedido?')).toBeInTheDocument();
    expect(screen.queryByLabelText('Customer writes in')).not.toBeInTheDocument();
  });
});
