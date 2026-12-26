import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { ConversationEntryResponse } from '../../shared/api/contracts';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import * as api from './conversationsApi';
import { languageName, translationLanguages, type Translations } from './translation';

/** Phase 90: support replies in the customer's language. Nothing goes out before the agent has seen it. */

/** The language to translate replies into, or null when they are sent as written. */
export const replyLanguage = ({ support, automatic, available, language }: Translations) =>
  support?.customerLanguage && automatic && available && support.customerLanguage !== language ? support.customerLanguage : null;

/** The translated reply before it is sent: the agent reads it, corrects it, and can have it translated back. */
export function ReplyCheck({ conversationId, text, language, readIn, maxLength, onSend, onCancel }: {
  conversationId: string;
  text: string;
  /** The customer's. */
  language: string;
  /** The agent's, for translating back. */
  readIn: string;
  maxLength: number;
  onSend: (body: string, translated: boolean) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const [translation, setTranslation] = useState<string | null>(null);
  const [back, setBack] = useState<{ of: string; text: string } | null>(null);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState<unknown>(null);
  const [attempt, setAttempt] = useState(0);
  const box = useRef<HTMLTextAreaElement>(null);
  const panel = useRef<HTMLDivElement>(null);
  const send = useRef(onSend);
  send.current = onSend;
  const name = languageName(language);

  useEffect(() => {
    let current = true;
    setBusy(true);
    setError(null);
    api.translateText(conversationId, text, language)
      .then((value) => {
        if (!current) return;
        // Already in the customer's language: there is nothing to check.
        if (value.trim() === text.trim()) send.current(text, false);
        else setTranslation(value);
      }, (reason: unknown) => {
        if (current) setError(reason);
      })
      .finally(() => {
        if (current) setBusy(false);
      });
    return () => {
      current = false;
    };
  }, [conversationId, text, language, attempt]);
  const ready = translation !== null;
  useEffect(() => {
    if (!ready) return;
    box.current?.focus({ preventScroll: true });
    panel.current?.scrollIntoView?.({ block: 'end' });
  }, [ready]);

  const translateBack = async () => {
    if (!translation?.trim()) return;
    setBusy(true);
    setError(null);
    try {
      setBack({ of: translation, text: await api.translateText(conversationId, translation, readIn) });
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };

  const same = translation?.trim() === text.trim();
  return (
    <div ref={panel} className="cx-reply-check" role="group" aria-label={t('translation.reply.title')}
      onKeyDown={(e) => {
        if (e.key === 'Escape') onCancel();
      }}>
      <p className="cx-reply-check-title"><NavIcon name="globe" size={16} /> {t('translation.reply.title')}</p>
      <p className="cx-meta mb-1">{t('translation.reply.written')}</p>
      <p className="cx-original mt-0" dir="auto">{text}</p>
      {translation === null && busy && <p className="cx-meta" role="status">{t('translation.working')}</p>}
      {translation !== null && (
        <>
          <label className="form-label" htmlFor="reply-translation">{t('translation.reply.sent', { language: name })}</label>
          <textarea id="reply-translation" ref={box} className="form-control" rows={3} lang={language} dir="auto" maxLength={maxLength} value={translation}
            onChange={(e) => setTranslation(e.target.value)} />
          {back?.of === translation && (
            <div className="mt-2" role="status">
              <p className="cx-meta mb-1">{t('translation.reply.back', { language: languageName(readIn) })}</p>
              <p className="cx-original mt-0" lang={readIn} dir="auto">{back.text}</p>
            </div>
          )}
        </>
      )}
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <div className="cx-reply-check-actions">
        {translation === null
          ? error !== null && <button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={() => setAttempt((n) => n + 1)}>{t('messages.retry')}</button>
          : <button type="button" className="btn btn-sm btn-primary" disabled={!translation.trim()} onClick={() => onSend(translation.trim(), !same)}>{t('translation.reply.send')}</button>}
        {translation !== null && !same && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy || !translation.trim()} onClick={() => void translateBack()}>{t('translation.reply.check')}</button>}
        <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => onSend(text, false)}>{t('translation.reply.sendWritten')}</button>
        <button type="button" className="btn btn-sm btn-link" onClick={onCancel}>{t('translation.reply.edit')}</button>
      </div>
    </div>
  );
}

/** In the bar of a support case: which language the customer writes in. Recognized; an agent can correct it. */
export function CustomerLanguage({ translations }: { translations: Translations }) {
  const { t } = useTranslation();
  if (!translations.support) return null;
  const { customerLanguage } = translations.support;
  return (
    <label className="cx-translation-language cx-customer-language">
      <span>{t('translation.customer')}</span>
      <select className="form-select form-select-sm" value={customerLanguage ?? ''} onChange={(e) => translations.setCustomerLanguage(e.target.value)}>
        {!customerLanguage && <option value="" disabled>{t('translation.customerUnknown')}</option>}
        {translationLanguages.map(([code, label]) => <option key={code} value={code} lang={code}>{label}</option>)}
      </select>
    </label>
  );
}

/** Under a reply that went out translated: what the agent wrote. Only the team gets this text. */
export function SentTranslated({ entry, original }: { entry: ConversationEntryResponse; original: string | undefined }) {
  const { t } = useTranslation();
  const [shown, setShown] = useState(false);
  if (!entry.translatedTo) return null;
  return (
    <>
      <p className="cx-meta cx-translated">
        <NavIcon name="globe" size={14} />
        <span>{t('translation.sentAs', { language: languageName(entry.translatedTo) })}</span>
        {original !== undefined && (
          <button type="button" className="btn btn-sm btn-link p-0" aria-expanded={shown} onClick={() => setShown((now) => !now)}>
            {t(shown ? 'translation.hideWritten' : 'translation.showWritten')}
          </button>
        )}
      </p>
      {shown && original !== undefined && <div className="cx-original" role="group" aria-label={t('translation.writtenByAgent')} dir="auto">{original}</div>}
    </>
  );
}
