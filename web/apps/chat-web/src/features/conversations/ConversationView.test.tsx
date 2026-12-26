import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { authConfig, json, mockFetch } from '../../test/fetchRoutes';
import { FakeHub } from '../../test/fakeHub';
import { AuthProvider } from '../auth/AuthContext';
import { RealtimeProvider } from '../realtime/RealtimeContext';
import { ConversationView } from './ConversationView';

const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
const ben = { id: 'u-ben', displayName: 'Ben', avatar: { initials: 'B' } };
const me = { ...ana, email: 'ana@example.org', emailConfirmed: true, preferences: { uiLanguage: 'en' }, hasPassword: true, externalProviders: [], roles: [], permissions: [] };

const conversation = {
  id: 'c1',
  type: 'direct',
  scope: 'personal',
  organizationId: null,
  organizationName: null,
  title: 'Ben',
  counterpart: ben,
  myRole: 'member',
  muted: false,
  lastSequence: 2,
  lastReadSequence: 2,
  unreadCount: 0,
  lastActivityAtUtc: '2026-11-22T10:00:00Z',
};

const detail = (benDelivered: number, benRead: number) => ({
  conversation,
  description: null,
  participants: [
    { user: ana, role: 'member', joinedAtUtc: '2026-11-22T09:00:00Z', lastDeliveredSequence: 3, lastReadSequence: 3 },
    { user: ben, role: 'member', joinedAtUtc: '2026-11-22T09:00:00Z', lastDeliveredSequence: benDelivered, lastReadSequence: benRead },
  ],
});

const history = {
  items: [
    { id: 'e1', sequence: 1, kind: 'created', actor: ana, subject: null, text: null, createdAtUtc: '2026-11-22T09:00:00Z' },
    { id: 'm1', sequence: 2, kind: 'message', actor: ben, subject: null, text: null, body: 'Hi Ana!\nHow are you?', createdAtUtc: '2026-11-22T09:01:00Z', version: 1, clientMessageId: 'b-1' },
  ],
  nextCursor: null,
  hasMore: false,
};

describe('ConversationView', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('catches up after a reconnect with what changed while away, without reloading history', async () => {
    const hub = new FakeHub();
    let historyLoads = 0;
    const asked: string[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(2, 2)),
      'GET /api/v1/conversations/c1/history': () => {
        historyLoads++;
        return json(200, history);
      },
      'GET /api/v1/changes/cursor': () => json(200, { cursor: 'cur-1' }),
      'GET /api/v1/changes?since=cur-1': () => {
        asked.push('cur-1');
        return json(200, {
          reset: false,
          cursor: 'cur-2',
          conversationIds: ['c1'],
          entries: [
            { conversationId: 'c1', entry: { ...history.items[1], body: 'Hello again, Ana', version: 2, editedAtUtc: '2026-11-22T09:05:00Z' } },
            { conversationId: 'c1', entry: { id: 'm4', sequence: 3, kind: 'message', actor: ben, subject: null, text: null, body: 'Missed while away', createdAtUtc: '2026-11-22T09:06:00Z', version: 1, clientMessageId: 'b-4' } },
            { conversationId: 'c-other', entry: { id: 'x1', sequence: 9, kind: 'message', actor: ben, subject: null, text: null, body: 'Another chat', createdAtUtc: '2026-11-22T09:06:00Z', version: 1 } },
          ],
        });
      },
      'POST /api/v1/conversations/c1/delivered': () => json(200, { lastDeliveredSequence: 3 }),
      'POST /api/v1/conversations/c1/read': () => json(200, { lastReadSequence: 3, unreadCount: 0 }),
    });
    render(
      <AuthProvider>
        <RealtimeProvider factory={() => hub.asHub()}>
          <ConversationView conversationId="c1" onChanged={() => undefined} />
        </RealtimeProvider>
      </AuthProvider>,
    );

    expect(await screen.findByText(/How are you\?/)).toBeInTheDocument();
    await waitFor(() => expect(hub.start).toHaveBeenCalled());
    const loadsBefore = historyLoads;
    hub.reconnect();

    expect(await screen.findByText('Missed while away')).toBeInTheDocument();
    expect(screen.getByText('Hello again, Ana')).toBeInTheDocument();
    expect(screen.queryByText(/How are you\?/)).not.toBeInTheDocument();
    expect(screen.queryByText('Another chat')).not.toBeInTheDocument();
    expect(asked).toEqual(['cur-1']);
    expect(historyLoads).toBe(loadsBefore);
  });

  describe('translation (Phases 88 and 89)', () => {
    const receiver = { provider: 'Anthropic', host: 'api.anthropic.com', local: false, shared: false };
    const asked: string[] = [];
    let availability: Record<string, unknown>;
    let translate: (id: string, language: string) => Response | Promise<Response>;
    let preferences: Record<string, unknown>;
    const root = { ...history.items[1]!, thread: { replyCount: 1, lastReplyAtUtc: '2026-11-22T09:05:00Z' } };
    const reply = { ...history.items[1]!, id: 'r1', sequence: 3, body: 'Hasta luego', threadRootId: 'm1' };

    const show = () => {
      const post = (id: string) => (init: RequestInit | undefined) => {
        const { targetLanguage } = JSON.parse(String(init?.body)) as { targetLanguage: string };
        asked.push(`${id} ${targetLanguage}`);
        return translate(id, targetLanguage);
      };
      mockFetch({
        'GET /api/v1/auth/config': () => json(200, authConfig),
        'GET /api/v1/users/me': () => json(200, { ...me, preferences }),
        'PUT /api/v1/users/me/preferences': (init) => {
          preferences = { ...preferences, ...(JSON.parse(String(init?.body)) as object) };
          return json(200, { ...me, preferences });
        },
        'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
        'GET /api/v1/conversations/c1': () => json(200, detail(2, 2)),
        'GET /api/v1/conversations/c1/history': () => json(200, { ...history, items: [history.items[0], root] }),
        'GET /api/v1/conversations/c1/translation': () => json(200, availability),
        'PUT /api/v1/conversations/c1/translation': (init) => {
          availability = { ...availability, ...(JSON.parse(String(init?.body)) as object) };
          return json(200, availability);
        },
        'POST /api/v1/conversations/c1/messages/m1/translate': post('m1'),
        'POST /api/v1/conversations/c1/messages/r1/translate': post('r1'),
        'GET /api/v1/conversations/c1/messages/m1/thread': () => json(200, { root, items: [reply], nextCursor: null, hasMore: false, following: true, lastReadSequence: 3 }),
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

    beforeEach(() => {
      localStorage.clear();
      asked.length = 0;
      preferences = { uiLanguage: 'en', translationLanguage: null };
      availability = { available: true, reason: null, receiver, automatic: false };
      translate = (id, language) => json(200, { translation: `[${language}] ${id}`, targetLanguage: language });
    });

    it('is offered only where it is possible', async () => {
      availability = { available: false, reason: 'ai_off', receiver: null, automatic: false };
      show();
      expect(await screen.findByText(/How are you\?/)).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: /Translate/ })).not.toBeInTheDocument();
      await userEvent.setup().click(screen.getByRole('button', { name: 'More actions' }));
      expect(screen.queryByRole('menuitem', { name: /Translate/ })).not.toBeInTheDocument();
    });

    it('asks once before text is sent, and shows the original when wanted', async () => {
      const user = userEvent.setup();
      show();
      await user.click(await screen.findByRole('button', { name: 'Translate to English' }));
      const dialog = screen.getByRole('alertdialog');
      expect(within(dialog).getByText(/is sent to Claude by Anthropic \(api\.anthropic\.com\)/)).toBeInTheDocument();
      await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
      expect(asked).toEqual([]);

      await user.click(screen.getByRole('button', { name: 'Translate to English' }));
      await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Translate' }));
      expect(await screen.findByText('[en] m1')).toBeInTheDocument();
      expect(screen.getByText('Translated to English')).toBeInTheDocument();
      expect(screen.queryByText(/How are you\?/)).not.toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: 'Show original' }));
      expect(within(screen.getByRole('group', { name: 'Original message' })).getByText(/How are you\?/)).toBeInTheDocument();
      expect(screen.getByText('[en] m1')).toBeInTheDocument();
      await user.click(screen.getByRole('button', { name: 'Hide original' }));
      expect(screen.queryByText(/How are you\?/)).not.toBeInTheDocument();

      // The thread shows the same translation; its replies are translated on request, without asking again.
      await user.click(screen.getByRole('button', { name: /1 reply/ }));
      const thread = await screen.findByRole('complementary');
      expect(await within(thread).findByText('[en] m1')).toBeInTheDocument();
      await user.click(within(thread).getByRole('button', { name: 'Translate to English' }));
      expect(await within(thread).findByText('[en] r1')).toBeInTheDocument();
      expect(asked).toEqual(['m1 en', 'r1 en']);
    });

    it('says why a message was not translated', async () => {
      localStorage.setItem(`chatx.translation.receiver.${me.id}`, 'Claude by Anthropic (api.anthropic.com)');
      translate = () => json(503, { code: 'ai_declined', status: 503 });
      const user = userEvent.setup();
      show();
      await user.click(await screen.findByRole('button', { name: 'Translate to English' }));
      expect(await screen.findByText('Not translated. The AI provider declined to translate this text.')).toBeInTheDocument();
      translate = () => json(200, { translation: 'Hi Ana!\nHow are you?', targetLanguage: 'en' });
      await user.click(screen.getByRole('button', { name: 'Translate to English' }));
      expect(await screen.findByText('This message already is in English.')).toBeInTheDocument();
    });

    it('translates a whole chat for its reader, in the language of the account', async () => {
      localStorage.setItem(`chatx.translation.receiver.${me.id}`, 'Claude by Anthropic (api.anthropic.com)');
      const user = userEvent.setup();
      show();
      await screen.findByRole('button', { name: 'Translate to English' });
      await user.click(screen.getByRole('button', { name: 'More actions' }));
      await user.click(screen.getByRole('menuitem', { name: 'Translate this chat for me' }));
      expect(await screen.findByText('[en] m1')).toBeInTheDocument();
      expect(availability.automatic).toBe(true);

      await user.selectOptions(screen.getByLabelText('Translated to'), 'fr');
      expect(await screen.findByText('[fr] m1')).toBeInTheDocument();
      expect(preferences.translationLanguage).toBe('fr');

      await user.click(screen.getByRole('button', { name: 'Stop translating' }));
      expect(await screen.findByText(/How are you\?/)).toBeInTheDocument();
      expect(availability.automatic).toBe(false);
      expect(asked).toEqual(['m1 en', 'm1 fr']);
    });

    it('does not show a translation that arrives after switching it off', async () => {
      localStorage.setItem(`chatx.translation.receiver.${me.id}`, 'Claude by Anthropic (api.anthropic.com)');
      availability = { ...availability, automatic: true };
      let answer: (response: Response) => void = () => undefined;
      translate = () => new Promise((resolve) => { answer = resolve; });
      const user = userEvent.setup();
      show();
      await waitFor(() => expect(asked).toEqual(['m1 en']));
      await user.click(screen.getByRole('button', { name: 'Stop translating' }));
      await waitFor(() => expect(screen.queryByRole('button', { name: 'Stop translating' })).not.toBeInTheDocument());
      answer(json(200, { translation: 'Too late', targetLanguage: 'en' }));
      await new Promise((resolve) => setTimeout(resolve, 20));
      expect(screen.queryByText('Too late')).not.toBeInTheDocument();
      expect(screen.getByText(/How are you\?/)).toBeInTheDocument();
    });

    it('waits when the provider fails, and stops at the limit', async () => {
      localStorage.setItem(`chatx.translation.receiver.${me.id}`, 'Claude by Anthropic (api.anthropic.com)');
      availability = { ...availability, automatic: true };
      translate = () => json(503, { code: 'ai_provider_unavailable', status: 503 });
      const user = userEvent.setup();
      show();
      expect(await screen.findByText(/The AI provider did not answer/)).toBeInTheDocument();
      expect(screen.getByText(/How are you\?/)).toBeInTheDocument();
      expect(asked).toHaveLength(1);
      translate = () => {
        availability = { ...availability, available: false, reason: 'ai_limit_reached', receiver: null };
        return json(409, { code: 'ai_limit_reached', status: 409 });
      };
      await user.click(screen.getByRole('button', { name: 'Retry' }));
      expect(await screen.findByText('Translation is paused: this month’s limit is reached.')).toBeInTheDocument();
      expect(asked).toHaveLength(2);
      expect(screen.getByRole('button', { name: 'Stop translating' })).toBeInTheDocument();
    });
  });

  it('restores a message you deleted, and erases one for good (Phase 78)', async () => {
    const calls: string[] = [];
    const tombstone = (id: string, sequence: number, actor: typeof ana) => ({
      id, sequence, kind: 'message', actor, subject: null, text: null, body: null, createdAtUtc: '2026-11-22T09:10:00Z', deletedAtUtc: '2026-11-22T09:11:00Z', version: 2,
    });
    const kept = (id: string, sequence: number, body: string) => ({
      id, sequence, author: ana, body, attachments: [{ id: `f-${id}`, fileName: `${id}.pdf`, contentType: 'application/pdf', kind: 'file', size: 10 }],
      threadRootId: null, createdAtUtc: '2026-11-22T09:10:00Z', deletedAtUtc: '2026-11-22T09:11:00Z', restorableUntilUtc: '2026-12-22T09:11:00Z',
    });
    let items = [kept('d2', 11, 'Second draft'), kept('d1', 10, 'First draft')];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(12, 12)),
      'GET /api/v1/conversations/c1/history': () =>
        json(200, { ...history, items: [...history.items, tombstone('d1', 10, ana), tombstone('d2', 11, ana), tombstone('d3', 12, ben)] }),
      'GET /api/v1/conversations/c1/deleted-messages': () => json(200, { windowDays: 30, items }),
      'POST /api/v1/conversations/c1/messages/d1/restore': () => {
        calls.push('restore d1');
        items = items.filter((i) => i.id !== 'd1');
        return json(200, { ...tombstone('d1', 10, ana), body: 'First draft', deletedAtUtc: null, version: 3 });
      },
      'DELETE /api/v1/conversations/c1/deleted-messages/d2': () => {
        calls.push('erase d2');
        items = [];
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    // Two of the three deleted messages are mine to restore; their text is not in the timeline.
    await waitFor(() => expect(screen.getAllByRole('button', { name: 'Restore' })).toHaveLength(2));
    expect(screen.getAllByText('This message was deleted.')).toHaveLength(3);
    expect(screen.queryByText('First draft')).not.toBeInTheDocument();
    await user.click(screen.getAllByRole('button', { name: 'Restore' })[0]!);
    expect(await screen.findByText('First draft')).toBeInTheDocument();
    await waitFor(() => expect(screen.getAllByRole('button', { name: 'Restore' })).toHaveLength(1));

    await user.click(screen.getByRole('button', { name: 'More actions' }));
    await user.click(await screen.findByRole('menuitem', { name: 'Recently deleted (1)' }));
    const dialog = await screen.findByRole('dialog', { name: 'Recently deleted' });
    expect(within(dialog).getByText('Second draft')).toBeInTheDocument();
    expect(within(dialog).getByText('d2.pdf')).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Delete for good' }));
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete for good' }));
    expect(await within(dialog).findByText('Nothing to restore.')).toBeInTheDocument();
    expect(calls).toEqual(['restore d1', 'erase d2']);
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog', { name: 'Recently deleted' })).not.toBeInTheDocument();
  });

  it('sends a reply with a client message id and shows its receipt', async () => {
    const sent: Record<string, unknown>[] = [];
    let benRead = 0;
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(3, benRead)),
      'GET /api/v1/conversations/c1/history': () => json(200, history),
      'POST /api/v1/conversations/c1/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        sent.push(body);
        benRead = 0;
        return json(201, {
          id: 'm2', sequence: 3, kind: 'message', actor: ana, subject: null, text: null, body: body.body, createdAtUtc: new Date().toISOString(),
          version: 1, clientMessageId: body.clientMessageId, replyTo: { id: 'm1', sequence: 2, author: ben, excerpt: 'Hi Ana!', deleted: false },
        });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    expect(await screen.findByText(/Hi Ana!/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reply' }));
    expect(screen.getByText(/Replying to Ben/)).toBeInTheDocument();
    await user.type(screen.getByLabelText('Message'), 'Great, thanks!{Enter}');

    expect(await screen.findByText('Great, thanks!')).toBeInTheDocument();
    expect(sent).toHaveLength(1);
    expect(sent[0]).toMatchObject({ body: 'Great, thanks!', replyToId: 'm1' });
    expect(String(sent[0]!.clientMessageId)).toMatch(/.{8,}/);
    // Ben's device acknowledged position 3 but has not read it.
    expect(await screen.findByText(/Delivered/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Edit' })).toBeInTheDocument();
    expect(screen.getByLabelText('Message')).toHaveValue('');
  });

  it('uploads a chosen file, sends it with the message and shows received files', async () => {
    const sent: Record<string, unknown>[] = [];
    const uploads: string[] = [];
    const withFiles = {
      ...history,
      items: [
        ...history.items,
        {
          id: 'm3', sequence: 3, kind: 'message', actor: ben, subject: null, text: null, body: '', createdAtUtc: '2026-11-22T09:02:00Z', version: 1, clientMessageId: 'b-2',
          attachments: [
            { id: 'a-photo', fileName: 'beach.png', contentType: 'image/png', kind: 'image', size: 2048 },
            { id: 'a-doc', fileName: 'plan.pdf', contentType: 'application/pdf', kind: 'file', size: 1536 },
          ],
        },
      ],
    };
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/attachments/limits': () =>
        json(200, { maxFileSize: 1024 * 1024, maxPerMessage: 10, userQuota: 0, allowedExtensions: ['pdf', 'png', 'txt'], scanningEnabled: false }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(3, 3)),
      'GET /api/v1/conversations/c1/history': () => json(200, withFiles),
      'POST /api/v1/conversations/c1/attachments': (init) => {
        const file = (init?.body as FormData).get('file') as File;
        uploads.push(file.name);
        return json(201, { id: 'a-new', conversationId: 'c1', fileName: file.name, contentType: 'text/plain', kind: 'file', size: file.size, status: 'ready', messageId: null, createdAtUtc: new Date().toISOString() });
      },
      'POST /api/v1/conversations/c1/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        sent.push(body);
        return json(201, {
          id: 'm4', sequence: 4, kind: 'message', actor: ana, subject: null, text: null, body: body.body, createdAtUtc: new Date().toISOString(), version: 1,
          clientMessageId: body.clientMessageId, attachments: [{ id: 'a-new', fileName: 'notes.txt', contentType: 'text/plain', kind: 'file', size: 5 }],
        });
      },
    });
    // The picker's accept filter is bypassed, as a drag-and-drop or another browser could.
    const user = userEvent.setup({ applyAccept: false });
    render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    // Received files: an inline image preview and a download card.
    expect(await screen.findByRole('img', { name: 'beach.png' })).toHaveAttribute('src', '/api/v1/attachments/a-photo/content');
    expect(screen.getByRole('link', { name: 'Download plan.pdf' })).toHaveAttribute('href', '/api/v1/attachments/a-doc/content?download=true');

    // A file type the installation does not allow is refused before uploading.
    await user.upload(screen.getByLabelText('Attach files'), new File(['MZ'], 'tool.exe'));
    expect(await screen.findByText(/tool\.exe: this type of file is not allowed/)).toBeInTheDocument();

    await user.upload(screen.getByLabelText('Attach files'), new File(['hello'], 'notes.txt', { type: 'text/plain' }));
    expect(await screen.findByText('5 B')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Send' }));

    expect(await screen.findByRole('link', { name: 'Download notes.txt' })).toBeInTheDocument();
    expect(uploads).toEqual(['notes.txt']);
    expect(sent[0]).toMatchObject({ body: '', attachmentIds: ['a-new'] });
    expect(screen.queryByRole('button', { name: 'Remove notes.txt' })).not.toBeInTheDocument();
  });

  it('keeps a failed message with a retry that reuses the same client message id', async () => {
    const ids: unknown[] = [];
    let fail = true;
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(2, 2)),
      'GET /api/v1/conversations/c1/history': () => json(200, history),
      'POST /api/v1/conversations/c1/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        ids.push(body.clientMessageId);
        if (fail) return json(503, { code: 'service_unavailable' });
        return json(200, { id: 'm2', sequence: 3, kind: 'message', actor: ana, subject: null, text: null, body: body.body, createdAtUtc: new Date().toISOString(), version: 1, clientMessageId: body.clientMessageId });
      },
    });
    const user = userEvent.setup();
    const view = () => (
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>
    );
    const first = render(view());

    await screen.findByText(/Hi Ana!/);
    await user.type(screen.getByLabelText('Message'), 'Hello?');
    await user.click(screen.getByRole('button', { name: 'Send' }));
    // Phase 64: a server that cannot be reached is not an error; the message waits in this browser.
    expect(await screen.findByText('Not sent yet. It is sent when the connection is back.')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(localStorage.getItem('chatx.outbox.u-ana.c1')).toContain('Hello?');

    // A reload: the message is still there and is sent again on its own, with the same id.
    first.unmount();
    fail = false;
    render(view());
    expect(await screen.findByText(/Sent$/)).toBeInTheDocument();
    expect(screen.queryByText(/Not sent/)).not.toBeInTheDocument();
    expect(screen.getAllByText('Hello?')).toHaveLength(1);
    expect(ids).toHaveLength(2);
    expect(ids[0]).toBe(ids[1]);
    await waitFor(() => expect(localStorage.getItem('chatx.outbox.u-ana.c1')).toBeNull());
  });

  it('shows a refused message with Retry and Discard and keeps the draft in this browser (Phase 64)', async () => {
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(2, 2)),
      'GET /api/v1/conversations/c1/history': () => json(200, history),
      'GET /api/v1/drafts': () => json(200, []),
      'PUT /api/v1/conversations/c1/draft': () => json(503, { code: 'service_unavailable' }),
      'POST /api/v1/conversations/c1/messages': () => json(403, { code: 'forbidden' }),
    });
    const user = userEvent.setup();
    const view = () => (
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>
    );
    const first = render(view());
    await screen.findByText(/Hi Ana!/);

    await user.type(screen.getByLabelText('Message'), 'Refused');
    await user.click(screen.getByRole('button', { name: 'Send' }));
    expect(await screen.findByText('Not sent.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Discard' }));
    expect(screen.queryByText('Refused')).not.toBeInTheDocument();

    // The server cannot save the draft: the copy in this browser brings it back after a reload.
    await user.type(screen.getByLabelText('Message'), 'Half a thought');
    first.unmount();
    render(view());
    await screen.findByText(/Hi Ana!/);
    await waitFor(() => expect(screen.getByLabelText('Message')).toHaveValue('Half a thought'));
  });

  it('suggests people after @, sends their ids and changes the notification level (Phase 17)', async () => {
    const sent: Record<string, unknown>[] = [];
    const settings: Record<string, unknown>[] = [];
    const carl = { id: 'u-carl', displayName: 'Carl Diaz', avatar: { initials: 'C' } };
    const group = { ...conversation, type: 'group', title: 'Team', counterpart: null, myRole: 'member' };
    const groupDetail = {
      conversation: group,
      description: null,
      participants: [
        { user: ana, role: 'member', joinedAtUtc: '2026-11-22T09:00:00Z', lastDeliveredSequence: 2, lastReadSequence: 2 },
        { user: ben, role: 'member', joinedAtUtc: '2026-11-22T09:00:00Z', lastDeliveredSequence: 2, lastReadSequence: 2 },
        { user: carl, role: 'member', joinedAtUtc: '2026-11-22T09:00:00Z', lastDeliveredSequence: 2, lastReadSequence: 2 },
      ],
    };
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, groupDetail),
      'GET /api/v1/conversations/c1/history': () => json(200, history),
      'PUT /api/v1/conversations/c1/settings': (init) => {
        settings.push(JSON.parse(String(init?.body)) as Record<string, unknown>);
        return json(200, { ...group, notificationLevel: 'mentions', muted: true });
      },
      'POST /api/v1/conversations/c1/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        sent.push(body);
        return json(201, { id: 'm9', sequence: 3, kind: 'message', actor: ana, subject: null, text: null, body: body.body, createdAtUtc: new Date().toISOString(), version: 1, clientMessageId: body.clientMessageId });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    const box = await screen.findByLabelText('Message');
    await user.type(box, 'Hi @');
    // Small groups offer @everyone and @here as well as the people.
    expect(await screen.findByRole('option', { name: /@everyone/ })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: /Ben/ })).toBeInTheDocument();
    await user.type(box, 'ca');
    const option = await screen.findByRole('option', { name: /Carl Diaz/ });
    expect(option).toHaveAttribute('aria-selected', 'true');
    expect(screen.queryByRole('option', { name: /@everyone/ })).not.toBeInTheDocument();
    await user.keyboard('{Enter}');
    expect(box).toHaveValue('Hi @Carl Diaz ');
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument();
    await user.type(box, 'see this{Enter}');
    expect(sent[0]).toMatchObject({ body: 'Hi @Carl Diaz see this', mentionUserIds: ['u-carl'] });

    await user.selectOptions(screen.getByLabelText('Notifications'), 'mentions');
    expect(settings).toEqual([{ notificationLevel: 'mentions' }]);
  });

  it('saves, pins and forwards a message, and opens at a linked message (Phase 18)', async () => {
    const calls: string[] = [];
    let pinned = false;
    const pinnedEntry = { ...history.items[1], pinned: true };
    window.history.replaceState(null, '', '/conversations?id=c1&message=m1');
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(3, 3)),
      'GET /api/v1/conversations/c1/history': () =>
        json(200, { ...history, items: [history.items[0], pinned ? pinnedEntry : history.items[1]] }),
      'GET /api/v1/conversations/c1/pins': () =>
        json(200, pinned ? [{ entry: pinnedEntry, pinnedBy: ana, pinnedAtUtc: '2026-11-23T10:00:00Z' }] : []),
      'PUT /api/v1/conversations/c1/messages/m1/saved': (init) => {
        calls.push(`saved ${String(init?.body)}`);
        return new Response(null, { status: 204 });
      },
      'PUT /api/v1/conversations/c1/messages/m1/pin': (init) => {
        calls.push(`pin ${String(init?.body)}`);
        pinned = true;
        return new Response(null, { status: 204 });
      },
      'GET /api/v1/conversations': () => json(200, [conversation, { ...conversation, id: 'c9', title: 'Trip planning', type: 'group', counterpart: null }]),
      'POST /api/v1/conversations/c1/messages/m1/forward': (init) => {
        calls.push(`forward ${String(init?.body)}`);
        return json(201, { ...history.items[1], id: 'm50', forwardedFrom: ben });
      },
    });
    const user = userEvent.setup();
    const { container } = render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    // Opened at the linked message: it is highlighted.
    expect(await screen.findByText(/Hi Ana!/)).toBeInTheDocument();
    await waitFor(() => expect(container.querySelector('#msg-m1')).toHaveClass('is-highlighted'));

    await user.click(screen.getByRole('button', { name: 'More' }));
    expect(screen.getByRole('menu').parentElement).toBe(document.body);
    await user.click(screen.getByRole('menuitem', { name: 'Save' }));
    expect(await screen.findByText('Message saved.')).toBeInTheDocument();
    expect(calls).toContain('saved {"saved":true}');

    await user.click(screen.getByRole('button', { name: 'More' }));
    await user.click(screen.getByRole('menuitem', { name: 'Pin' }));
    expect(await screen.findByRole('button', { name: '1 pinned' })).toBeInTheDocument();
    expect(calls).toContain('pin {"pinned":true}');
    await user.click(screen.getByRole('button', { name: '1 pinned' }));
    expect(screen.getByText(/Pinned by Ana/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'More' }));
    await user.click(screen.getByRole('menuitem', { name: 'Forward' }));
    const dialog = await screen.findByRole('dialog', { name: 'Forward message' });
    await user.click(within(dialog).getByLabelText('Trip planning'));
    await user.type(within(dialog).getByLabelText('Add a comment (optional)'), 'FYI');
    await user.click(within(dialog).getByRole('button', { name: 'Forward' }));
    expect(await screen.findByText('Message forwarded.')).toBeInTheDocument();
    const forward = JSON.parse(calls.find((c) => c.startsWith('forward '))!.slice(8)) as Record<string, unknown>;
    expect(forward).toMatchObject({ targetConversationId: 'c9', comment: 'FYI' });
    expect(String(forward.clientMessageId)).toMatch(/.{8,}/);

    // Phase 63: a link that opens the conversation at the message.
    await user.click(screen.getByRole('button', { name: 'More' }));
    await user.click(screen.getByRole('menuitem', { name: 'Copy link' }));
    expect(await screen.findByText('Link copied.')).toBeInTheDocument();
    expect(await navigator.clipboard.readText()).toBe(`${window.location.origin}/conversations?id=c1&message=m1`);
    window.history.replaceState(null, '', '/');
  });

  it('lists pinned files with messages, leads to the message and unpins (Phase 71)', async () => {
    const calls: string[] = [];
    let filePinned = true;
    const file = { id: 'a1', fileName: 'plan.pdf', contentType: 'application/pdf', kind: 'file', size: 2048 };
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(3, 3)),
      'GET /api/v1/conversations/c1/history': () => json(200, history),
      'GET /api/v1/conversations/c1/pins': () => json(200, []),
      'GET /api/v1/conversations/c1/pins/files': () =>
        json(200, filePinned
          ? [{ file: { file, messageId: 'm1', sequence: 2, author: ana, sharedAtUtc: '2026-12-08T10:00:00Z', pinned: true }, pinnedBy: ana, pinnedAtUtc: '2026-12-08T11:00:00Z' }]
          : []),
      'PUT /api/v1/conversations/c1/files/a1/pin': (init) => {
        calls.push(String(init?.body));
        filePinned = false;
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    const { container } = render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    await user.click(await screen.findByRole('button', { name: '1 pinned' }));
    const files = screen.getByRole('list', { name: '1 pinned file' });
    expect(within(files).getByText('plan.pdf', { selector: 'strong' })).toBeInTheDocument();
    expect(within(files).getByRole('link', { name: 'Download plan.pdf' })).toHaveAttribute('href', '/api/v1/attachments/a1/content?download=true');
    await user.click(within(files).getByRole('button', { name: /plan\.pdf.*Pinned by Ana/ }));
    await waitFor(() => expect(container.querySelector('#msg-m1')).toHaveClass('is-highlighted'));

    await user.click(screen.getByRole('button', { name: '1 pinned' }));
    await user.click(within(screen.getByRole('list', { name: '1 pinned file' })).getByRole('button', { name: 'Unpin plan.pdf' }));
    await waitFor(() => expect(screen.queryByRole('button', { name: '1 pinned' })).not.toBeInTheDocument());
    expect(calls).toEqual(['{"pinned":false}']);
  });

  it('keeps formatting controls in the rich editor and leaves the composer toolbar to code blocks', async () => {
    const sent: Record<string, unknown>[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(3, 3)),
      'GET /api/v1/conversations/c1/history': () => json(200, history),
      'POST /api/v1/conversations/c1/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        sent.push(body);
        return json(201, { id: 'm8', sequence: 3, kind: 'message', actor: ana, subject: null, text: null, body: body.body, createdAtUtc: new Date().toISOString(), version: 1, clientMessageId: body.clientMessageId });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    const box = (await screen.findByLabelText('Message')) as HTMLTextAreaElement;
    await user.type(box, 'ship it');
    await user.keyboard('{Control>}b{/Control}');
    expect(box).toHaveValue('ship it');
    const toolbar = screen.getByRole('toolbar', { name: 'Formatting' });
    expect(within(toolbar).getAllByRole('button')).toHaveLength(1);
    expect(within(toolbar).getByRole('button', { name: 'Code block' })).toBeInTheDocument();
    const richTextButton = screen.getByRole('button', { name: 'Rich text editor' });
    expect(richTextButton.querySelector('svg')).not.toBeNull();
    expect(richTextButton.querySelector('span:not(.visually-hidden)')).toBeNull();
    await user.click(richTextButton);
    const richTextDialog = screen.getByRole('dialog', { name: 'Rich text editor' });
    expect(within(richTextDialog).getByRole('button', { name: 'Bold' })).toBeInTheDocument();
    await user.click(within(richTextDialog).getByRole('button', { name: 'Cancel' }));
    await user.click(box);
    await user.keyboard('{End}{Enter}');
    expect(sent[0]).toMatchObject({ body: 'ship it' });
    expect(await screen.findByText('ship it')).toBeInTheDocument();
  });

  it('reacts with an emoji and replies in a thread (Phase 16)', async () => {
    const reactions: Record<string, unknown>[] = [];
    const sent: Record<string, unknown>[] = [];
    const withThread = {
      ...history,
      items: [
        history.items[0],
        { ...history.items[1], reactions: [{ emoji: '🎉', count: 1, userIds: ['u-ben'] }], thread: { replyCount: 1, lastReplyAtUtc: '2026-11-22T09:03:00Z', following: true, unread: 1 } },
      ],
    };
    const reply = { id: 'r1', sequence: 3, kind: 'message', actor: ben, subject: null, text: null, body: 'In the thread', createdAtUtc: '2026-11-22T09:03:00Z', version: 1, threadRootId: 'm1', shownInConversation: false };
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(3, 3)),
      'GET /api/v1/conversations/c1/history': () => json(200, withThread),
      'PUT /api/v1/conversations/c1/messages/m1/reactions': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        reactions.push(body);
        return json(200, [
          { emoji: '🎉', count: 1, userIds: ['u-ben'] },
          { emoji: '👍', count: 1, userIds: ['u-ana'] },
        ]);
      },
      'GET /api/v1/conversations/c1/messages/m1/thread': () =>
        json(200, { root: withThread.items[1], items: [reply], nextCursor: null, hasMore: false, following: true, lastReadSequence: 2 }),
      'POST /api/v1/conversations/c1/messages/m1/thread/read': () => json(200, { unread: 0 }),
      'POST /api/v1/conversations/c1/messages': (init) => {
        const body = JSON.parse(String(init?.body)) as Record<string, unknown>;
        sent.push(body);
        return json(201, { ...reply, id: 'r2', sequence: 4, actor: ana, body: body.body, clientMessageId: body.clientMessageId, shownInConversation: true });
      },
    });
    const user = userEvent.setup();
    render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );

    expect(await screen.findByText(/Hi Ana!/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /🎉: 1 person — Ben/ })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'React' }));
    await user.click(screen.getByRole('button', { name: 'React with 👍' }));
    expect(reactions).toEqual([{ emoji: '👍', reacted: true }]);
    expect(await screen.findByRole('button', { name: /👍: 1 person — You/ })).toHaveAttribute('aria-pressed', 'true');

    // The thread summary opens the side panel; reading it clears the badge.
    await user.click(screen.getByRole('button', { name: /1 reply/ }));
    const panel = await screen.findByRole('complementary', { name: 'Thread' });
    expect(await screen.findByText('In the thread')).toBeInTheDocument();
    expect(panel).toContainElement(screen.getByText('In the thread'));
    await user.click(screen.getByLabelText('Also send to the conversation'));
    await user.type(screen.getByLabelText('Reply…'), 'Count me in{Enter}');
    expect(sent[0]).toMatchObject({ body: 'Count me in', threadRootId: 'm1', alsoInConversation: true });
    expect(await screen.findByText('Count me in')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Close thread' }));
    expect(screen.queryByRole('complementary', { name: 'Thread' })).not.toBeInTheDocument();
  });

  it('starts a private chat from the conversation menu, asking with whom in a group', async () => {
    const cara = { id: 'u-cara', displayName: 'Cara', avatar: { initials: 'C' } };
    const group = {
      conversation: { ...conversation, id: 'c2', type: 'group', title: 'Trip planning', counterpart: null },
      description: null,
      participants: [ana, ben, cara].map((user) => ({ user, role: 'member', joinedAtUtc: '2026-11-22T09:00:00Z', lastDeliveredSequence: 2, lastReadSequence: 2 })),
    };
    const invited: unknown[] = [];
    mockFetch({
      'GET /api/v1/auth/config': () => json(200, authConfig),
      'GET /api/v1/users/me': () => json(200, me),
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      'GET /api/v1/conversations/c1/translation': () => json(200, { available: false, reason: 'ai_not_allowed', receiver: null, automatic: false }),
      'GET /api/v1/conversations/c1': () => json(200, detail(2, 2)),
      'GET /api/v1/conversations/c1/history': () => json(200, history),
      'GET /api/v1/conversations/c2': () => json(200, group),
      'GET /api/v1/conversations/c2/history': () => json(200, history),
      'POST /api/v1/private-chats': (init) => {
        invited.push(JSON.parse(String(init?.body)));
        return json(201, { id: `p${invited.length}` });
      },
    });
    const user = userEvent.setup();

    // Direct: the one other person is invited straight away.
    const { unmount } = render(
      <AuthProvider>
        <ConversationView conversationId="c1" onChanged={() => undefined} />
      </AuthProvider>,
    );
    expect(await screen.findByText(/How are you\?/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'More actions' }));
    await user.click(screen.getByRole('menuitem', { name: 'Private chat' }));
    await waitFor(() => expect(window.location.search).toBe('?id=p1'));
    expect(window.location.pathname).toBe('/private');
    expect(invited).toEqual([{ userId: 'u-ben' }]);
    unmount();

    // Group: the menu lists the other members (not me), and the chosen one is invited.
    render(
      <AuthProvider>
        <ConversationView conversationId="c2" onChanged={() => undefined} />
      </AuthProvider>,
    );
    expect(await screen.findByRole('heading', { name: /Trip planning/ })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'More actions' }));
    await user.click(screen.getByRole('menuitem', { name: 'Private chat' }));
    const people = screen.getByRole('group', { name: 'Private chat with' });
    expect(within(people).getAllByRole('menuitem').map((b) => b.textContent)).toEqual(['BBen', 'CCara']);
    await user.click(within(people).getByRole('menuitem', { name: /Cara/ }));
    await waitFor(() => expect(window.location.search).toBe('?id=p2'));
    expect(invited).toEqual([{ userId: 'u-ben' }, { userId: 'u-cara' }]);
    window.history.replaceState(null, '', '/');
  });
});
