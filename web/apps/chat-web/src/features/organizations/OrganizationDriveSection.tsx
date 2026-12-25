import { useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { DriveProvider, DriveSettingsResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from '../drives/drivesApi';

/** Phases 81 and 82: the app registration that lets members link documents from the company's Microsoft or Google drive. */
export function OrganizationDriveSection({ organizationId, provider }: { organizationId: string; provider: DriveProvider }) {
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
    api.getSettings(organizationId, provider).then((value) => current && show(value), (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [organizationId, provider]);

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
      show(await api.saveSettings(organizationId, provider, { tenantId: tenantId.trim(), clientId: clientId.trim(), ...(clientSecret ? { clientSecret } : {}) }));
      setSaved(true);
    });
  };
  const remove = async () => {
    if (!(await confirm({ title: t(`drives.${provider}.settings.removeTitle`), text: t(`drives.${provider}.settings.removeText`), confirmLabel: t('drives.settings.remove') }))) return;
    await run(async () => {
      await api.removeSettings(organizationId, provider);
      show(await api.getSettings(organizationId, provider));
    });
  };

  // A secret belongs to one app: another tenant or app needs its own.
  const changed = settings?.configured === true && (tenantId.trim().toLowerCase() !== settings.tenantId || clientId.trim().toLowerCase() !== settings.clientId);
  const secretNeeded = !settings?.configured || changed;
  return (
    <section className="cx-card" aria-labelledby={`org-drive-title-${provider}`}>
      <h2 id={`org-drive-title-${provider}`} className="cx-card-title">{t(`drives.${provider}.settings.title`)}</h2>
      <p className="cx-muted">{t(`drives.${provider}.settings.hint`)}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {saved && <FormAlert tone="success">{t(`drives.${provider}.settings.saved`)}</FormAlert>}
      {settings && (
        <form onSubmit={save}>
          <div className="mb-3">
            <label className="form-label" htmlFor={`org-drive-redirect-${provider}`}>{t('drives.settings.redirectUri')}</label>
            <input id={`org-drive-redirect-${provider}`} className="form-control" readOnly value={settings.redirectUri} onFocus={(e) => e.currentTarget.select()} />
            <div className="form-text">{t(`drives.${provider}.settings.redirectHint`)}</div>
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor={`org-drive-tenant-${provider}`}>{t(`drives.${provider}.settings.tenant`)}</label>
            <input id={`org-drive-tenant-${provider}`} className="form-control" required maxLength={253} placeholder={provider === 'google' ? 'example.com' : 'contoso.onmicrosoft.com'} value={tenantId} onChange={(e) => setTenantId(e.target.value)} />
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor={`org-drive-client-${provider}`}>{t(`drives.${provider}.settings.client`)}</label>
            <input id={`org-drive-client-${provider}`} className="form-control" required maxLength={200} value={clientId} onChange={(e) => setClientId(e.target.value)} />
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor={`org-drive-secret-${provider}`}>{t(secretNeeded ? 'drives.settings.secret' : 'drives.settings.replaceSecret')}</label>
            <input id={`org-drive-secret-${provider}`} className="form-control" type="password" autoComplete="new-password" maxLength={1024} required={secretNeeded} value={clientSecret} onChange={(e) => setClientSecret(e.target.value)} />
            {changed && <div className="form-text">{t(`drives.${provider}.settings.changedHint`)}</div>}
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
