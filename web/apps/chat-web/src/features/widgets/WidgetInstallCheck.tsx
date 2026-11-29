import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { navigate } from '../../app/router';
import type { VisitorSessionResponse, WidgetResponse } from '../../shared/api/contracts';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from './widgetsApi';

/** "3 minutes ago", "yesterday", in the interface language. */
export function seenAgo(iso: string, language: string, now = Date.now()): string {
  const minutes = Math.round((new Date(iso).getTime() - now) / 60000);
  const format = new Intl.RelativeTimeFormat(language, { numeric: 'auto' });
  if (Math.abs(minutes) < 1) return format.format(0, 'second');
  if (Math.abs(minutes) < 60) return format.format(minutes, 'minute');
  const hours = Math.round(minutes / 60);
  if (Math.abs(hours) < 24) return format.format(hours, 'hour');
  return format.format(Math.round(hours / 24), 'day');
}

/**
 * Phase 57, install check: for every allowed website, whether the chat was seen loading there. The
 * embedded chat reports the page it loads on; the API keeps allowed websites only.
 */
export function InstallCheck({ widget, onRefresh }: { widget: WidgetResponse; onRefresh: () => Promise<unknown> }) {
  const { t, i18n } = useTranslation();
  const [checking, setChecking] = useState(false);
  if (widget.allowedOrigins.length === 0) return null;
  const seen = new Map((widget.installations ?? []).map((i) => [i.origin, i]));
  const hint = !widget.enabled ? 'widgets.install.off' : seen.size === 0 ? 'widgets.install.hintNone' : 'widgets.install.hint';

  return (
    <section className="cx-install-check mb-3" aria-labelledby="widget-install-title">
      <div className="cx-install-check-heading">
        <h3 id="widget-install-title" className="h6 mb-0">{t('widgets.install.title')}</h3>
        <button type="button" className="btn btn-sm btn-outline-secondary" disabled={checking}
          onClick={() => {
            setChecking(true);
            void onRefresh().finally(() => setChecking(false));
          }}>
          {t('widgets.install.refresh')}
        </button>
      </div>
      <ul className="list-unstyled cx-install-sites" aria-live="polite">
        {widget.allowedOrigins.map((origin) => {
          const site = seen.get(origin);
          return (
            <li key={origin} className="cx-install-site">
              <span className={`cx-install-dot${site ? ' is-seen' : ''}`} aria-hidden="true" />
              <a href={origin} target="_blank" rel="noopener noreferrer" className="font-monospace">{origin}</a>
              <span className="cx-muted small" title={site ? new Date(site.lastSeenAtUtc).toLocaleString(i18n.language) : undefined}>
                {site ? t('widgets.install.seen', { when: seenAgo(site.lastSeenAtUtc, i18n.language) }) : t('widgets.install.notSeen')}
              </span>
            </li>
          );
        })}
      </ul>
      <p className="form-text mb-0">{t(hint)}</p>
    </section>
  );
}

/**
 * Phase 57: the owner tries the widget as a visitor, in the real embedded chat framed here, and
 * follows the conversation into the support inbox. Each test is a new test visitor; the conversation
 * is marked "Test" and handled like any other (routing, inbox).
 */
export function WidgetTestPanel({ organizationId, widget }: { organizationId: string; widget: WidgetResponse }) {
  const { t, i18n } = useTranslation();
  const [session, setSession] = useState<VisitorSessionResponse | null>(null);
  const [run, setRun] = useState(0);
  const [testCase, setTestCase] = useState<{ conversationId: string; caseNumber: number | null; waiting: boolean } | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const frame = useRef<HTMLIFrameElement>(null);
  const origin = window.location.origin;

  useEffect(() => {
    if (!session) return;
    const onMessage = (event: MessageEvent) => {
      if (event.source !== frame.current?.contentWindow || event.origin !== origin) return;
      const data = event.data as { source?: unknown; type?: unknown; conversationId?: unknown; caseNumber?: unknown; waiting?: unknown } | null;
      if (data?.source !== 'chatx') return;
      if (data.type === 'ready') {
        frame.current?.contentWindow?.postMessage(
          { source: 'chatx-host', type: 'test', session: { token: session.token, displayName: session.displayName, expiresAtUtc: session.expiresAtUtc } },
          origin,
        );
      } else if (data.type === 'conversation' && typeof data.conversationId === 'string') {
        setTestCase({ conversationId: data.conversationId, caseNumber: typeof data.caseNumber === 'number' ? data.caseNumber : null, waiting: data.waiting === true });
      }
    };
    window.addEventListener('message', onMessage);
    return () => window.removeEventListener('message', onMessage);
  }, [session, origin]);

  // The test visitor's session ends with the test (on "End", "Start over" or leaving the page).
  useEffect(() => () => {
    if (session) void api.endTestSession(session.token);
  }, [session]);

  const start = async () => {
    setError(null);
    setBusy(true);
    try {
      const started = await api.startTestSession(organizationId, widget.id, i18n.language);
      setTestCase(null);
      setSession(started);
      setRun((n) => n + 1);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  // An unassigned case is in the desk's "Waiting" list; an assigned one in "Mine" (the default).
  const caseLink = testCase
    ? `/support?org=${encodeURIComponent(organizationId)}&id=${encodeURIComponent(testCase.conversationId)}${testCase.waiting ? '&queue=waiting' : ''}`
    : null;
  const src = `${origin}/embed.html?widget=${encodeURIComponent(widget.id)}&parent=${encodeURIComponent(origin)}&lang=${encodeURIComponent(i18n.language)}&test=1`;

  return (
    <section className="cx-widget-test mt-4" aria-labelledby="widget-test-title">
      <h3 id="widget-test-title" className="h6">{t('widgets.test.title')}</h3>
      <p className="cx-muted mb-2">{t('widgets.test.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <div className="d-flex flex-wrap gap-2 align-items-center mb-2">
        <button type="button" className="btn btn-sm btn-primary" disabled={!widget.enabled || busy} onClick={() => void start()}>
          {session ? t('widgets.test.restart') : t('widgets.test.start')}
        </button>
        {session && (
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => { setSession(null); setTestCase(null); }}>
            {t('widgets.test.end')}
          </button>
        )}
        {caseLink && (
          <a href={caseLink} className="small" onClick={(e) => { e.preventDefault(); navigate(caseLink); }}>
            {testCase?.caseNumber ? t('widgets.test.openCase', { number: testCase.caseNumber }) : t('widgets.test.openCaseNoNumber')}
          </a>
        )}
      </div>
      {!widget.enabled && <p className="form-text mb-0">{t('widgets.test.needsEnabled')}</p>}
      {session && (
        <iframe key={run} ref={frame} className="cx-widget-test-frame" src={src} title={t('widgets.test.frame', { name: widget.title || widget.name })} />
      )}
    </section>
  );
}
