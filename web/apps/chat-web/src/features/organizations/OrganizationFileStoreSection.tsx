import { useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { DriveProvider, FileStoreResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { formatBytes } from '../attachments/Attachments';
import { errorMessage } from '../auth/errors';
import * as api from '../drives/drivesApi';

/** Phase 83: keeps new documents in the company's own SharePoint library or Google shared drive. */
export function OrganizationFileStoreSection({ organizationId }: { organizationId: string }) {
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [stores, setStores] = useState<FileStoreResponse[] | null>(null);
  const [provider, setProvider] = useState<DriveProvider>('microsoft');
  const [address, setAddress] = useState('');
  const [tenantId, setTenantId] = useState('');
  const [clientId, setClientId] = useState('');
  const [credential, setCredential] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);

  const fill = (store: FileStoreResponse | undefined) => {
    setAddress(store?.address ?? '');
    setTenantId(store?.tenantId ?? '');
    setClientId(store?.provider === 'microsoft' ? store.clientId : '');
    setCredential('');
  };
  const show = (all: FileStoreResponse[]) => {
    setStores(all);
    const active = all.find((s) => s.active);
    if (active) setProvider(active.provider);
    fill(active);
  };
  useEffect(() => {
    let current = true;
    api.listFileStores(organizationId).then((all) => current && show(all), (reason) => current && setError(reason));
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
  const microsoft = provider === 'microsoft';
  const save = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      show(await api.setFileStore(organizationId, {
        provider, address: address.trim(), ...(microsoft ? { tenantId: tenantId.trim(), clientId: clientId.trim() } : {}), ...(credential ? { credential } : {}),
      }));
      setSaved(true);
    });
  };
  const stop = async (store: FileStoreResponse) => {
    if (!(await confirm({ title: t('fileStore.stopTitle', { name: store.name }), text: t('fileStore.stopText'), confirmLabel: t('fileStore.stop') }))) return;
    await run(async () => {
      await api.stopFileStore(organizationId, store.id);
      show(await api.listFileStores(organizationId));
    });
  };

  // The saved credential works for the same app only.
  const known = stores?.some((s) => s.provider === provider
    && (!microsoft || (s.tenantId === tenantId.trim().toLowerCase() && s.clientId === clientId.trim().toLowerCase()))) ?? false;
  return (
    <section className="cx-card" aria-labelledby="org-files-title">
      <h2 id="org-files-title" className="cx-card-title">{t('fileStore.title')}</h2>
      <p className="cx-muted">{t('fileStore.hint')}</p>
      <p className="cx-muted">{t('fileStore.accessHint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {saved && <FormAlert tone="success">{t('fileStore.saved')}</FormAlert>}
      {stores && stores.length > 0 && (
        <ul className="list-unstyled">
          {stores.map((store) => (
            <li key={store.id} className="d-flex flex-wrap align-items-center gap-2 mb-2">
              <div className="flex-grow-1 text-break">
                <strong>{store.name}</strong> <span className="cx-muted">({t(`drives.${store.provider}.name`)})</span>
                <div className="cx-muted small">
                  {t(store.active ? 'fileStore.active' : 'fileStore.earlier')} · {t('fileStore.files', { count: store.files, size: formatBytes(store.bytes, i18n.language) })}
                </div>
              </div>
              {(store.active || store.files === 0) && (
                <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} aria-label={t('fileStore.stopNamed', { name: store.name })} onClick={() => void stop(store)}>
                  {t('fileStore.stop')}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {stores?.every((s) => !s.active) && <p>{t('fileStore.none')}</p>}
      {stores && (
        <form onSubmit={save}>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-files-provider">{t('fileStore.provider')}</label>
            <select id="org-files-provider" className="form-select" value={provider} onChange={(e) => {
              const next = e.target.value as DriveProvider;
              setProvider(next);
              fill(stores.find((s) => s.provider === next));
            }}>
              <option value="microsoft">{t('fileStore.microsoft.option')}</option>
              <option value="google">{t('fileStore.google.option')}</option>
            </select>
            <div className="form-text">{t(`fileStore.${provider}.setup`)}</div>
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-files-address">{t(`fileStore.${provider}.address`)}</label>
            <input id="org-files-address" className="form-control" type="url" required maxLength={1000} value={address} onChange={(e) => setAddress(e.target.value)}
              placeholder={microsoft ? 'https://contoso.sharepoint.com/sites/Team/Chat' : 'https://drive.google.com/drive/folders/0A…'} />
            <div className="form-text">{t('fileStore.addressHint')}</div>
          </div>
          {microsoft && (
            <>
              <div className="mb-3">
                <label className="form-label" htmlFor="org-files-tenant">{t('drives.microsoft.settings.tenant')}</label>
                <input id="org-files-tenant" className="form-control" required maxLength={253} value={tenantId} onChange={(e) => setTenantId(e.target.value)} />
              </div>
              <div className="mb-3">
                <label className="form-label" htmlFor="org-files-client">{t('drives.microsoft.settings.client')}</label>
                <input id="org-files-client" className="form-control" required maxLength={200} value={clientId} onChange={(e) => setClientId(e.target.value)} />
              </div>
            </>
          )}
          <div className="mb-3">
            <label className="form-label" htmlFor="org-files-credential">{t(`fileStore.${provider}.credential`)}</label>
            {microsoft
              ? <input id="org-files-credential" className="form-control" type="password" autoComplete="new-password" maxLength={1024} required={!known} value={credential} onChange={(e) => setCredential(e.target.value)} />
              : <textarea id="org-files-credential" className="form-control font-monospace" rows={4} autoComplete="off" spellCheck={false} maxLength={8192} required={!known} value={credential} onChange={(e) => setCredential(e.target.value)} />}
            {known && <div className="form-text">{t('fileStore.keepCredential')}</div>}
          </div>
          <button type="submit" className="btn btn-primary" disabled={busy || !address.trim() || (microsoft && (!tenantId.trim() || !clientId.trim())) || (!known && !credential)}>
            {busy ? t('fileStore.checking') : t('fileStore.save')}
          </button>
        </form>
      )}
      {dialog}
    </section>
  );
}
