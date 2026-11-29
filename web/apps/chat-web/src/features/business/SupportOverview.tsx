import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import type { SupportMetricsResponse, SupportTargetsResponse } from '../../shared/api/contracts';
import { errorMessage } from '../auth/errors';
import * as api from './businessApi';
import { priorities } from './CaseTools';

/** "45 s", "12 min", "3 h 5 min", "2 d 4 h". */
export function formatDuration(seconds: number, t: TFunction): string {
  const total = Math.max(0, Math.round(seconds));
  if (total < 60) return t('support.duration.seconds', { count: total });
  const minutes = Math.round(total / 60);
  if (minutes < 60) return t('support.duration.minutes', { count: minutes });
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return minutes % 60 ? t('support.duration.hoursMinutes', { hours, minutes: minutes % 60 }) : t('support.duration.hours', { count: hours });
  const days = Math.floor(hours / 24);
  return hours % 24 ? t('support.duration.daysHours', { days, hours: hours % 24 }) : t('support.duration.days', { count: days });
}

/** Phase 59: "Reply due in 12 min" or "Reply overdue by 5 min" while the team has not answered yet. */
export function DueChip({ due, now = Date.now() }: { due: string | null | undefined; now?: number }) {
  const { t } = useTranslation();
  if (!due) return null;
  const seconds = (new Date(due).getTime() - now) / 1000;
  const overdue = seconds < 0;
  return (
    <span className={`cx-support-due${overdue ? ' is-overdue' : ''}`} title={new Date(due).toLocaleString()}>
      {overdue ? t('support.due.overdue', { time: formatDuration(-seconds, t) }) : t('support.due.in', { time: formatDuration(seconds, t) })}
    </span>
  );
}

/**
 * Phase 59, supervisor view: the queue now (waiting, oldest, overdue) and, for cases created in
 * the chosen period, first response, abandonment and handoffs; plus the first-response targets.
 * Shown to people who see the whole inbox; agent load stays in the agents panel beside it.
 */
export function SupportOverview({ organizationId }: { organizationId: string }) {
  const { t } = useTranslation();
  const [days, setDays] = useState(7);
  const [metrics, setMetrics] = useState<SupportMetricsResponse | null>(null);
  const [editing, setEditing] = useState<Record<keyof SupportTargetsResponse, string> | null>(null);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(async () => {
    try {
      setMetrics(await api.getSupportMetrics(organizationId, days));
    } catch {
      setMetrics(null); // Not someone who sees the whole inbox: nothing to show.
    }
  }, [organizationId, days]);

  useEffect(() => {
    void load();
    const timer = window.setInterval(() => void load(), 60_000);
    return () => window.clearInterval(timer);
  }, [load]);

  if (!metrics) return null;
  const q = metrics.queue;
  const withinTarget = metrics.responded ? Math.round((metrics.withinTarget / metrics.responded) * 100) : null;

  const saveTargets = async (event: FormEvent) => {
    event.preventDefault();
    if (!editing) return;
    setError(null);
    try {
      await api.setSupportTargets(organizationId, {
        low: Number(editing.low), normal: Number(editing.normal), high: Number(editing.high), urgent: Number(editing.urgent),
      });
      setEditing(null);
      await load();
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="cx-support-agents cx-support-overview">
      <details className="cx-support-agents-panel">
        <summary>
          {t('support.overview.summary', { waiting: q.waiting })}
          {q.overdue > 0 && <span className="cx-support-due is-overdue ms-2">{t('support.overview.overdueCount', { count: q.overdue })}</span>}
        </summary>
        <div className="cx-support-agents-list" role="region" aria-label={t('support.overview.title')}>
          <section aria-labelledby="support-overview-queue">
            <h3 id="support-overview-queue" className="h6">{t('support.overview.queueNow')}</h3>
            <dl className="cx-support-metrics">
              <div><dt>{t('support.overview.waiting')}</dt><dd>{q.waiting}</dd></div>
              <div>
                <dt>{t('support.overview.oldest')}</dt>
                <dd>{q.oldestWaitingSinceUtc ? formatDuration((Date.parse(metrics.toUtc) - Date.parse(q.oldestWaitingSinceUtc)) / 1000, t) : '–'}</dd>
              </div>
              <div><dt>{t('support.overview.overdue')}</dt><dd className={q.overdue ? 'text-danger' : undefined}>{q.overdue}</dd></div>
            </dl>
            {q.waiting > 0 && (
              <p className="cx-muted small">
                {priorities.slice().reverse().filter((p) => q.byPriority[p]).map((p) => `${t(`support.priority.${p}`)}: ${q.byPriority[p]}`).join(' · ')}
              </p>
            )}
          </section>

          <section aria-labelledby="support-overview-period">
            <div className="d-flex align-items-center justify-content-between gap-2">
              <h3 id="support-overview-period" className="h6 mb-0">{t('support.overview.period')}</h3>
              <label className="visually-hidden" htmlFor="support-overview-days">{t('support.overview.periodLabel')}</label>
              <select id="support-overview-days" className="form-select form-select-sm w-auto" value={days} onChange={(e) => setDays(Number(e.target.value))}>
                {[1, 7, 30, 90].map((d) => <option key={d} value={d}>{t('support.overview.days', { count: d })}</option>)}
              </select>
            </div>
            <dl className="cx-support-metrics">
              <div><dt>{t('support.overview.cases')}</dt><dd>{metrics.cases}</dd></div>
              <div>
                <dt>{t('support.overview.medianFirstResponse')}</dt>
                <dd>{metrics.medianFirstResponseSeconds === null ? '–' : formatDuration(metrics.medianFirstResponseSeconds, t)}</dd>
              </div>
              <div><dt>{t('support.overview.withinTarget')}</dt><dd>{withinTarget === null ? '–' : `${withinTarget}%`}</dd></div>
              <div><dt>{t('support.overview.abandoned')}</dt><dd>{metrics.abandoned}</dd></div>
              <div><dt>{t('support.overview.handoffs')}</dt><dd>{metrics.handoffs}</dd></div>
            </dl>
            <p className="cx-muted small">{t('support.overview.definitions')}</p>
          </section>

          <section aria-labelledby="support-overview-targets">
            <h3 id="support-overview-targets" className="h6">{t('support.overview.targets')}</h3>
            {error !== null && <p className="text-danger small mb-2">{errorMessage(error, t)}</p>}
            {editing ? (
              <form className="cx-support-targets" onSubmit={(e) => void saveTargets(e)}>
                {(['urgent', 'high', 'normal', 'low'] as const).map((p) => (
                  <label key={p}>
                    <span>{t(`support.priority.${p}`)}</span>
                    <input className="form-control form-control-sm" type="number" min={1} max={10080} value={editing[p]}
                      aria-label={t('support.overview.targetFor', { priority: t(`support.priority.${p}`) })}
                      onChange={(e) => setEditing({ ...editing, [p]: e.target.value })} />
                  </label>
                ))}
                <p className="form-text mb-1">{t('support.overview.targetsHint')}</p>
                <div className="d-flex gap-2">
                  <button type="submit" className="btn btn-sm btn-primary">{t('support.overview.saveTargets')}</button>
                  <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setEditing(null)}>{t('support.cancel')}</button>
                </div>
              </form>
            ) : (
              <p className="small mb-0">
                {(['urgent', 'high', 'normal', 'low'] as const).map((p) => `${t(`support.priority.${p}`)} ${formatDuration(metrics.targets[p] * 60, t)}`).join(' · ')}
                {' '}
                <button type="button" className="btn btn-link btn-sm p-0 align-baseline"
                  onClick={() => setEditing({ low: String(metrics.targets.low), normal: String(metrics.targets.normal), high: String(metrics.targets.high), urgent: String(metrics.targets.urgent) })}>
                  {t('support.overview.editTargets')}
                </button>
              </p>
            )}
          </section>
        </div>
      </details>
    </div>
  );
}
