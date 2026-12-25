import { useCallback, useEffect, useState, type ChangeEvent, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from '../../app/router';
import type { ImportChannelResponse, ImportReportResponse, ImportResponse, ImportsResponse, WorkspaceResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { formatBytes } from '../attachments/Attachments';
import { errorMessage } from '../auth/errors';
import * as api from './organizationsApi';

const pollMs = 2000;
const running = (item: ImportResponse) => item.status === 'checking' || item.status === 'importing';

/** Phase 80 (ADR-044): owners bring in a Slack export: upload, read the report, choose channels, start. */
export function OrganizationImportsSection({ organizationId, workspaces }: { organizationId: string; workspaces: WorkspaceResponse[] }) {
  const { t, i18n } = useTranslation();
  const [data, setData] = useState<ImportsResponse | null>(null);
  const [busy, setBusy] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [confirm, confirmDialog] = useConfirm();

  const load = useCallback(() => api.listImports(organizationId).then(setData), [organizationId]);
  useEffect(() => {
    load().catch(setError);
  }, [load]);

  const working = data?.items.some(running) ?? false;
  useEffect(() => {
    if (!working) return;
    // A failed poll is tried again at the next one.
    const timer = setInterval(() => void load().catch(() => undefined), pollMs);
    return () => clearInterval(timer);
  }, [working, load]);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (err) {
      setError(err);
    } finally {
      await load().catch(() => undefined);
      setBusy(false);
    }
  };

  const upload = (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;
    setUploading(true);
    void run(() => api.uploadImport(organizationId, file)).finally(() => setUploading(false));
  };

  const remove = (item: ImportResponse) =>
    void confirm({
      title: t('imports.deleteTitle'),
      text: t(item.status === 'completed' ? 'imports.deleteCompletedText' : 'imports.deleteText'),
      confirmLabel: t('imports.delete'),
    }).then((ok) => { if (ok) void run(() => api.deleteImport(organizationId, item.id)); });

  const unfinished = data?.items.some((i) => i.status !== 'completed') ?? false;
  return (
    <section className="cx-card" aria-labelledby="org-imports-title">
      {confirmDialog}
      <h2 id="org-imports-title" className="cx-card-title">{t('imports.title')}</h2>
      <p className="cx-muted">{t('imports.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {data?.maxFileBytes === 0 && <p className="cx-muted mb-0">{t('errors.imports_disabled')}</p>}
      {data && data.maxFileBytes > 0 && !unfinished && (
        <div>
          <label className="form-label" htmlFor="org-import-file">{t('imports.file', { size: formatBytes(data.maxFileBytes, i18n.language) })}</label>
          <input id="org-import-file" type="file" accept=".zip,application/zip" className="form-control" disabled={busy} onChange={upload} />
          <p className="cx-meta mt-1 mb-0">{t('imports.checkFirst')}</p>
        </div>
      )}
      <p className="cx-meta mb-0" role="status">{uploading ? t('imports.uploading') : ''}</p>
      {data && data.items.length > 0 && (
        <ul className="list-unstyled mt-3 mb-0">
          {data.items.map((item) => (
            <li key={item.id} className="cx-deleted-item">
              <p className="mb-1 text-break"><strong>{item.fileName}</strong> <span className="cx-meta">{formatBytes(item.size, i18n.language)}</span></p>
              <p className="cx-meta mb-1" role="status">
                {t(`imports.status.${item.status}`)} · {formatDateTime(item.completedAtUtc ?? item.createdAtUtc, i18n.language)}
                {item.totalMessages > 0 && <> · {t('imports.progress', { done: item.doneMessages, total: item.totalMessages })}</>}
              </p>
              {item.status === 'importing' && (
                <progress className="cx-import-progress" aria-label={t('imports.status.importing')} max={item.totalMessages} value={item.doneMessages} />
              )}
              {item.status === 'failed' && <FormAlert tone="danger">{t(`errors.${item.errorCode ?? 'import_failed'}`)}</FormAlert>}
              {!running(item) && (
                <ImportDetails key={item.status} organizationId={organizationId} item={item} workspaces={workspaces} retentionDays={data.messageRetentionDays}
                  busy={busy} onStart={(workspaceId, channelIds) => void run(() => api.startImport(organizationId, item.id, workspaceId, channelIds))} />
              )}
              <div className="d-flex flex-wrap gap-2 align-items-center mt-2">
                {item.canRetry && (
                  <button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={() => void run(() => api.retryImport(organizationId, item.id))}>
                    {t('imports.retry')}
                  </button>
                )}
                <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => remove(item)}>
                  {t(running(item) ? 'imports.cancel' : 'imports.delete')}
                </button>
                {item.expiresAtUtc && <span className="cx-meta">{t('imports.until', { date: formatDateTime(item.expiresAtUtc, i18n.language) })}</span>}
              </div>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

/** The report of one import; before the start also the choice of workspace and channels. */
function ImportDetails({ organizationId, item, workspaces, retentionDays, busy, onStart }: {
  organizationId: string;
  item: ImportResponse;
  workspaces: WorkspaceResponse[];
  retentionDays: number;
  busy: boolean;
  onStart: (workspaceId: string, channelIds: string[]) => void;
}) {
  const { t, i18n } = useTranslation();
  const [report, setReport] = useState<ImportReportResponse | null>(null);
  const [error, setError] = useState<unknown>(null);
  const mine = workspaces.filter((w) => w.myRole);
  const [workspaceId, setWorkspaceId] = useState(mine[0]?.id ?? '');
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set());
  const choosing = item.status === 'checked';

  useEffect(() => {
    api.getImport(organizationId, item.id).then((full) => {
      setReport(full.report);
      setChosen(new Set(full.report?.channels.filter((c) => c.state !== 'imported').map((c) => c.id)));
    }, setError);
  }, [organizationId, item.id]);

  if (error !== null) return <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>;
  if (!report) return null;

  const channels = choosing ? report.channels : report.channels.filter((c) => c.selected);
  const open = channels.filter((c) => c.state !== 'imported');
  const oldest = channels.map((c) => c.from).filter((d): d is string => d !== null).sort()[0];
  const expiring = choosing && retentionDays > 0 && oldest !== undefined && Date.parse(oldest) < Date.now() - retentionDays * 86_400_000;
  const reactions = channels.reduce((sum, c) => sum + c.reactions, 0);
  const day = (value: string) => new Date(value).toLocaleDateString(i18n.language);
  const left = (channel: ImportChannelResponse) =>
    Object.entries(channel.skipped).map(([reason, count]) => t(`imports.skipped.${reason}`, { count })).join(', ');
  const toggle = (id: string) => setChosen((now) => {
    const next = new Set(now);
    if (!next.delete(id)) next.add(id);
    return next;
  });
  const submit = (event: FormEvent) => {
    event.preventDefault();
    onStart(workspaceId, [...chosen]);
  };

  return (
    <form onSubmit={submit}>
      {choosing && (
        <>
          <p className="mb-1">{t('imports.people', { matched: report.matchedPeople, total: report.people })}</p>
          {report.unmatched.length > 0 && (
            <details className="mb-1">
              <summary>{t('imports.unmatched', { count: report.people - report.matchedPeople })}</summary>
              <p className="cx-meta mb-0 text-break">{report.unmatched.join(', ')}</p>
            </details>
          )}
        </>
      )}
      <fieldset disabled={busy} className="cx-import-scroll">
        <legend className="visually-hidden">{t('imports.channels')}</legend>
        <table className="cx-table">
          <thead>
            <tr>
              <th scope="col">{t('imports.channel')}</th>
              <th scope="col">{t('imports.messages')}</th>
              <th scope="col">{t('imports.leftOut')}</th>
            </tr>
          </thead>
          <tbody>
            {channels.map((c) => (
              <tr key={c.id}>
                <td>
                  {choosing ? (
                    <div className="form-check mb-0">
                      <input id={`import-${item.id}-${c.id}`} type="checkbox" className="form-check-input" checked={chosen.has(c.id)} disabled={c.state === 'imported'}
                        onChange={() => toggle(c.id)} />
                      <label className="form-check-label text-break" htmlFor={`import-${item.id}-${c.id}`}>{c.name}</label>
                    </div>
                  ) : c.conversationId ? <Link to={`/conversations?id=${encodeURIComponent(c.conversationId)}`}>{c.name}</Link> : <span className="text-break">{c.name}</span>}
                  <span className="cx-meta">
                    {[c.private && t('imports.private'), c.archived && t('imports.archived'), choosing && c.state === 'imported' && t('imports.already'), c.state === 'partial' && t('imports.partial')]
                      .filter(Boolean).join(' · ')}
                  </span>
                </td>
                <td>
                  {c.messages}
                  {c.from && c.to && <div className="cx-meta">{day(c.from)} – {day(c.to)}</div>}
                </td>
                <td className="cx-meta">{left(c) || '–'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </fieldset>
      {report.skipped.length > 0 && (
        <details className="my-1">
          <summary>{t('imports.skippedList')}</summary>
          <ul className="cx-meta cx-import-skipped mb-0">
            {report.skipped.map((s, i) => (
              <li key={i} className="text-break">
                {s.channel}{s.at && <> · {formatDateTime(s.at, i18n.language)}</>} · {t(`imports.reason.${s.reason}`)}{s.detail && <>: {s.detail}</>}
              </li>
            ))}
          </ul>
        </details>
      )}
      {choosing && (
        <>
          <p className="cx-meta mb-1">
            {t('imports.never')}
            {report.directConversations > 0 && <> {t('imports.direct', { count: report.directConversations })}</>}
            {reactions > 0 && <> {t('imports.reactions', { count: reactions })}</>}
          </p>
          {expiring && <FormAlert tone="info">{t('imports.retention', { count: retentionDays })}</FormAlert>}
          {open.length > 0 && mine.length === 0 && <p className="cx-muted">{t('imports.noWorkspace')}</p>}
          {open.length > 0 && mine.length > 0 && (
            <div className="d-flex flex-wrap gap-2 align-items-end mt-2">
              <div>
                <label className="form-label" htmlFor={`import-workspace-${item.id}`}>{t('imports.workspace')}</label>
                <select id={`import-workspace-${item.id}`} className="form-select" value={workspaceId} onChange={(e) => setWorkspaceId(e.target.value)}>
                  {mine.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
                </select>
              </div>
              <button type="submit" className="btn btn-primary" disabled={busy || chosen.size === 0}>{t('imports.start', { count: chosen.size })}</button>
            </div>
          )}
        </>
      )}
    </form>
  );
}
