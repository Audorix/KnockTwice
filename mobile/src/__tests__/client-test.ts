import { ApiClient, ApiError } from '../api/client';
import { knockTwice } from '../api/knockTwice';

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': status >= 400 ? 'application/problem+json' : 'application/json' } });

describe('ApiClient', () => {
  it('sends the antiforgery header, with cookies, and refreshes a stale token once', async () => {
    const calls: { url: string; init: RequestInit }[] = [];
    let tokens = 0;
    let posts = 0;
    const fetcher = jest.fn(async (url: RequestInfo | URL, init?: RequestInit) => {
      calls.push({ url: String(url), init: init! });
      if (String(url).endsWith('/api/v1/auth/csrf')) return json(200, { token: `t${++tokens}`, headerName: 'X-CSRF-TOKEN' });
      return ++posts === 1 ? json(400, { code: 'csrf_token_invalid' }) : json(200, { id: 'u1' });
    }) as unknown as typeof fetch;
    const api = new ApiClient('https://chat.example.com', fetcher, () => 'es');

    expect(await api.send('POST', '/api/v1/auth/login', { email: 'a@b.c' })).toEqual({ id: 'u1' });
    const sent = calls.filter((c) => c.init.method === 'POST');
    expect(sent.map((c) => (c.init.headers as Record<string, string>)['X-CSRF-TOKEN'])).toEqual(['t1', 't2']);
    expect(sent[1]!.url).toBe('https://chat.example.com/api/v1/auth/login');
    expect(sent[1]!.init.credentials).toBe('include');
    expect((sent[1]!.init.headers as Record<string, string>)['Accept-Language']).toBe('es');
  });

  it('turns problems and network failures into ApiError', async () => {
    const failing = new ApiClient('https://x', (async () => json(400, { code: 'invalid_credentials' })) as unknown as typeof fetch);
    await expect(failing.get('/api/v1/users/me')).rejects.toMatchObject({ kind: 'http', status: 400, code: 'invalid_credentials' });
    const offline = new ApiClient('https://x', (async () => {
      throw new TypeError('Network request failed');
    }) as unknown as typeof fetch);
    await expect(offline.get('/api/v1/users/me')).rejects.toBeInstanceOf(ApiError);
    await expect(offline.get('/api/v1/users/me')).rejects.toMatchObject({ kind: 'network' });
  });

  it('reports a signed-out session as no user', async () => {
    const api = new ApiClient('https://x', (async () => json(401, { code: 'unauthorized' })) as unknown as typeof fetch);
    expect(await knockTwice.me(api)).toBeNull();
  });

  it('sends a message with its client message id', async () => {
    let body: unknown;
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      body = JSON.parse(String(init!.body));
      return json(201, { id: 'm1', sequence: 3 });
    }) as unknown as typeof fetch);
    await knockTwice.send(api, 'c 1', { clientMessageId: 'client-1', body: 'Hello' });
    expect(body).toMatchObject({ clientMessageId: 'client-1', body: 'Hello', attachmentIds: [], threadRootId: null, alsoInConversation: false });
  });

  it('sends a thread reply with its files', async () => {
    let body: unknown;
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      body = JSON.parse(String(init!.body));
      return json(201, { id: 'm2', sequence: 4 });
    }) as unknown as typeof fetch);
    await knockTwice.send(api, 'c1', { clientMessageId: 'client-2', body: '', attachmentIds: ['a1'], threadRootId: 'm1', alsoInConversation: true });
    expect(body).toMatchObject({ attachmentIds: ['a1'], threadRootId: 'm1', alsoInConversation: true });
  });

  it('uploads a file as multipart, with the antiforgery header and no JSON content type', async () => {
    const calls: { url: string; init: RequestInit }[] = [];
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      calls.push({ url: String(url), init: init! });
      if (String(url).endsWith('/csrf')) return json(200, { token: 't', headerName: 'X-CSRF-TOKEN' });
      return json(201, { id: 'a1', status: 'ready' });
    }) as unknown as typeof fetch);
    const saved = await knockTwice.upload(api, 'c1', { uri: 'file:///photo.jpg', name: 'photo.jpg', type: 'image/jpeg', blob: new Blob(['jpg'], { type: 'image/jpeg' }) });
    expect(saved).toMatchObject({ id: 'a1', status: 'ready' });
    const upload = calls.at(-1)!;
    expect(upload.url).toBe('https://x/api/v1/conversations/c1/attachments');
    expect(upload.init.body).toBeInstanceOf(FormData);
    const headers = upload.init.headers as Record<string, string>;
    expect(headers['X-CSRF-TOKEN']).toBe('t');
    expect(headers['Content-Type']).toBeUndefined();
  });

  it('reads a file\'s bytes with the cookie session and reports a failed download', async () => {
    const api = new ApiClient('https://x', (async (url: RequestInfo | URL, init?: RequestInit) => {
      expect(init!.credentials).toBe('include');
      return String(url).includes('missing') ? json(404, { code: 'attachment_not_found' }) : new Response(new Uint8Array([1, 2, 3]), { status: 200 });
    }) as unknown as typeof fetch);
    expect(new Uint8Array(await api.bytes('/api/v1/attachments/a1/content'))).toEqual(new Uint8Array([1, 2, 3]));
    await expect(api.bytes('/api/v1/attachments/missing/content')).rejects.toMatchObject({ status: 404, code: 'attachment_not_found' });
  });
});
