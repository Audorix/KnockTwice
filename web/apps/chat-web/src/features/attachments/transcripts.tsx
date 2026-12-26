import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { TranscriptionAvailability, VoiceTranscript } from '../../shared/api/contracts';
import { ApiError, getJson, sendJson } from '../../shared/api/httpClient';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { useAuth } from '../auth/AuthContext';
import { errorMessage } from '../auth/errors';
import { receiverName } from '../organizations/aiApi';

/** Phase 92: voice notes as text, on request and for everybody who can read the message. */

const url = (attachmentId: string) => `/api/v1/attachments/${encodeURIComponent(attachmentId)}/transcript`;
const unavailable = new Set(['ai_off', 'ai_not_configured', 'ai_not_offered', 'ai_not_allowed', 'ai_limit_reached']);

export interface Transcription {
  /** People can ask here. Known after the first voice note has come into view. */
  available: boolean;
  /** Asks the server once for each conversation, or again. */
  check: (again?: boolean) => void;
  /** Asks the person first when recordings go to a receiver they have not agreed to yet. */
  accept: () => Promise<boolean>;
  dialog: ReactNode;
}

export function useTranscription(conversationId: string): Transcription {
  const { t } = useTranslation();
  const { user } = useAuth();
  const [confirm, dialog] = useConfirm();
  const [found, setFound] = useState<{ conversationId: string; value: TranscriptionAvailability } | null>(null);
  const asked = useRef<string | null>(null);
  const check = useCallback((again = false) => {
    if (!again && asked.current === conversationId) return;
    asked.current = conversationId;
    getJson<TranscriptionAvailability>(`/api/v1/conversations/${encodeURIComponent(conversationId)}/transcription`).then(
      ({ body }) => setFound(body ? { conversationId, value: body } : null),
      () => setFound(null),
    );
  }, [conversationId]);

  const state = found?.conversationId === conversationId ? found.value : null;
  const receiver = state?.receiver ? receiverName(state.receiver, t) : '';
  const key = `chatx.transcription.receiver.${user?.id ?? ''}`;
  const accept = useCallback(async () => {
    try {
      if (localStorage.getItem(key) === receiver) return true;
    } catch { /* it is asked every time */ }
    const yes = await confirm({ title: t('transcript.consentTitle'), text: t('transcript.consentText', { receiver }), confirmLabel: t('transcript.action'), tone: 'primary' });
    if (yes) {
      try { localStorage.setItem(key, receiver); } catch { /* it is asked again next time */ }
    }
    return yes;
  }, [confirm, key, receiver, t]);
  const available = state?.available === true;
  return useMemo(() => ({ available, check, accept, dialog }), [accept, available, check, dialog]);
}

/** Under a voice note: its text, or the way to it. */
export function VoiceText({ id, text, transcription, pollMs = 2000 }: { id: string; text: string | null; transcription?: Transcription | undefined; pollMs?: number }) {
  const { t, i18n } = useTranslation();
  const [job, setJob] = useState<VoiceTranscript | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const check = transcription?.check;
  const missing = text === null;
  useEffect(() => {
    if (missing) check?.();
  }, [check, missing]);

  // The message brings the text to everybody; asking tells whoever waits how far it is.
  const waiting = missing && (job?.state === 'waiting' || job?.state === 'running');
  useEffect(() => {
    if (!waiting) return;
    let current = true;
    const timer = setInterval(() => {
      getJson<VoiceTranscript>(url(id)).then(({ body }) => {
        if (current && body) setJob(body);
      }, () => undefined);
    }, pollMs);
    return () => {
      current = false;
      clearInterval(timer);
    };
  }, [id, pollMs, waiting]);

  const run = async (action: '' | '/cancel') => {
    setBusy(true);
    setError(null);
    try {
      if (action === '' && !(await transcription!.accept())) return;
      setJob((await sendJson<VoiceTranscript>('POST', url(id) + action))!);
    } catch (reason) {
      setError(reason);
      if (reason instanceof ApiError && reason.kind === 'http' && unavailable.has(reason.code ?? '')) check?.(true);
    } finally {
      setBusy(false);
    }
  };

  const written = text ?? (job?.state === 'done' ? job.text : null);
  if (written !== null) {
    return written ? (
      <figure className="cx-voice-text">
        <figcaption className="cx-meta">{t('transcript.label')}</figcaption>
        <blockquote>{written}</blockquote>
      </figure>
    ) : (
      <p className="cx-voice-text cx-meta">{t('transcript.nothing')}</p>
    );
  }

  const problem = error !== null ? errorMessage(error, t) : job?.error ? t(`errors.${job.error}`) : null;
  if (waiting && job) {
    return (
      <div className="cx-voice-text cx-meta">
        <span role="status">
          {job.state === 'running' ? t('transcript.running') : job.nextAttemptAt
            ? t('transcript.again', { time: new Date(job.nextAttemptAt).toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit' }) })
            : t('transcript.waiting')}
        </span>
        {job.canCancel && <button type="button" className="btn btn-sm btn-link p-0" disabled={busy} onClick={() => void run('/cancel')}>{t('transcript.cancel')}</button>}
      </div>
    );
  }
  if (!transcription?.available && problem === null) return null;
  return (
    <div className="cx-voice-text">
      {problem !== null && <span className="cx-meta" role="alert">{t('transcript.failed')} {problem}</span>}
      {transcription?.available && (
        <button type="button" className="btn btn-sm btn-link p-0" disabled={busy} onClick={() => void run('')}>
          {t(job?.state === 'failed' ? 'transcript.retry' : 'transcript.action')}
        </button>
      )}
    </div>
  );
}
