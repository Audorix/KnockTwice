import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { ConversationEntryResponse, VisitorCaseSummaryResponse } from '../shared/api/contracts';
import { RichText } from '../shared/richText';
import { widgetApi } from './widgetApi';

type Run = <T>(action: (token: string) => Promise<T>) => Promise<T>;

/**
 * Phase 60, customer portal: a signed-in visitor's cases. They can read any of them (messages only;
 * internal notes never reach the visitor), continue one that is open or recently resolved, or start
 * a new conversation. Only for visitors the host website identified.
 */
export function VisitorCases({ run, visitorUserId, language, onBack, onSwitched, errorText }: {
  run: Run;
  visitorUserId: string | null;
  language: string;
  onBack: () => void;
  /** The current case changed (resumed or a new one): reload the chat. */
  onSwitched: () => void;
  errorText: (error: unknown) => string;
}) {
  const { t } = useTranslation();
  const [cases, setCases] = useState<VisitorCaseSummaryResponse[] | null>(null);
  const [viewing, setViewing] = useState<{ item: VisitorCaseSummaryResponse; entries: ConversationEntryResponse[] | null } | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    run((token) => widgetApi.cases(token)).then(setCases, (error: unknown) => {
      setCases([]);
      setProblem(errorText(error));
    });
  }, [run, errorText]);

  const open = (item: VisitorCaseSummaryResponse) => {
    if (item.current) {
      onBack();
      return;
    }

    setViewing({ item, entries: null });
    run((token) => widgetApi.caseHistory(token, item.conversationId)).then(
      (page) => setViewing({ item, entries: page.items }),
      (error: unknown) => setProblem(errorText(error)),
    );
  };

  const act = async (action: (token: string) => Promise<unknown>) => {
    setBusy(true);
    setProblem(null);
    try {
      await run(action);
      onSwitched();
    } catch (error) {
      setProblem(errorText(error));
    } finally {
      setBusy(false);
    }
  };

  const date = (iso: string) => new Date(iso).toLocaleDateString(language, { day: 'numeric', month: 'short', year: 'numeric' });

  if (viewing) {
    const { item, entries } = viewing;
    const messages = entries?.filter((e) => e.kind === 'message' && !e.deletedAtUtc) ?? [];
    return (
      <div className="chatx-portal">
        <div className="chatx-portal-head">
          <button type="button" className="chatx-link" onClick={() => setViewing(null)}>{t('embed.portal.backToList')}</button>
          <h2 className="chatx-portal-title">
            {item.caseNumber ? t('embed.portal.case', { number: item.caseNumber }) : t('embed.portal.conversation')}
            {' · '}{t(`embed.portal.statuses.${item.status}`)}
          </h2>
        </div>
        <div className="chatx-messages" role="log" aria-label={t('embed.portal.history')}>
          {entries === null ? <p className="chatx-portal-note">{t('embed.portal.loading')}</p> : messages.map((m) => {
            const mine = m.actor?.id === visitorUserId;
            return (
              <div key={m.id} className={`chatx-row ${mine ? 'chatx-mine' : 'chatx-theirs'}`}>
                {!mine && <span className="chatx-author">{m.actor?.displayName}</span>}
                <div className="chatx-bubble">{m.body ? <RichText className="chatx-text" text={m.body} /> : null}</div>
                {m.translatedTo && <span className="chatx-time">{t('embed.translated')}</span>}
                <time className="chatx-time" dateTime={m.createdAtUtc}>{new Date(m.createdAtUtc).toLocaleString(language, { dateStyle: 'medium', timeStyle: 'short' })}</time>
              </div>
            );
          })}
        </div>
        {problem && <p className="chatx-problem" role="alert">{problem}</p>}
        <div className="chatx-portal-foot">
          {item.canResume ? (
            <button type="button" className="chatx-email-save" disabled={busy} onClick={() => void act((token) => widgetApi.resumeCase(token, item.conversationId))}>
              {t('embed.portal.continue')}
            </button>
          ) : (
            <>
              <p className="chatx-portal-note">{t('embed.portal.readOnly')}</p>
              <button type="button" className="chatx-email-save" disabled={busy} onClick={() => void act((token) => widgetApi.newCase(token))}>
                {t('embed.portal.new')}
              </button>
            </>
          )}
        </div>
      </div>
    );
  }

  return (
    <div className="chatx-portal">
      <div className="chatx-portal-head">
        <button type="button" className="chatx-link" onClick={onBack}>{t('embed.portal.backToChat')}</button>
        <h2 className="chatx-portal-title">{t('embed.portal.title')}</h2>
      </div>
      {problem && <p className="chatx-problem" role="alert">{problem}</p>}
      <div className="chatx-portal-list">
        {cases === null ? (
          <p className="chatx-portal-note">{t('embed.portal.loading')}</p>
        ) : cases.length === 0 ? (
          <p className="chatx-portal-note">{t('embed.portal.empty')}</p>
        ) : (
          <ul>
            {cases.map((item) => (
              <li key={item.conversationId}>
                <button type="button" className={`chatx-case${item.current ? ' is-current' : ''}`} onClick={() => open(item)}>
                  <span className="chatx-case-meta">
                    {item.caseNumber ? t('embed.portal.case', { number: item.caseNumber }) : t('embed.portal.conversation')}
                    {' · '}{t(`embed.portal.statuses.${item.status}`)}
                    {' · '}{date(item.lastActivityAtUtc)}
                    {item.current && <strong className="chatx-case-current">{t('embed.portal.current')}</strong>}
                  </span>
                  <span className="chatx-case-title">{item.title ?? t('embed.portal.noMessage')}</span>
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
      <div className="chatx-portal-foot">
        <button type="button" className="chatx-email-save" disabled={busy} onClick={() => void act((token) => widgetApi.newCase(token))}>
          {t('embed.portal.new')}
        </button>
      </div>
    </div>
  );
}
