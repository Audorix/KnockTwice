import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { DriveItemResponse, DriveStatusResponse } from '../../shared/api/contracts';
import { ApiError } from '../../shared/api/httpClient';
import { trapTab } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import * as api from './drivesApi';
import { documentKind } from './LinkedDocuments';

export interface ChosenDocument {
  driveId: string;
  itemId: string;
  name: string;
}

export const maxDocuments = 10;

/** One step of the way to a folder: the start, a site, a library or a folder. */
type Place = { kind: 'mine' } | { kind: 'sites' } | { kind: 'site' | 'library' | 'folder'; id: string; driveId: string | null; name: string };

const same = (a: ChosenDocument, b: ChosenDocument) => a.driveId === b.driveId && a.itemId === b.itemId;

/** Phase 81: connect your Microsoft account once, then choose files from OneDrive and SharePoint to link. */
export function DriveDialog({ organizationId, chosen, onClose, onChoose }: {
  organizationId: string;
  chosen: readonly ChosenDocument[];
  onClose: () => void;
  onChoose: (documents: ChosenDocument[]) => void;
}) {
  const { t, i18n } = useTranslation();
  const [status, setStatus] = useState<DriveStatusResponse | null>(null);
  const [path, setPath] = useState<Place[]>([{ kind: 'mine' }]);
  const [text, setText] = useState('');
  const [query, setQuery] = useState('');
  const [items, setItems] = useState<DriveItemResponse[]>([]);
  const [next, setNext] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [picked, setPicked] = useState<ChosenDocument[]>([...chosen]);
  const dialog = useRef<HTMLDivElement>(null);
  const request = useRef(0);
  useEffect(() => dialog.current?.focus(), []);

  const loadStatus = useCallback(() => api.getStatus(organizationId).then((s) => { setStatus(s); setError(null); }, setError), [organizationId]);
  useEffect(() => { void loadStatus(); }, [loadStatus]);
  const connected = status?.connected ?? false;
  useEffect(() => {
    if (connected) return;
    // Told by the sign-in window; coming back to this one checks too.
    const stop = api.onConnected(() => void loadStatus());
    const check = () => void loadStatus();
    window.addEventListener('focus', check);
    return () => {
      stop();
      window.removeEventListener('focus', check);
    };
  }, [connected, loadStatus]);

  const place = path[path.length - 1]!;
  const load = useCallback(async (cursor: string | null) => {
    const mine = ++request.current;
    if (!cursor) {
      setItems([]);
      setNext(null);
    }
    setError(null);
    if (place.kind === 'sites' && !query) {
      setLoading(false);
      return;
    }
    setLoading(true);
    try {
      const page = place.kind === 'sites'
        ? await api.searchSites(organizationId, query, cursor)
        : place.kind === 'site'
          ? await api.listLibraries(organizationId, place.id, cursor)
          : await api.listItems(organizationId, {
              driveId: place.kind === 'mine' ? null : place.driveId,
              itemId: place.kind === 'folder' ? place.id : null,
              ...(query ? { query } : {}),
            }, cursor);
      // A slower answer for a place already left is dropped.
      if (mine !== request.current) return;
      setItems((current) => (cursor ? [...current, ...page.items] : page.items));
      setNext(page.nextCursor);
    } catch (err) {
      if (mine !== request.current) return;
      setError(err);
      if (err instanceof ApiError && err.code === 'drive_not_connected') setStatus((s) => (s ? { ...s, connected: false } : s));
    } finally {
      if (mine === request.current) setLoading(false);
    }
  }, [organizationId, place, query]);
  useEffect(() => {
    if (connected) void load(null);
  }, [connected, load]);

  const go = (to: Place[]) => {
    setPath(to);
    setText('');
    setQuery('');
    // The pressed folder is gone: keep the focus inside, so Escape still works.
    dialog.current?.focus();
  };
  const search = (event: FormEvent) => {
    event.preventDefault();
    setQuery(text.trim());
  };
  const toggle = (document: ChosenDocument) =>
    setPicked((current) => (current.some((d) => same(d, document)) ? current.filter((d) => !same(d, document)) : [...current, document]));
  const disconnect = async () => {
    setError(null);
    try {
      await api.disconnect(organizationId);
      await loadStatus();
    } catch (err) {
      setError(err);
    }
  };

  const label = (p: Place) => (p.kind === 'mine' ? t('drives.mine') : p.kind === 'sites' ? t('drives.sites') : p.name);
  const root = path[0]!.kind;
  const searchLabel = t(place.kind === 'sites' ? 'drives.searchSites' : 'drives.searchFiles');

  return (
    <div className="cx-modal-backdrop" role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="cx-modal" role="dialog" aria-modal="true" aria-labelledby="drive-title" tabIndex={-1} ref={dialog}
        onKeyDown={(e) => (e.key === 'Escape' ? onClose() : trapTab(e))}>
        <div className="d-flex justify-content-between align-items-center mb-2">
          <h3 id="drive-title" className="h5 mb-0">{t('drives.title')}</h3>
          <button type="button" className="btn-close" aria-label={t('drives.close')} onClick={onClose} />
        </div>
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        {status && !status.available && <p className="cx-muted mb-0">{t('errors.drive_not_configured')}</p>}
        {status?.available && !connected && (
          <>
            <p>{t(status.account ? 'drives.reconnectHint' : 'drives.connectHint')}</p>
            <a className="btn btn-primary" href={api.connectUrl(organizationId)} target="_blank" rel="noopener">{t('drives.connect')}</a>
          </>
        )}
        {status?.available && connected && (
          <>
            <p className="cx-meta">{t('drives.visible')}</p>
            <div className="btn-group w-100 mb-2" role="group" aria-label={t('drives.where')}>
              {(['mine', 'sites'] as const).map((kind) => (
                <button key={kind} type="button" className={`btn btn-sm btn-outline-primary${root === kind ? ' active' : ''}`} aria-pressed={root === kind} onClick={() => go([{ kind }])}>
                  {t(`drives.${kind}`)}
                </button>
              ))}
            </div>
            {path.length > 1 && (
              <nav aria-label={t('drives.path')} className="mb-2">
                <ol className="breadcrumb mb-0">
                  {path.map((p, i) => (
                    <li key={i} className={`breadcrumb-item${i === path.length - 1 ? ' active' : ''}`} {...(i === path.length - 1 ? { 'aria-current': 'page' as const } : {})}>
                      {i === path.length - 1 ? label(p) : <button type="button" className="btn btn-sm btn-link p-0 align-baseline" onClick={() => go(path.slice(0, i + 1))}>{label(p)}</button>}
                    </li>
                  ))}
                </ol>
              </nav>
            )}
            {place.kind !== 'site' && (
              <form className="input-group mb-2" role="search" onSubmit={search}>
                <input type="search" className="form-control" maxLength={200} aria-label={searchLabel} placeholder={searchLabel} value={text}
                  onChange={(e) => {
                    setText(e.target.value);
                    if (!e.target.value) setQuery('');
                  }} />
                <button type="submit" className="btn btn-outline-secondary" disabled={!text.trim()}>{t('drives.search')}</button>
              </form>
            )}
            <ul className="cx-drive-list list-unstyled" aria-busy={loading}>
              {items.map((item) => {
                const id = `drive-${item.driveId ?? ''}-${item.id}`;
                if (item.kind !== 'file') {
                  return (
                    <li key={id}>
                      <button type="button" className="cx-drive-row" onClick={() => go([...path, { kind: item.kind as 'site' | 'library' | 'folder', id: item.id, driveId: item.driveId, name: item.name }])}>
                        <NavIcon name={item.kind === 'site' ? 'globe' : 'folder'} size={18} />
                        <span className="cx-attachment-name">{item.name}</span>
                        <NavIcon name="chevron-right" size={16} />
                      </button>
                    </li>
                  );
                }
                if (!item.driveId) return null;
                const document = { driveId: item.driveId, itemId: item.id, name: item.name };
                const checked = picked.some((d) => same(d, document));
                return (
                  <li key={id}>
                    <label className="cx-drive-row">
                      <input type="checkbox" className="form-check-input m-0" checked={checked} disabled={!checked && picked.length >= maxDocuments} onChange={() => toggle(document)} />
                      <span className="cx-attachment-text">
                        <span className="cx-attachment-name">{item.name}</span>
                        <span className="cx-meta">
                          {[documentKind(item.name), item.modifiedAtUtc && new Date(item.modifiedAtUtc).toLocaleDateString(i18n.language)].filter(Boolean).join(' · ')}
                        </span>
                      </span>
                    </label>
                  </li>
                );
              })}
            </ul>
            <p className="cx-muted" role="status">
              {loading ? t('auth.working') : place.kind === 'sites' && !query ? t('drives.sitesHint') : items.length === 0 && error === null ? t('drives.empty') : ''}
            </p>
            {next && !loading && <button type="button" className="btn btn-sm btn-link" onClick={() => void load(next)}>{t('drives.more')}</button>}
            <div className="d-flex flex-wrap gap-2 align-items-center mt-2">
              <button type="button" className="btn btn-primary" disabled={picked.length === 0 && chosen.length === 0} onClick={() => onChoose(picked)}>{picked.length === 0 ? t('drives.useNone') : t('drives.use', { count: picked.length })}</button>
              <span className="cx-meta">{t('drives.limit', { count: maxDocuments })}</span>
            </div>
            <p className="cx-meta mt-3 mb-0">
              {t('drives.account', { account: status.account ?? '' })}{' '}
              <button type="button" className="btn btn-sm btn-link p-0 align-baseline" onClick={() => void disconnect()}>{t('drives.disconnect')}</button>
            </p>
          </>
        )}
      </div>
    </div>
  );
}
