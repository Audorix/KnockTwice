import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { ConversationEntryResponse, TranslationAvailability } from '../../shared/api/contracts';
import { ApiError } from '../../shared/api/httpClient';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { NavIcon } from '../../shared/components/NavIcon';
import { RichText, type RichTextMentions } from '../../shared/richText';
import languageNames from '../../shared/translationLanguages.json';
import { useAuth } from '../auth/AuthContext';
import { savePreferences } from '../auth/authApi';
import { errorMessage } from '../auth/errors';
import { receiverName } from '../organizations/aiApi';
import * as api from './conversationsApi';
import { CustomerLanguage, SentTranslated } from './supportReply';

/** Phase 89: reading messages in one's own language, in chats and threads. */

/** Every offered language in its own words. */
export const translationLanguages = Object.entries(languageNames);
export const languageName = (code: string) => (languageNames as Record<string, string>)[code] ?? code;

const acceptedKey = (userId: string) => `chatx.translation.receiver.${userId}`;
const atOnce = 2;

/** These concern every message, so automatic translation waits instead of failing again and again. */
const general = new Set(['ai_provider_unavailable', 'ai_key_rejected', 'ai_rate_limited', 'ai_request_rejected']);
const unavailable = new Set(['ai_off', 'ai_not_configured', 'ai_not_offered', 'ai_not_allowed', 'ai_limit_reached']);

const read = (key: string) => {
  try { return localStorage.getItem(key); } catch { return null; }
};
const write = (key: string, value: string) => {
  try { localStorage.setItem(key, value); } catch { /* it is asked again next time */ }
};

interface Result {
  /** What was translated, and into what: an edited message or another language needs a new one. */
  source: string;
  language: string;
  automatic: boolean;
  text?: string;
  error?: unknown;
}

export interface Translations {
  /** Phase 90: a support case that is translated both ways. */
  support: { customerLanguage: string | null } | null;
  setCustomerLanguage: (language: string) => void;
  /** What agents wrote before their replies were translated, by message. */
  originals: Record<string, string>;
  /** Messages can be translated here. */
  available: boolean;
  /** Why not, when automatic translation is on. */
  reason: string | null;
  receiver: string;
  /** Messages are translated as they come into view. */
  automatic: boolean;
  language: string;
  /** Automatic translation waits because the provider failed. */
  problem: unknown;
  dialog: ReactNode;
  find: (entry: ConversationEntryResponse) => Result | undefined;
  /** On request; asks first when the text goes to a receiver this person has not agreed to yet. */
  translate: (entry: ConversationEntryResponse) => void;
  /** For automatic translation: once for each text. */
  request: (entry: ConversationEntryResponse) => void;
  setAutomatic: (on: boolean) => void;
  setLanguage: (language: string) => void;
  resume: () => void;
}

const newWork = (scope: string) => ({ scope, active: 0, waiting: [] as (() => Promise<void>)[], asked: new Set<string>() });

export function useTranslations(conversationId: string, entries: readonly ConversationEntryResponse[], onError: (error: unknown) => void): Translations {
  const { t } = useTranslation();
  const { user, setUser } = useAuth();
  const [confirm, dialog] = useConfirm();
  const [setup, setSetup] = useState<{ conversationId: string; value: TranslationAvailability } | null>(null);
  const [originals, setOriginals] = useState<Record<string, string>>({});
  const [results, setResults] = useState<Record<string, Result>>({});
  const [problem, setProblem] = useState<unknown>(null);
  const language = user?.preferences.translationLanguage ?? user?.preferences.uiLanguage ?? 'en';
  const scope = `${conversationId}:${language}`;
  const work = useRef(newWork(scope));
  /** Starts afresh for another chat or language: what waited is not wanted any more. */
  const currentWork = useCallback(() => {
    if (work.current.scope !== scope) work.current = newWork(scope);
    return work.current;
  }, [scope]);

  const check = useCallback(async () => {
    const value = await api.getTranslationAvailability(conversationId).catch(() => null);
    setSetup(value && { conversationId, value });
  }, [conversationId]);
  useEffect(() => void check(), [check]);
  useEffect(() => setProblem(null), [scope]);
  useEffect(() => () => void (work.current.waiting = []), []);

  const state = setup?.conversationId === conversationId ? setup.value : null;
  const available = state?.available === true;
  const receiver = state?.receiver ? receiverName(state.receiver, t) : '';
  const automatic = state?.automatic === true;
  const support = state?.support ?? null;

  // The customer's language is recognized once they have written something.
  const newest = entries.findLast((e) => e.kind === 'message' && !e.deletedAtUtc && Boolean(e.body) && e.actor?.id !== user?.id)?.id;
  const lookedAt = useRef<string | null>(null);
  const wantsLanguage = support !== null && support.customerLanguage === null && available;
  const showLanguage = useCallback((customerLanguage: string | null) =>
    setSetup((now) => (now?.conversationId === conversationId ? { ...now, value: { ...now.value, support: { customerLanguage } } } : now)), [conversationId]);
  useEffect(() => {
    if (!wantsLanguage || !newest || lookedAt.current === newest) return;
    lookedAt.current = newest;
    // Without an answer the agent can still choose it.
    api.recognizeCustomerLanguage(conversationId).then((found) => found && showLanguage(found), () => undefined);
  }, [wantsLanguage, newest, conversationId, showLanguage]);

  const sentTranslated = entries.filter((e) => e.translatedTo && !e.deletedAtUtc).map((e) => e.id).join();
  useEffect(() => {
    if (!sentTranslated) return;
    let current = true;
    api.getOriginalReplies(conversationId).then((all) => {
      if (current) setOriginals(Object.fromEntries(all.map((o) => [o.messageId, o.text])));
    }, () => undefined);
    return () => {
      current = false;
    };
  }, [sentTranslated, conversationId]);

  const stillAutomatic = useRef(automatic);
  stillAutomatic.current = automatic;

  const run = useCallback(
    async (entry: ConversationEntryResponse, isAutomatic: boolean) => {
      const base = { source: entry.body ?? '', language, automatic: isAutomatic };
      const mine = currentWork();
      setResults((all) => ({ ...all, [entry.id]: base }));
      try {
        const { translation } = await api.translateMessage(conversationId, entry.id, language);
        if (mine !== work.current) return;
        // Switched off in the meantime: the original stays.
        if (isAutomatic && !stillAutomatic.current) return;
        setResults((all) => ({ ...all, [entry.id]: { ...base, text: translation } }));
      } catch (error) {
        if (mine !== work.current) return;
        const code = error instanceof ApiError ? error.kind === 'http' ? error.code ?? '' : 'ai_provider_unavailable' : '';
        if (unavailable.has(code)) void check();
        if (isAutomatic && (general.has(code) || unavailable.has(code))) {
          mine.waiting = [];
          mine.asked.clear();
          setResults((all) => Object.fromEntries(Object.entries(all).filter(([id]) => id !== entry.id)));
          if (general.has(code)) setProblem(error);
        } else {
          setResults((all) => ({ ...all, [entry.id]: { ...base, error } }));
        }
      }
    },
    [check, conversationId, currentWork, language],
  );

  const accept = useCallback(async () => {
    // For support cases the organization has decided.
    if (support) return true;
    const key = acceptedKey(user?.id ?? '');
    if (read(key) === receiver) return true;
    const yes = await confirm({ title: t('translation.consentTitle'), text: t('translation.consentText', { receiver }), confirmLabel: t('translation.consentAction'), tone: 'primary' });
    if (yes) write(key, receiver);
    return yes;
  }, [confirm, receiver, support, t, user?.id]);

  const active = automatic && available && problem === null;
  const request = useCallback(
    (entry: ConversationEntryResponse) => {
      const queue = currentWork();
      const key = `${entry.id}:${entry.body}`;
      if (!active || queue.asked.has(key)) return;
      queue.asked.add(key);
      queue.waiting.push(() => run(entry, true));
      const pump = () => {
        while (queue.active < atOnce && queue.waiting.length > 0) {
          queue.active++;
          void queue.waiting.shift()!().finally(() => {
            queue.active--;
            pump();
          });
        }
      };
      pump();
    },
    [active, currentWork, run],
  );

  const setAutomatic = async (on: boolean) => {
    if (on && !(await accept())) return;
    if (!on) work.current.waiting = [];
    work.current.asked.clear();
    setProblem(null);
    setSetup({ conversationId, value: await api.setAutomaticTranslation(conversationId, on) });
    // Translations made on request stay.
    if (!on) setResults((all) => Object.fromEntries(Object.entries(all).filter(([, r]) => !r.automatic)));
  };

  return useMemo(
    () => ({
      available, reason: state?.reason ?? null, receiver, automatic, language, problem, dialog, request, support, originals,
      setCustomerLanguage: (next: string) => void api.setCustomerLanguage(conversationId, next).then(showLanguage, onError),
      find: (entry: ConversationEntryResponse) => {
        const result = results[entry.id];
        return result && result.source === (entry.body ?? '') && result.language === language ? result : undefined;
      },
      translate: (entry: ConversationEntryResponse) => void accept().then((yes) => (yes ? run(entry, false) : undefined)),
      setAutomatic: (on: boolean) => void setAutomatic(on).catch(onError),
      setLanguage: (next: string) => void savePreferences({ translationLanguage: next }).then(setUser, onError),
      resume: () => {
        work.current.asked.clear();
        setProblem(null);
      },
    }),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [available, state, receiver, automatic, language, problem, dialog, request, results, accept, run, onError, setUser, originals],
  );
}

export const canTranslate = (entry: ConversationEntryResponse, me: string, translations: Translations) =>
  translations.available && !entry.deletedAtUtc && Boolean(entry.body) && entry.actor?.id !== me;

/** A message's text and, for a support reply that went out translated, what the agent wrote. */
export function MessageText(props: TextProps) {
  return (
    <>
      <TranslatedText {...props} />
      <SentTranslated entry={props.entry} original={props.translations.originals[props.entry.id]} />
    </>
  );
}

interface TextProps {
  entry: ConversationEntryResponse;
  me: string;
  mentions: RichTextMentions | undefined;
  translations: Translations;
}

/** As written, or translated with the original one click away. */
function TranslatedText({ entry, me, mentions, translations }: TextProps) {
  const { t } = useTranslation();
  const [showOriginal, setShowOriginal] = useState(false);
  const element = useRef<HTMLDivElement>(null);
  const [seen, setSeen] = useState(false);
  const body = entry.body ?? '';
  // A customer who writes in the reader's language needs no translation.
  const wanted = translations.automatic && translations.support?.customerLanguage !== translations.language && canTranslate(entry, me, translations);
  const { request } = translations;

  useEffect(() => {
    if (!wanted || seen || !element.current) return;
    if (typeof IntersectionObserver === 'undefined') {
      setSeen(true);
      return;
    }
    const observer = new IntersectionObserver((all) => {
      if (all.some((item) => item.isIntersecting)) setSeen(true);
    }, { root: element.current.closest('.cx-timeline, .cx-thread-body'), threshold: 0.1 });
    observer.observe(element.current);
    return () => observer.disconnect();
  }, [wanted, seen]);
  useEffect(() => {
    if (wanted && seen) request(entry);
  }, [wanted, seen, request, entry]);

  const result = translations.find(entry);
  const written = <RichText className="cx-message-body" text={body} mentions={mentions} />;
  const language = languageName(translations.language);
  const same = result?.text?.trim() === body.trim();
  if (!result?.text || same) {
    return (
      <div ref={element}>
        {written}
        {result && !result.automatic && same && <p className="cx-meta mb-0">{t('translation.same', { language })}</p>}
        {result && !result.automatic && result.text === undefined && result.error === undefined && <p className="cx-meta mb-0" role="status">{t('translation.working')}</p>}
        {result?.error !== undefined && <p className="cx-meta text-danger mb-0">{t('translation.failed')} {errorMessage(result.error, t)}</p>}
      </div>
    );
  }
  return (
    <div ref={element}>
      <div lang={translations.language} dir="auto">
        <RichText className="cx-message-body" text={result.text} mentions={mentions} />
      </div>
      <p className="cx-meta cx-translated">
        <NavIcon name="globe" size={14} />
        <span>{t('translation.done', { language })}</span>
        <button type="button" className="btn btn-sm btn-link p-0" aria-expanded={showOriginal} onClick={() => setShowOriginal((shown) => !shown)}>
          {t(showOriginal ? 'translation.hideOriginal' : 'translation.showOriginal')}
        </button>
      </p>
      {showOriginal && (
        <div className="cx-original" role="group" aria-label={t('translation.original')} dir="auto">
          {written}
        </div>
      )}
    </div>
  );
}

/** Shown while a chat is translated automatically, and in translated support cases. */
export function TranslationBar({ translations }: { translations: Translations }) {
  const { t } = useTranslation();
  const { automatic, available, problem, reason } = translations;
  if (!automatic && !translations.support) return null;
  return (
    <div className="cx-translation-bar" role="group" aria-label={t('translation.title')}>
      <NavIcon name="globe" size={16} />
      {automatic && (
        <label className="cx-translation-language">
          <span>{t('translation.into')}</span>
          <select className="form-select form-select-sm" value={translations.language} onChange={(e) => translations.setLanguage(e.target.value)}>
            {translationLanguages.map(([code, name]) => <option key={code} value={code} lang={code}>{name}</option>)}
          </select>
        </label>
      )}
      <CustomerLanguage translations={translations} />
      {available && automatic && <span className="cx-meta">{t('translation.sentTo', { receiver: translations.receiver })}</span>}
      {!available && reason && <span className="cx-meta" role="status">{t(`errors.${reason}`)}</span>}
      {available && problem !== null && (
        <span className="cx-meta text-danger" role="status">
          {errorMessage(problem, t)}{' '}
          <button type="button" className="btn btn-sm btn-link p-0 align-baseline" onClick={translations.resume}>{t('messages.retry')}</button>
        </span>
      )}
      {(automatic || available) && (
        <button type="button" className="btn btn-sm btn-outline-secondary ms-auto" onClick={() => translations.setAutomatic(!automatic)}>
          {t(!automatic ? 'translation.startSupport' : translations.support ? 'translation.stopSupport' : 'translation.stop')}
        </button>
      )}
    </div>
  );
}

/** The account's setting: into which language messages are translated, everywhere. */
export function TranslationLanguageSetting({ onError }: { onError: (error: unknown) => void }) {
  const { t } = useTranslation();
  const { user, setUser } = useAuth();
  if (!user) return null;
  return (
    <>
      <label className="form-label" htmlFor="pref-translation">{t('translation.setting')}</label>
      <select id="pref-translation" className="form-select form-select-sm" value={user.preferences.translationLanguage ?? 'display'}
        onChange={(e) => void savePreferences({ translationLanguage: e.target.value }).then(setUser, onError)}>
        <option value="display">{t('translation.sameAsDisplay')}</option>
        {translationLanguages.map(([code, name]) => <option key={code} value={code} lang={code}>{name}</option>)}
      </select>
      <div className="form-text">{t('translation.settingHint')}</div>
    </>
  );
}
