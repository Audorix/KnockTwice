import { useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { DriveSettingsResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from '../drives/drivesApi';

/** Phase 81: the app registration that lets members link OneDrive and SharePoint documents. */
export function OrganizationDriveSection({ organizationId }: { organizationId: string }) {
  const { t } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [settings, setSettings] = useState<DriveSettingsResponse | null>(null);
  const [tenantId, setTenantId] = useState('');
  const [clientId, setClientId] = useState('');
  const [clientSecret, setClientSecret] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);

  const show = (value: DriveSettingsResponse) => {
    setSettings(value);
    setTenantId(value.tenantId ?? '');
    setClientId(value.clientId ?? '');
    setClientSecret('');
  };
  useEffect(() => {
    let current = true;
    api.getSettings(organizationId).then((value) => current && show(value), (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [organizationId]);

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    setSaved(false);
    try {
      await action();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };
  const save = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      show(await api.saveSettings(organizationId, { tenantId: tenantId.trim(), clientId: clientId.trim(), ...(clientSecret ? { clientSecret } : {}) }));
      setSaved(true);
    });
  };
  const remove = async () => {
    if (!(await confirm({ title: t('drives.settings.removeTitle'), text: t('drives.settings.removeText'), confirmLabel: t('drives.settings.remove') }))) return;
    await run(async () => {
      await api.removeSettings(organizationId);
      show(await api.getSettings(organizationId));
    });
  };

  // A secret belongs to one app: another tenant or app needs its own.
  const changed = settings?.configured === true && (tenantId.trim().toLowerCase() !== settings.tenantId || clientId.trim().toLowerCase() !== settings.clientId);
  const secretNeeded = !settings?.configured || changed;
  return (
    <section className="cx-card" aria-labelledby="org-drive-title">
      <h2 id="org-drive-title" className="cx-card-title">{t('drives.settings.title')}</h2>
      <p className="cx-muted">{t('drives.settings.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {saved && <FormAlert tone="success">{t('drives.settings.saved')}</FormAlert>}
      {settings && (
        <form onSubmit={save}>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-drive-redirect">{t('drives.settings.redirectUri')}</label>
            <input id="org-drive-redirect" className="form-control" readOnly value={settings.redirectUri} onFocus={(e) => e.currentTarget.select()} />
            <div className="form-text">{t('drives.settings.redirectHint')}</div>
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-drive-tenant">{t('drives.settings.tenant')}</label>
            <input id="org-drive-tenant" className="form-control" required maxLength={253} placeholder="contoso.onmicrosoft.com" value={tenantId} onChange={(e) => setTenantId(e.target.value)} />
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-drive-client">{t('drives.settings.client')}</label>
            <input id="org-drive-client" className="form-control" required maxLength={64} value={clientId} onChange={(e) => setClientId(e.target.value)} />
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-drive-secret">{t(secretNeeded ? 'drives.settings.secret' : 'drives.settings.replaceSecret')}</label>
            <input id="org-drive-secret" className="form-control" type="password" autoComplete="new-password" maxLength={1024} required={secretNeeded} value={clientSecret} onChange={(e) => setClientSecret(e.target.value)} />
            {changed && <div className="form-text">{t('drives.settings.changedHint')}</div>}
          </div>
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className="btn btn-primary" disabled={busy || !tenantId.trim() || !clientId.trim() || (secretNeeded && !clientSecret)}>
              {busy ? t('auth.working') : t('drives.settings.save')}
            </button>
            {settings.configured && <button type="button" className="btn btn-outline-danger" disabled={busy} onClick={() => void remove()}>{t('drives.settings.remove')}</button>}
          </div>
        </form>
      )}
      {dialog}
    </section>
  );
}
