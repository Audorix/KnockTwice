import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { NavIcon } from '../../shared/components/NavIcon';
import { formatBytes } from '../attachments/Attachments';
import * as api from './adminApi';

/** Phase 87: when backups were last reported, and whether one was restored and checked. */
export function RecoveryPanel() {
  const { t, i18n } = useTranslation();
  const [data, setData] = useState<api.RecoveryStatus | null>(null);
  useEffect(() => {
    let current = true;
    api.getRecovery().then((value) => current && setData(value), () => undefined);
    return () => {
      current = false;
    };
  }, []);
  if (!data) return null;

  const when = (at: string) => new Date(at).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' });
  const check = data.lastRestoreCheck;
  const problem = [data.database, data.files].some((b) => b.state === 'failed' || b.state === 'overdue');
  const backup = (part: 'database' | 'files') => {
    const status = data[part];
    return (
      <>
        <dt>{t(`admin.recovery.${part}`)}</dt>
        <dd>
          <span className="cx-admin-state">
            <span className={`cx-dot ${status.state === 'good' ? 'cx-dot-ok' : status.state === 'unknown' ? 'cx-dot-off' : 'cx-dot-warn'}`} aria-hidden="true" />
            {t(`admin.recovery.states.${status.state}`)}
          </span>
          {status.lastGoodAtUtc && <span className="cx-muted d-block">{t('admin.recovery.lastGood', { when: when(status.lastGoodAtUtc) })}</span>}
          {status.state === 'failed' && status.note && <span className="cx-muted d-block">{status.note}</span>}
        </dd>
      </>
    );
  };

  return (
    <section className="cx-card cx-admin-panel mt-3" aria-labelledby="admin-recovery-title">
      <h3 id="admin-recovery-title">{t('admin.recovery.title')}</h3>
      <p className="cx-muted">{t('admin.recovery.subtitle')}</p>
      <dl className="cx-admin-details cx-admin-recovery">
        {backup('database')}
        {backup('files')}
        <dt>{t('admin.recovery.restore')}</dt>
        <dd>
          <span className="cx-admin-state">
            <span className={`cx-dot ${!check ? 'cx-dot-off' : check.succeeded ? 'cx-dot-ok' : 'cx-dot-warn'}`} aria-hidden="true" />
            {check ? t(check.succeeded ? 'admin.recovery.restoreGood' : 'admin.recovery.restoreBad', { when: when(check.checkedAtUtc) }) : t('admin.recovery.states.unknown')}
          </span>
          {check && (
            <span className="cx-muted d-block">
              {t('admin.recovery.contents', { messages: check.messages.toLocaleString(i18n.language), files: check.files.toLocaleString(i18n.language), size: formatBytes(check.fileBytes, i18n.language) })}
              {check.dataUntilUtc && ` ${t('admin.recovery.dataUntil', { when: when(check.dataUntilUtc) })}`}
              {check.filesElsewhere > 0 && ` ${t('admin.recovery.elsewhere', { count: check.filesElsewhere })}`}
            </span>
          )}
          {check && check.problems.length > 0 && (
            <ul className="mb-0 ps-3">
              {check.problems.map((p) => <li key={p.code}>{t(`admin.recovery.problems.${p.code}`)}: {p.count.toLocaleString(i18n.language)}</li>)}
            </ul>
          )}
        </dd>
      </dl>
      {problem && (
        <div className="cx-admin-warning" role="note">
          <NavIcon name="alert" size={22} />
          <span>
            <strong className="d-block">{t('admin.recovery.warningTitle')}</strong>
            {t('admin.recovery.warningText', { hours: Math.round(data.maxAgeHours) })}
          </span>
        </div>
      )}
    </section>
  );
}
