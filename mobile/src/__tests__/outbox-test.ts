import { ApiClient, ApiError } from '../api/client';
import { draftScope, isRetryable, LocalStore, storeFileName, type Backing } from '../localStore';
import { Outbox } from '../outbox';

jest.mock('expo-file-system', () => ({}));

const memory = (initial: string | null = null): Backing & { text: string | null } => {
  const backing = {
    text: initial,
    read: () => backing.text,
    write: (text: string | null) => {
      backing.text = text;
    },
  };
  return backing;
};

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': status >= 400 ? 'application/problem+json' : 'application/json' } });

describe('LocalStore', () => {
  it('keeps drafts per conversation and thread, and removes empty ones', () => {
    const backing = memory();
    const store = new LocalStore(backing);
    store.setDraft(draftScope('c1'), { body: 'Hello' }, 1000);
    store.setDraft(draftScope('c1', 'm1'), { body: 'In the thread' }, 1000);
    expect(store.draft('c1')).toEqual({ body: 'Hello', replyToId: null, savedAt: 1000, synced: false });
    expect(store.draft('c1/m1')?.body).toBe('In the thread');

    // Marking the same text as saved keeps the time it was typed.
    store.setDraft('c1', { body: 'Hello', synced: true }, 5000);
    expect(store.draft('c1')).toMatchObject({ savedAt: 1000, synced: true });
    // New text is not on the server yet.
    store.setDraft('c1', { body: 'Hello again' }, 6000);
    expect(store.draft('c1')).toMatchObject({ savedAt: 6000, synced: false });

    // It survives restarting the app.
    expect(new LocalStore(memory(backing.text)).draft('c1/m1')?.body).toBe('In the thread');

    // Cleared, but the server does not know yet: kept empty, so its older text does not come back.
    store.setDraft('c1', { body: '  ' }, 7000);
    expect(store.draft('c1')).toEqual({ body: '  ', replyToId: null, savedAt: 7000, synced: false });
    store.setDraft('c1', { body: '', synced: true });
    store.setDraft('c1/m1', { body: '', synced: true });
    expect(store.draft('c1')).toBeNull();
    expect(backing.text).toBeNull();
  });

  it('keeps a reply target from the web with an empty text', () => {
    const store = new LocalStore(memory());
    store.setDraft('c1', { body: '', replyToId: 'm9' });
    expect(store.draft('c1')?.replyToId).toBe('m9');
  });

  it('ignores a damaged file and forgets everything on sign-out', () => {
    expect(new LocalStore(memory('{not json')).allOutbox()).toEqual([]);
    const backing = memory();
    const store = new LocalStore(backing);
    const changes = jest.fn();
    store.subscribe(changes);
    store.setDraft('c1', { body: 'x' });
    store.queue('c1', { clientMessageId: 'a', body: 'x', attachmentIds: [], threadRootId: null, alsoInConversation: false, failed: false });
    store.clear();
    expect(store.draft('c1')).toBeNull();
    expect(store.allOutbox()).toEqual([]);
    expect(backing.text).toBeNull();
    expect(changes).toHaveBeenCalledTimes(3);
  });

  it('names one file per server and account', () => {
    expect(storeFileName('https://a.example', 'u1')).toMatch(/^local-[0-9a-f]+\.json$/);
    expect(storeFileName('https://a.example', 'u1')).toBe(storeFileName('https://a.example', 'u1'));
    expect(storeFileName('https://a.example', 'u1')).not.toBe(storeFileName('https://b.example', 'u1'));
    expect(storeFileName('https://a.example', 'u1')).not.toBe(storeFileName('https://a.example', 'u2'));
  });
});

describe('isRetryable', () => {
  it('sends again after connection and server failures, not after a refusal', () => {
    expect(isRetryable(new ApiError('network'))).toBe(true);
    expect(isRetryable(new ApiError('timeout'))).toBe(true);
    expect(isRetryable(new ApiError('http', { status: 503 }))).toBe(true);
    expect(isRetryable(new ApiError('http', { status: 429 }))).toBe(true);
    expect(isRetryable(new ApiError('http', { status: 403, code: 'forbidden' }))).toBe(false);
    expect(isRetryable(new ApiError('http', { status: 400 }))).toBe(false);
  });
});

describe('Outbox', () => {
  const message = { clientMessageId: 'client-1', body: 'Hello', attachmentIds: [], threadRootId: null, alsoInConversation: false };

  it('keeps a message while offline and sends it again with the same client message id', async () => {
    let online = false;
    const bodies: { clientMessageId: string }[] = [];
    const fetcher = jest.fn(async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/auth/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      if (!online) throw new TypeError('Network request failed');
      bodies.push(JSON.parse(String(init!.body)));
      return json(200, { id: 'm1', clientMessageId: 'client-1', sequence: 5 });
    }) as unknown as typeof fetch;
    const backing = memory();
    const store = new LocalStore(backing);
    const outbox = new Outbox(store, new ApiClient('https://x', fetcher));
    const delivered = jest.fn();
    outbox.onDelivered(delivered);

    await outbox.send('c1', message);
    expect(store.outbox('c1')).toEqual([expect.objectContaining({ clientMessageId: 'client-1', failed: true, permanent: false })]);

    // The app restarts: the message is still there and goes out once the connection is back.
    const restarted = new LocalStore(memory(backing.text));
    online = true;
    const again = new Outbox(restarted, new ApiClient('https://x', fetcher));
    again.onDelivered(delivered);
    await again.flush();
    expect(bodies).toEqual([expect.objectContaining({ clientMessageId: 'client-1', body: 'Hello' })]);
    expect(restarted.allOutbox()).toEqual([]);
    expect(delivered).toHaveBeenCalledWith('c1', expect.objectContaining({ id: 'm1' }));
  });

  it('stops trying a message the server refused, keeping the reason', async () => {
    const fetcher = jest.fn(async (url: RequestInfo | URL) =>
      String(url).endsWith('/auth/csrf') ? json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) : json(403, { code: 'conversation_closed' }),
    ) as unknown as typeof fetch;
    const store = new LocalStore(memory());
    const outbox = new Outbox(store, new ApiClient('https://x', fetcher));
    await outbox.send('c1', message);
    expect(store.outbox('c1')[0]).toMatchObject({ failed: true, permanent: true, errorCode: 'conversation_closed' });

    const posts = () => (fetcher as jest.Mock).mock.calls.filter(([url]) => String(url).endsWith('/messages')).length;
    const before = posts();
    await outbox.flush();
    expect(posts()).toBe(before);
  });

  it('sends a message once while a send is on its way', async () => {
    let release: (() => void) | undefined;
    const fetcher = jest.fn(async (url: RequestInfo | URL) => {
      if (String(url).endsWith('/auth/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      await new Promise<void>((resolve) => (release = resolve));
      return json(200, { id: 'm1', clientMessageId: 'client-1', sequence: 5 });
    }) as unknown as typeof fetch;
    const store = new LocalStore(memory());
    const outbox = new Outbox(store, new ApiClient('https://x', fetcher));
    const first = outbox.send('c1', message);
    await new Promise((resolve) => setTimeout(resolve, 0));
    const second = outbox.flush();
    release?.();
    await Promise.all([first, second]);
    expect((fetcher as jest.Mock).mock.calls.filter(([url]) => String(url).endsWith('/messages'))).toHaveLength(1);
  });

  it('sends drafts the server does not have, and forgets a cleared one once it is saved', async () => {
    const puts: { url: string; body: unknown }[] = [];
    const fetcher = jest.fn(async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/auth/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      puts.push({ url: String(url), body: JSON.parse(String(init!.body)) });
      return new Response(null, { status: 204 });
    }) as unknown as typeof fetch;
    const store = new LocalStore(memory());
    store.setDraft('c1', { body: 'typed offline' });
    store.setDraft('c2/m1', { body: 'thread text' });
    store.setDraft('c3', { body: 'saved', synced: true });
    store.setDraft('c4', { body: 'sent offline' });
    store.setDraft('c4', { body: '' });
    await new Outbox(store, new ApiClient('https://x', fetcher)).flush();

    expect(puts).toEqual(
      expect.arrayContaining([
        { url: 'https://x/api/v1/conversations/c1/draft', body: { body: 'typed offline', replyToId: null, threadRootId: null } },
        { url: 'https://x/api/v1/conversations/c2/draft', body: { body: 'thread text', replyToId: null, threadRootId: 'm1' } },
        { url: 'https://x/api/v1/conversations/c4/draft', body: { body: '', replyToId: null, threadRootId: null } },
      ]),
    );
    expect(puts).toHaveLength(3);
    expect(store.draft('c1')?.synced).toBe(true);
    expect(store.draft('c4')).toBeNull();
  });
});
