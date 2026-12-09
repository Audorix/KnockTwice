import { useEffect, useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { SavedSearchRequest, SavedSearchResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import { createSavedSearch, deleteSavedSearch, listSavedSearches, updateSavedSearch } from './searchApi';

/** The same comparison as the server: case and extra spaces do not matter. */
const sameName = (a: string, b: string) => a.trim().replace(/\s+/g, ' ').toLowerCase() === b.trim().replace(/\s+/g, ' ').toLowerCase();

/** Whether a saved search holds exactly the current words and filters. */
const matches = (saved: SavedSearchResponse, current: SavedSearchRequest) =>
  saved.query === current.query.trim().replace(/\s+/g, ' ') &&
  saved.conversationId === current.conversationId &&
  saved.senderId === current.senderId &&
  saved.fromDate === current.fromDate &&
  saved.toDate === current.toDate &&
  saved.scope === current.scope &&
  saved.order === current.order;

/**
 * Phase 70: saved search filters on the Search page. Each saved search is a chip that runs it
 * again (words, filters, tab and order); "Save search" keeps the current one under a name. Saving
 * under a name already in use replaces that search, after saying so.
 */
export function SavedSearches({
  current,
  onApply,
}: {
  /** The search on screen, or null before there is one to save. */
  current: SavedSearchRequest | null;
  onApply: (search: SavedSearchResponse) => void;
}) {
  const { t } = useTranslation();
  const inputId = useId();
  const [saved, setSaved] = useState<SavedSearchResponse[]>([]);
  const [naming, setNaming] = useState(false);
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [confirm, confirmDialog] = useConfirm();

  useEffect(() => {
    listSavedSearches().then(setSaved, () => undefined);
  }, []);

  // The form belongs to the search it was opened for.
  useEffect(() => {
    if (!current) setNaming(false);
  }, [current]);

  const replacing = naming ? saved.find((s) => sameName(s.name, name)) : undefined;
  const active = current ? saved.find((s) => matches(s, current)) : undefined;

  const save = async (event: FormEvent) => {
    event.preventDefault();
    if (!current || !name.trim()) return;
    setBusy(true);
    setError(null);
    try {
      const request = { ...current, name: name.trim() };
      const result = replacing ? await updateSavedSearch(replacing.id, request) : await createSavedSearch(request);
      setSaved((list) => [...list.filter((s) => s.id !== result.id), result].sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base' })));
      setNaming(false);
      setNotice(t(replacing ? 'savedSearches.replaced' : 'savedSearches.saved', { name: result.name }));
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  const remove = async (search: SavedSearchResponse) => {
    const ok = await confirm({
      title: t('savedSearches.removeTitle'),
      text: t('savedSearches.removeText', { name: search.name }),
      confirmLabel: t('savedSearches.remove'),
      tone: 'danger',
    });
    if (!ok) return;
    setError(null);
    try {
      await deleteSavedSearch(search.id);
      setSaved((list) => list.filter((s) => s.id !== search.id));
      setNotice(t('savedSearches.removed', { name: search.name }));
    } catch (err) {
      setError(err);
    }
  };

  if (saved.length === 0 && !current) return null;

  return (
    <div className="cx-saved-searches">
      <div className="cx-saved-searches-row" role="group" aria-label={t('savedSearches.label')}>
        <span className="cx-saved-searches-title">
          <NavIcon name="bookmark" size={16} />
          {t('savedSearches.label')}
        </span>
        {saved.length === 0 && <span className="cx-muted">{t('savedSearches.none')}</span>}
        {saved.map((search) => (
          <span key={search.id} className={`cx-filter-chip cx-saved-search${active?.id === search.id ? ' is-active' : ''}`}>
            <button
              type="button"
              className="cx-saved-search-run"
              aria-pressed={active?.id === search.id}
              title={t('savedSearches.runTitle', { query: search.query })}
              onClick={() => {
                setNotice(null);
                onApply(search);
              }}
            >
              {search.name}
            </button>
            <button type="button" onClick={() => void remove(search)} title={t('savedSearches.removeNamed', { name: search.name })}>
              <NavIcon name="close" size={14} />
              <span className="visually-hidden">{t('savedSearches.removeNamed', { name: search.name })}</span>
            </button>
          </span>
        ))}
        {current && !naming && !active && (
          <button
            type="button"
            className="btn btn-link btn-sm cx-saved-search-add"
            onClick={() => {
              setNotice(null);
              setError(null);
              setName(current.query.trim().slice(0, 60));
              setNaming(true);
            }}
          >
            <NavIcon name="plus" size={16} /> {t('savedSearches.save')}
          </button>
        )}
      </div>
      {naming && current && (
        <form className="cx-saved-search-form" onSubmit={(e) => void save(e)}>
          <label htmlFor={inputId} className="form-label mb-0">
            {t('savedSearches.name')}
          </label>
          <input
            id={inputId}
            className="form-control form-control-sm"
            maxLength={60}
            autoFocus
            value={name}
            onChange={(e) => setName(e.target.value)}
            onKeyDown={(e) => e.key === 'Escape' && setNaming(false)}
          />
          <button type="submit" className="btn btn-primary btn-sm" disabled={busy || !name.trim()}>
            {t(replacing ? 'savedSearches.replace' : 'savedSearches.saveAction')}
          </button>
          <button type="button" className="btn btn-outline-secondary btn-sm" onClick={() => setNaming(false)}>
            {t('savedSearches.cancel')}
          </button>
          {replacing && <span className="cx-meta w-100">{t('savedSearches.replaceHint', { name: replacing.name })}</span>}
        </form>
      )}
      {notice && (
        <p className="cx-meta mb-0" role="status">
          {notice}
        </p>
      )}
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {confirmDialog}
    </div>
  );
}
