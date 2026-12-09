import type { CsrfTokenResponse, ProblemDocument } from '@contracts';

export type ApiFailureKind = 'network' | 'timeout' | 'http';

/** A failed API call; screens show `code` through the error messages in i18n. */
export class ApiError extends Error {
  readonly kind: ApiFailureKind;
  readonly status: number | undefined;
  readonly code: string | undefined;

  constructor(kind: ApiFailureKind, options: { status?: number; code?: string; cause?: unknown } = {}) {
    super(`API request failed (${kind}${options.status ? ` ${options.status}` : ''})`, { cause: options.cause });
    this.name = 'ApiError';
    this.kind = kind;
    this.status = options.status;
    this.code = options.code;
  }
}

export type Fetch = typeof fetch;

/**
 * The Knock Twice API as the web app uses it: the cookie session (kept by the platform's cookie
 * store) and the antiforgery header on every state-changing request.
 */
export class ApiClient {
  private csrf: { token: string; header: string } | null = null;

  constructor(
    readonly baseUrl: string,
    private readonly fetcher: Fetch = (input, init) => fetch(input, init),
    private readonly language: () => string | undefined = () => undefined,
    private readonly timeoutMs = 15000,
  ) {}

  url(path: string): string {
    return `${this.baseUrl}${path}`;
  }

  /** The antiforgery token is bound to the signed-in identity: forget it after sign-in and sign-out. */
  resetCsrf(): void {
    this.csrf = null;
  }

  async get<T>(path: string): Promise<T | undefined> {
    return this.request<T>('GET', path);
  }

  /** POST/PUT/DELETE with the antiforgery header; a stale token is fetched again once. */
  async send<T>(method: 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown): Promise<T | undefined> {
    for (let attempt = 0; ; attempt++) {
      if (!this.csrf) {
        const token = await this.request<CsrfTokenResponse>('GET', '/api/v1/auth/csrf');
        if (!token) throw new ApiError('http', { code: 'csrf_token_invalid' });
        this.csrf = { token: token.token, header: token.headerName };
      }
      try {
        return await this.request<T>(method, path, body, { [this.csrf.header]: this.csrf.token });
      } catch (error) {
        if (attempt === 0 && error instanceof ApiError && error.code === 'csrf_token_invalid') {
          this.resetCsrf();
          continue;
        }
        throw error;
      }
    }
  }

  private async request<T>(method: string, path: string, body?: unknown, extraHeaders: Record<string, string> = {}): Promise<T | undefined> {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), this.timeoutMs);
    const headers: Record<string, string> = { Accept: 'application/json', ...extraHeaders };
    const language = this.language();
    if (language) headers['Accept-Language'] = language;
    if (body !== undefined) headers['Content-Type'] = 'application/json';
    let response: Response;
    try {
      response = await this.fetcher(this.url(path), {
        method,
        headers,
        credentials: 'include',
        signal: controller.signal,
        ...(body !== undefined ? { body: JSON.stringify(body) } : {}),
      });
    } catch (error) {
      throw new ApiError(controller.signal.aborted ? 'timeout' : 'network', { cause: error });
    } finally {
      clearTimeout(timer);
    }

    const parsed = await readJson<T | ProblemDocument>(response);
    if (response.ok) return parsed as T | undefined;
    const problem = parsed && typeof parsed === 'object' && 'code' in parsed ? (parsed as ProblemDocument) : undefined;
    throw new ApiError('http', { status: response.status, ...(problem?.code ? { code: problem.code } : {}) });
  }
}

async function readJson<T>(response: Response): Promise<T | undefined> {
  const type = response.headers.get('content-type') ?? '';
  if (!type.includes('json')) return undefined;
  try {
    return (await response.json()) as T;
  } catch {
    return undefined;
  }
}
