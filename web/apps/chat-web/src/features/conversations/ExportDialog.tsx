import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { ConversationExportResponse, ConversationExportsResponse } from '../../shared/api/contracts';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { formatBytes } from '../attachments/Attachments';
import { errorMessage } from '../auth/errors';
import * as api from './conversationsApi';

const pollMs = 2000;

/** Midnight of a date field in this browser's time zone; `days` later for the end of a period. */
function dayStart(value: string, days = 0): string | null {
  if (!value) return null;
  const [year, month, day] = value.split('-').map(Number);
  return new Date(year!, month! - 1, day! + days).toISOString();
}

/** Phase 79 (ADR-043): ask for a copy of the conversation and download your own ones until they expire. */
export function ExportDialog({ conversationId, onClose }: { conversationId: string; onClose: () => void }) {
  const { t, i18n } = useTranslation();
  const [data, setData] = useState<ConversationExportsResponse | null>(null);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [includeFiles, setIncludeFiles] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const dialog = useRef<HTMLDivElement>(null);
  useEffect(() => dialog.current?.focus(), []);

  const load = useCallback(() => api.listExports(conversationId).then(setData), [conversationId]);
  useEffect(() => {
    load().catch(setError);
  }, [load]);

  const unfinished = data?.items.some((e) => e.status === 'pending' || e.status === 'running') ?? false;
  useEffect(() => {
    if (!unfinished) return;
    // A failed poll is tried again at the next one.
    const timer = setInterval(() => void load().catch(() => undefined), pollMs);
    return () => clearInterval(timer);
  }, [unfinished, load]);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
      await load();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
      // The pressed button may be gone: keep the focus inside, so Escape still works.
      dialog.current?.focus();
    }
  };

  const submit = (event: FormEvent) => {
    event.preventDefault();
    void run(() =>
      api.requestExport(conversationId, {
        from: dayStart(from),
        to: dayStart(to, 1),
        includeFiles,
        timeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
        language: i18n.language,
      }),
    );
  };

  const period = (item: ConversationExportResponse) => {
    const day = (value: string, back = 0) => new Date(Date.parse(value) - back).toLocaleDateString(i18n.language);
    if (item.from && item.to) return t('exports.period', { from: day(item.from), to: day(item.to, 1) });
    if (item.from) return t('exports.periodFrom', { from: day(item.from) });
    if (item.to) return t('exports.periodTo', { to: day(item.to, 1) });
    return t('exports.everything');
  };

  return (
    <div className="cx-modal-backdrop" role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="cx-modal" role="dialog" aria-modal="true" aria-labelledby="export-title" tabIndex={-1} ref={dialog} onKeyDown={(e) => e.key === 'Escape' && onClose()}>
        <div className="d-flex justify-content-between align-items-center mb-2">
          <h3 id="export-title" className="h5 mb-0">{t('exports.title')}</h3>
          <button type="button" className="btn-close" aria-label={t('exports.close')} onClick={onClose} />
        </div>
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        {data && !data.canExport && <p className="cx-muted">{t('exports.notAllowed')}</p>}
        {data?.canExport && (
          <form onSubmit={submit}>
            <p className="cx-meta">{t('exports.hint', { count: data.availableDays })}</p>
            <div className="row g-2">
              <div className="col-sm-6">
                <label className="form-label" htmlFor="export-from">{t('exports.from')}</label>
                <input id="export-from" type="date" className="form-control" value={from} max={to || undefined} onChange={(e) => setFrom(e.target.value)} />
              </div>
              <div className="col-sm-6">
                <label className="form-label" htmlFor="export-to">{t('exports.to')}</label>
                <input id="export-to" type="date" className="form-control" value={to} min={from || undefined} onChange={(e) => setTo(e.target.value)} />
              </div>
            </div>
            <p className="cx-meta mt-1">{t('exports.rangeHint')}</p>
            <div className="form-check">
              <input id="export-files" type="checkbox" className="form-check-input" checked={includeFiles} onChange={(e) => setIncludeFiles(e.target.checked)} />
              <label className="form-check-label" htmlFor="export-files">
                {t('exports.includeFiles', { size: formatBytes(data.maxFileBytes, i18n.language) })}
              </label>
            </div>
            <p className="cx-meta mt-2">{t('exports.visible')}</p>
            <button type="submit" className="btn btn-primary" disabled={busy || unfinished}>{t('exports.request')}</button>
          </form>
        )}
        {data && data.items.length > 0 && (
          <>
            <h4 className="h6 mt-4">{t('exports.yours')}</h4>
            <ul className="list-unstyled mb-0" aria-live="polite">
              {data.items.map((item) => (
                <li key={item.id} className="cx-deleted-item">
                  <p className="mb-1">{period(item)}</p>
                  <p className="cx-meta mb-1">
                    {t(`exports.status.${item.status}`)} · {formatDateTime(item.requestedAtUtc, i18n.language)}
                    {item.status === 'ready' && (
                      <> · {t('exports.messages', { count: item.messages })} · {t('exports.files', { count: item.files })} · {formatBytes(item.size, i18n.language)}</>
                    )}
                  </p>
                  {item.skippedFiles > 0 && <p className="cx-meta mb-1">{t('exports.skipped', { count: item.skippedFiles })}</p>}
                  <div className="d-flex flex-wrap gap-2 align-items-center">
                    {item.status === 'ready' && (
                      <a className="btn btn-sm btn-outline-primary" href={api.exportUrl(conversationId, item.id)} download>
                        {t('exports.download')}
                      </a>
                    )}
                    <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => void run(() => api.deleteExport(conversationId, item.id))}>
                      {t(item.status === 'pending' || item.status === 'running' ? 'exports.cancel' : 'exports.delete')}
                    </button>
                    {item.status === 'ready' && item.expiresAtUtc && (
                      <span className="cx-meta">{t('exports.until', { date: formatDateTime(item.expiresAtUtc, i18n.language) })}</span>
                    )}
                  </div>
                </li>
              ))}
            </ul>
          </>
        )}
      </div>
    </div>
  );
}
