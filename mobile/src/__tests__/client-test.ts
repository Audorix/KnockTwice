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
    await knockTwice.send(api, 'c 1', 'client-1', 'Hello');
    expect(body).toMatchObject({ clientMessageId: 'client-1', body: 'Hello', attachmentIds: [] });
  });
});
