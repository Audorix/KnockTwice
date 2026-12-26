import { useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { DriveProvider, FileMoveResponse, FileStoreResponse } from '../../shared/api/contracts';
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
  const [move, setMove] = useState<FileMoveResponse | null>(null);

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

  // Phase 84: what could move now, after every change of the storage, and how a running move is doing.
  const running = move?.latest?.state === 'running';
  useEffect(() => {
    let current = true;
    const load = () => api.getFileMove(organizationId).then((next) => current && setMove(next), () => undefined);
    void load();
    const timer = running ? setInterval(() => void load(), 4000) : undefined;
    return () => {
      current = false;
      clearInterval(timer);
    };
  }, [organizationId, running, stores]);
  useEffect(() => {
    // Only the numbers: what is being typed below stays.
    if (move?.latest?.finishedAtUtc) api.listFileStores(organizationId).then(setStores, () => undefined);
  }, [organizationId, move?.latest?.finishedAtUtc]);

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

  const size = (bytes: number) => formatBytes(bytes, i18n.language);
  const place = (name: string | null) => name ?? t('fileStore.move.installation');
  const startMove = async () => {
    if (!move || !(await confirm({
      title: t('fileStore.move.confirmTitle', { count: move.files, target: place(move.target) }), text: t('fileStore.move.confirmText'), confirmLabel: t('fileStore.move.start'), tone: 'primary',
    }))) return;
    await run(async () => setMove(await api.startFileMove(organizationId)));
  };
  const stopMove = () => run(async () => {
    await api.stopFileMove(organizationId);
    setMove(await api.getFileMove(organizationId));
  });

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
      {move && (running || move.files > 0 || move.tooLarge > 0 || move.latest) && (
        <div className="border rounded p-3 mb-3" role="group" aria-labelledby="org-files-move">
          <h3 id="org-files-move" className="h6">{t('fileStore.move.title')}</h3>
          {running && move.latest ? (
            <>
              <p className="mb-2" role="status">
                {t('fileStore.move.progress', { moved: move.latest.movedFiles, total: move.latest.files, size: size(move.latest.movedBytes), totalSize: size(move.latest.bytes) })}
              </p>
              <progress className="w-100" aria-labelledby="org-files-move" max={Math.max(1, move.latest.files)} value={Math.min(move.latest.files, move.latest.movedFiles + move.latest.skipped)} />
              {move.latest.error && <p className="cx-muted small mb-2">{t('fileStore.move.waiting')} {t(`errors.${move.latest.error}`)}</p>}
              <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => void stopMove()}>{t('fileStore.move.stop')}</button>
            </>
          ) : (
            <>
              {move.latest && (
                <p>
                  {t(`fileStore.move.${move.latest.state}`, { count: move.latest.movedFiles })}
                  {move.latest.state === 'failed' && move.latest.error && ` ${t(`errors.${move.latest.error}`)}`}
                  {move.latest.skipped > 0 && ` ${t('fileStore.move.skipped', { count: move.latest.skipped })}`}
                </p>
              )}
              {move.files > 0 && (
                <>
                  <p>{t('fileStore.move.plan', { count: move.files, size: size(move.bytes), target: place(move.target) })}</p>
                  {move.target && <p className="cx-muted small">{t('fileStore.move.space')}</p>}
                  {move.limits.map((limit) => <FormAlert key={limit} tone="info">{t(`fileStore.move.limits.${limit}`)}</FormAlert>)}
                </>
              )}
              {move.tooLarge > 0 && <p>{t('fileStore.move.tooLarge', { count: move.tooLarge })}</p>}
              {move.files > 0 && <button type="button" className="btn btn-outline-primary" disabled={busy} onClick={() => void startMove()}>{t('fileStore.move.start')}</button>}
            </>
          )}
        </div>
      )}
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
