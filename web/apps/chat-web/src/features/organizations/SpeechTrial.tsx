import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { AiJob } from '../../shared/api/contracts';
import { FormAlert } from '../../shared/components/Field';
import { pickVoiceFormat, useVoiceNote } from '../attachments/VoiceNote';
import { errorMessage } from '../auth/errors';
import * as api from './aiApi';

const unfinished = (trial: AiJob | null) => trial?.state === 'waiting' || trial?.state === 'running';
/** What the server measures; WAV has no recorder in browsers. */
const accepted = ['weba', 'ogg', 'm4a'];
export const maxTrialSeconds = 60;

/** Phase 91: an owner records a sentence and sees what the provider makes of it. It takes the same queue as everything later. */
export function SpeechTrial({ organizationId, onFinished, pollMs = 2000 }: { organizationId: string; onFinished: () => void; pollMs?: number }) {
  const { t, i18n } = useTranslation();
  const [trial, setTrial] = useState<AiJob | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const finished = useRef(onFinished);
  finished.current = onFinished;

  useEffect(() => {
    let current = true;
    api.getTrial(organizationId).then((value) => current && setTrial(value), (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [organizationId]);

  // Looks again until it is finished; a missed answer is made up for by the next one.
  const waiting = unfinished(trial);
  useEffect(() => {
    if (!waiting) return;
    let current = true;
    const timer = setInterval(() => {
      api.getTrial(organizationId).then((value) => {
        if (!current) return;
        setTrial(value);
        if (!unfinished(value)) finished.current();
      }, () => undefined);
    }, pollMs);
    return () => {
      current = false;
      clearInterval(timer);
    };
  }, [organizationId, waiting, pollMs]);

  const recorder = useVoiceNote({
    allowedExtensions: accepted,
    maxFileSize: 5 * 1024 * 1024,
    maxSeconds: maxTrialSeconds,
    disabled: busy || waiting,
    labels: { record: t('ai.speech.trial.record'), panel: t('ai.speech.trial.recording'), send: t('ai.speech.trial.send') },
    onSend: async (file) => {
      setError(null);
      setTrial(await api.startTrial(organizationId, file));
    },
  });

  const run = async (action: () => Promise<AiJob | null>) => {
    setBusy(true);
    setError(null);
    try {
      setTrial(await action());
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };

  const time = (value: string) => new Date(value).toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit', second: '2-digit' });
  const state = (job: AiJob) => {
    if (job.state === 'waiting') return job.nextAttemptAt
      ? t('ai.speech.trial.again', { time: time(job.nextAttemptAt), attempt: job.attempts + 1, attempts: job.maxAttempts })
      : t('ai.speech.trial.waiting');
    return t(`ai.speech.trial.${job.state}`);
  };
  return (
    <div className="mt-4">
      <h3 className="fs-6">{t('ai.speech.trial.title')}</h3>
      <p className="cx-muted mb-2">{t('ai.speech.trial.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {trial && !recorder.active && (
        <div className="mb-3">
          <p className="cx-admin-state" role="status">
            <span className={`cx-dot ${trial.state === 'done' ? 'cx-dot-ok' : trial.state === 'failed' || trial.nextAttemptAt ? 'cx-dot-warn' : 'cx-dot-off'}`} aria-hidden /> {state(trial)}
          </p>
          {trial.error && trial.state !== 'cancelled' && <p className="mb-2">{t(`errors.${trial.error}`)}</p>}
          {trial.state === 'done' && (trial.text ? <blockquote className="cx-speech-text" aria-label={t('ai.speech.trial.result')}>{trial.text}</blockquote> : <p className="mb-2">{t('ai.speech.trial.nothing')}</p>)}
          <div className="d-flex flex-wrap gap-2">
            {waiting && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} onClick={() => void run(() => api.changeTrial(organizationId, trial.id, 'cancel'))}>{t('ai.speech.trial.cancel')}</button>}
            {trial.state === 'failed' && <button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={() => void run(() => api.changeTrial(organizationId, trial.id, 'retry'))}>{t('ai.speech.trial.retry')}</button>}
            {!waiting && <button type="button" className="btn btn-sm btn-outline-secondary" disabled={busy} onClick={() => void run(async () => {
              await api.removeTrial(organizationId);
              return null;
            })}>{t('ai.speech.trial.remove')}</button>}
          </div>
        </div>
      )}
      {!waiting && recorder.button}
      {recorder.panel}
      {pickVoiceFormat(accepted) === null && <p className="cx-muted mb-0">{t('ai.speech.trial.noRecorder')}</p>}
    </div>
  );
}
