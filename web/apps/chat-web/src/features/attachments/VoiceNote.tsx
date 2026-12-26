import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { errorMessage } from '../auth/errors';
import { formatBytes } from './Attachments';
import { revealDuration } from './mediaDuration';

/** The recording was uploaded but not cleared for sending (still being scanned, or rejected). */
export class VoiceNoteNotReady extends Error {}

/** Phase 69: the longest voice note; recording stops on its own here. */
export const maxVoiceNoteSeconds = 5 * 60;

/** Recording formats in order of preference, with the extension the server validates them under. */
const formats = [
  { mimeType: 'audio/webm;codecs=opus', type: 'audio/webm', extension: 'weba' },
  { mimeType: 'audio/webm', type: 'audio/webm', extension: 'weba' },
  { mimeType: 'audio/ogg;codecs=opus', type: 'audio/ogg', extension: 'ogg' },
  { mimeType: 'audio/mp4', type: 'audio/mp4', extension: 'm4a' },
] as const;

type Format = (typeof formats)[number];

/** The first format this browser can record that the installation accepts; null hides voice notes. */
export function pickVoiceFormat(allowedExtensions: readonly string[] | undefined): Format | null {
  if (typeof window === 'undefined' || typeof window.MediaRecorder === 'undefined' || !navigator.mediaDevices?.getUserMedia) return null;
  return formats.find((f) => (!allowedExtensions || allowedExtensions.includes(f.extension)) && MediaRecorder.isTypeSupported(f.mimeType)) ?? null;
}

/** 0:07, 4:59. */
export const formatDuration = (seconds: number) => `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, '0')}`;

/** "voice-note-20261209-103012.weba" in local time. */
const fileNameAt = (at: Date, extension: string) => {
  const p = (n: number) => String(n).padStart(2, '0');
  return `voice-note-${at.getFullYear()}${p(at.getMonth() + 1)}${p(at.getDate())}-${p(at.getHours())}${p(at.getMinutes())}${p(at.getSeconds())}.${extension}`;
};

type State =
  | { step: 'idle' }
  | { step: 'recording'; seconds: number }
  | { step: 'preview'; file: File; url: string; seconds: number; stoppedAtLimit: boolean }
  | { step: 'sending'; file: File; url: string; seconds: number };

/**
 * Phase 69: voice notes with a preview before sending. The microphone button records (asking for
 * permission the first time); Stop shows a player to listen back, with Send, Record again and
 * Discard. Nothing leaves the browser until Send.
 */
export function useVoiceNote({
  allowedExtensions,
  maxFileSize,
  disabled,
  onSend,
  maxSeconds = maxVoiceNoteSeconds,
  labels,
}: {
  allowedExtensions: readonly string[] | undefined;
  maxFileSize: number | undefined;
  disabled?: boolean;
  /** Uploads the recording and sends it as a message; a rejection keeps the preview. */
  onSend: (file: File) => Promise<void>;
  maxSeconds?: number;
  /** Phase 91: where a recording is not a message. The button then shows its text. */
  labels?: { record: string; panel: string; send: string };
}): { button: ReactNode; panel: ReactNode; active: boolean } {
  const { t, i18n } = useTranslation();
  const [state, setState] = useState<State>({ step: 'idle' });
  const [error, setError] = useState<string | null>(null);
  const format = useRef<Format | null>(null);
  const recorder = useRef<MediaRecorder | null>(null);
  const stream = useRef<MediaStream | null>(null);
  const chunks = useRef<Blob[]>([]);
  const started = useRef(0);
  const cancelled = useRef(false);
  const timer = useRef<ReturnType<typeof setInterval> | null>(null);
  const stoppedAtLimit = useRef(false);
  const available = pickVoiceFormat(allowedExtensions) !== null;

  const release = useCallback(() => {
    if (timer.current) clearInterval(timer.current);
    timer.current = null;
    stream.current?.getTracks().forEach((track) => track.stop());
    stream.current = null;
  }, []);

  // Free the microphone and the preview when the composer goes away.
  const urlRef = useRef<string | null>(null);
  urlRef.current = state.step === 'preview' || state.step === 'sending' ? state.url : null;
  useEffect(
    () => () => {
      cancelled.current = true;
      if (recorder.current?.state === 'recording') recorder.current.stop();
      release();
      if (urlRef.current) URL.revokeObjectURL(urlRef.current);
    },
    [release],
  );

  const stop = useCallback((atLimit = false) => {
    if (recorder.current?.state !== 'recording') return;
    stoppedAtLimit.current = atLimit;
    recorder.current.stop();
  }, []);

  const start = async () => {
    setError(null);
    const chosen = pickVoiceFormat(allowedExtensions);
    if (!chosen) return;
    format.current = chosen;
    try {
      stream.current = await navigator.mediaDevices.getUserMedia({ audio: true });
    } catch {
      setError(t('voice.unavailable'));
      return;
    }
    chunks.current = [];
    cancelled.current = false;
    const media = new MediaRecorder(stream.current, { mimeType: chosen.mimeType });
    recorder.current = media;
    media.ondataavailable = (event) => {
      if (event.data.size > 0) chunks.current.push(event.data);
    };
    media.onstop = () => {
      const seconds = Math.min(maxSeconds, (Date.now() - started.current) / 1000);
      release();
      if (cancelled.current) {
        setState({ step: 'idle' });
        return;
      }
      const file = new File(chunks.current, fileNameAt(new Date(), chosen.extension), { type: chosen.type });
      if (file.size === 0) {
        setError(t('voice.empty'));
        setState({ step: 'idle' });
        return;
      }
      setState({ step: 'preview', file, url: URL.createObjectURL(file), seconds, stoppedAtLimit: stoppedAtLimit.current });
    };
    started.current = Date.now();
    media.start(1000);
    setState({ step: 'recording', seconds: 0 });
    timer.current = setInterval(() => {
      const seconds = (Date.now() - started.current) / 1000;
      if (seconds >= maxSeconds) stop(true);
      else setState((s) => (s.step === 'recording' ? { step: 'recording', seconds } : s));
    }, 250);
  };

  const cancel = () => {
    cancelled.current = true;
    if (recorder.current?.state === 'recording') recorder.current.stop();
    else setState({ step: 'idle' });
  };

  const discard = () => {
    if (state.step === 'preview') URL.revokeObjectURL(state.url);
    setError(null);
    setState({ step: 'idle' });
  };

  const send = async () => {
    if (state.step !== 'preview') return;
    if (maxFileSize && state.file.size > maxFileSize) {
      setError(t('attachments.tooLarge', { size: formatBytes(maxFileSize, i18n.language) }));
      return;
    }
    const { file, url, seconds } = state;
    setError(null);
    setState({ step: 'sending', file, url, seconds });
    try {
      await onSend(file);
      URL.revokeObjectURL(url);
      setState({ step: 'idle' });
    } catch (err) {
      setError(err instanceof VoiceNoteNotReady ? t('voice.notReady') : errorMessage(err, t));
      setState({ step: 'preview', file, url, seconds, stoppedAtLimit: false });
    }
  };

  const button =
    available && state.step === 'idle' ? (
      <button type="button" className={labels ? 'btn btn-outline-secondary' : 'cx-tool'} disabled={disabled} onClick={() => void start()} title={labels ? undefined : t('voice.record')}>
        <MicGlyph />
        <span className={labels ? 'ms-1' : 'visually-hidden'}>{labels?.record ?? t('voice.record')}</span>
      </button>
    ) : null;

  const panel =
    state.step === 'idle' ? (
      error && (
        <p className="cx-voice-error" role="alert">
          {error}
        </p>
      )
    ) : (
      <div className="cx-voice" role="group" aria-label={labels?.panel ?? t('voice.label')}>
        {state.step === 'recording' ? (
          <>
            <span className="cx-voice-dot" aria-hidden="true" />
            <span className="cx-voice-status" role="status">
              {t('voice.recording')} <span className="cx-voice-time">{formatDuration(state.seconds)}</span>
            </span>
            <span className="cx-meta">{t('voice.limit', { time: formatDuration(maxSeconds) })}</span>
            <span className="cx-composer-spacer" />
            <button type="button" className="btn btn-sm btn-outline-secondary" onClick={cancel}>
              {t('voice.cancel')}
            </button>
            <button type="button" className="btn btn-sm btn-primary" onClick={() => stop()}>
              {t('voice.stop')}
            </button>
          </>
        ) : (
          <>
            <audio className="cx-voice-player" src={state.url} controls preload="metadata" aria-label={t('voice.preview')} onLoadedMetadata={revealDuration} />
            <span className="cx-meta">
              {formatDuration(state.seconds)} · {formatBytes(state.file.size, i18n.language)}
              {state.step === 'preview' && state.stoppedAtLimit && ` · ${t('voice.stoppedAtLimit')}`}
            </span>
            <span className="cx-composer-spacer" />
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={state.step === 'sending'} onClick={discard}>
              {t('voice.discard')}
            </button>
            <button
              type="button"
              className="btn btn-sm btn-outline-secondary"
              disabled={state.step === 'sending'}
              onClick={() => {
                discard();
                void start();
              }}
            >
              {t('voice.again')}
            </button>
            <button type="button" className="btn btn-sm btn-primary" disabled={state.step === 'sending'} onClick={() => void send()}>
              {state.step === 'sending' ? t('voice.sending') : labels?.send ?? t('voice.send')}
            </button>
          </>
        )}
        {error && (
          <p className="cx-voice-error w-100" role="alert">
            {error}
          </p>
        )}
      </div>
    );

  return { button, panel, active: state.step !== 'idle' };
}

function MicGlyph() {
  return (
    <svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true" focusable="false">
      <rect x="9" y="3" width="6" height="11" rx="3" fill="none" stroke="currentColor" strokeWidth="1.8" />
      <path d="M5.5 11a6.5 6.5 0 0 0 13 0M12 17.5V21M8.5 21h7" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" />
    </svg>
  );
}
