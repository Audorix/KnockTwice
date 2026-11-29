import { useEffect, useId, useMemo, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { SavedReplyResponse, SupportPriority } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';
import * as api from './businessApi';

export const priorities: SupportPriority[] = ['low', 'normal', 'high', 'urgent'];

/** Phase 58: how urgent a case is. */
export function PrioritySelect({ value, onChange }: { value: SupportPriority; onChange: (priority: SupportPriority) => void }) {
  const { t } = useTranslation();
  return (
    <label className={`cx-support-priority is-${value}`}>
      <span className="visually-hidden">{t('support.priority.label')}</span>
      <select className="form-select" value={value} onChange={(e) => onChange(e.target.value as SupportPriority)}>
        {priorities.map((p) => <option key={p} value={p}>{t(`support.priority.${p}`)}</option>)}
      </select>
    </label>
  );
}

/** A small marker for cases above normal priority (inbox rows). */
export function PriorityChip({ priority }: { priority: SupportPriority | undefined }) {
  const { t } = useTranslation();
  if (priority !== 'high' && priority !== 'urgent') return null;
  return <span className={`cx-support-priority-chip is-${priority}`}>{t(`support.priority.${priority}`)}</span>;
}

/**
 * Phase 58: the case's tags. Existing tags are suggested; Enter or the button adds one, × removes it.
 * Tags are stored in lower case; the server checks length and count.
 */
export function CaseTags({ organizationId, tags, onChange }: { organizationId: string; tags: string[]; onChange: (tags: string[]) => Promise<unknown> }) {
  const { t } = useTranslation();
  const listId = useId();
  const [draft, setDraft] = useState('');
  const [suggestions, setSuggestions] = useState<string[] | null>(null);

  const loadSuggestions = () => {
    if (suggestions) return;
    api.listSupportTags(organizationId).then((list) => setSuggestions(list.map((x) => x.tag)), () => setSuggestions([]));
  };

  const add = (event?: FormEvent) => {
    event?.preventDefault();
    const tag = draft.trim().replace(/\s+/g, ' ').toLowerCase();
    if (!tag || tags.includes(tag)) {
      setDraft('');
      return;
    }
    void onChange([...tags, tag]).then(() => setDraft(''));
  };

  return (
    <div className="cx-case-tags" role="group" aria-label={t('support.tags.label')}>
      {tags.map((tag) => (
        <span key={tag} className="cx-case-tag">
          {tag}
          <button type="button" aria-label={t('support.tags.remove', { tag })} onClick={() => void onChange(tags.filter((x) => x !== tag))}>
            <span aria-hidden="true">×</span>
          </button>
        </span>
      ))}
      <input className="form-control form-control-sm cx-case-tag-input" list={listId} maxLength={32} value={draft}
        placeholder={t('support.tags.placeholder')} aria-label={t('support.tags.add')}
        onFocus={loadSuggestions} onChange={(e) => setDraft(e.target.value)}
        onKeyDown={(e) => { if (e.key === 'Enter') add(e); }} />
      <datalist id={listId}>{(suggestions ?? []).filter((s) => !tags.includes(s)).map((s) => <option key={s} value={s} />)}</datalist>
    </div>
  );
}

/** Fills the placeholders of a saved reply: {{customer}}, {{agent}} and {{case}}. */
export function fillSavedReply(body: string, values: { customer: string; agent: string; caseNumber: number | null | undefined }): string {
  return body
    .replace(/\{\{\s*customer\s*\}\}/gi, values.customer)
    .replace(/\{\{\s*agent\s*\}\}/gi, values.agent)
    .replace(/\{\{\s*case\s*\}\}/gi, values.caseNumber ? `#${values.caseNumber}` : '');
}

/**
 * Phase 58: the organization's saved replies. Picking one inserts it into the reply with its
 * placeholders filled in; the agent still reads and sends it. "Manage" adds, changes and removes them.
 */
export function SavedReplies({ organizationId, onInsert }: { organizationId: string; onInsert: (body: string) => void }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [replies, setReplies] = useState<SavedReplyResponse[] | null>(null);
  const [search, setSearch] = useState('');
  const [editing, setEditing] = useState<{ id: string | null; title: string; body: string } | null>(null);
  const [error, setError] = useState<unknown>(null);
  const panel = useRef<HTMLDivElement>(null);
  const [confirm, confirmDialog] = useConfirm();

  useEffect(() => {
    if (!open) return;
    api.listSavedReplies(organizationId).then(setReplies, (err: unknown) => {
      setReplies([]);
      setError(err);
    });
  }, [open, organizationId]);

  useEffect(() => {
    if (!open) return;
    const close = (event: MouseEvent) => {
      if (panel.current && !panel.current.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', close);
    return () => document.removeEventListener('mousedown', close);
  }, [open]);

  const shown = useMemo(() => {
    const text = search.trim().toLowerCase();
    return (replies ?? []).filter((r) => !text || r.title.toLowerCase().includes(text) || r.body.toLowerCase().includes(text));
  }, [replies, search]);

  const save = async (event: FormEvent) => {
    event.preventDefault();
    if (!editing) return;
    setError(null);
    try {
      const saved = editing.id
        ? await api.updateSavedReply(organizationId, editing.id, editing.title, editing.body)
        : await api.createSavedReply(organizationId, editing.title, editing.body);
      setReplies((current) => [...(current ?? []).filter((r) => r.id !== saved.id), saved].sort((a, b) => a.title.localeCompare(b.title)));
      setEditing(null);
    } catch (err) {
      setError(err);
    }
  };

  const remove = async (reply: SavedReplyResponse) => {
    const ok = await confirm({
      title: t('support.savedReplies.deleteTitle'),
      text: t('support.savedReplies.deleteConfirm', { title: reply.title }),
      confirmLabel: t('support.savedReplies.deleteAction'),
    });
    if (!ok) return;
    setError(null);
    try {
      await api.deleteSavedReply(organizationId, reply.id);
      setReplies((current) => (current ?? []).filter((r) => r.id !== reply.id));
    } catch (err) {
      setError(err);
    }
  };

  return (
    <div className="cx-saved-replies" ref={panel}>
      {confirmDialog}
      <button type="button" className="cx-format-button cx-saved-replies-toggle" aria-expanded={open} aria-haspopup="dialog"
        title={t('support.savedReplies.button')} aria-label={t('support.savedReplies.button')} onClick={() => setOpen(!open)}>
        <NavIcon name="message" size={16} />
      </button>
      {open && (
        <div className="cx-saved-replies-panel" role="dialog" aria-label={t('support.savedReplies.title')}>
          <div className="cx-saved-replies-head">
            <strong>{t('support.savedReplies.title')}</strong>
            {!editing && (
              <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setEditing({ id: null, title: '', body: '' })}>
                {t('support.savedReplies.new')}
              </button>
            )}
          </div>
          {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
          {editing ? (
            <form className="cx-saved-replies-form" onSubmit={(e) => void save(e)}>
              <label className="form-label small mb-1" htmlFor="saved-reply-title">{t('support.savedReplies.titleLabel')}</label>
              <input id="saved-reply-title" className="form-control form-control-sm mb-2" maxLength={80} value={editing.title}
                onChange={(e) => setEditing({ ...editing, title: e.target.value })} autoFocus />
              <label className="form-label small mb-1" htmlFor="saved-reply-body">{t('support.savedReplies.bodyLabel')}</label>
              <textarea id="saved-reply-body" className="form-control form-control-sm" rows={4} maxLength={4000} value={editing.body}
                onChange={(e) => setEditing({ ...editing, body: e.target.value })} aria-describedby="saved-reply-hint" />
              <p id="saved-reply-hint" className="form-text">{t('support.savedReplies.placeholders', { customer: '{{customer}}', agent: '{{agent}}', case: '{{case}}' })}</p>
              <div className="d-flex gap-2">
                <button type="submit" className="btn btn-sm btn-primary" disabled={!editing.title.trim() || !editing.body.trim()}>{t('support.savedReplies.save')}</button>
                <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setEditing(null)}>{t('support.cancel')}</button>
              </div>
            </form>
          ) : (
            <>
              <input type="search" className="form-control form-control-sm mb-2" value={search} placeholder={t('support.savedReplies.search')}
                aria-label={t('support.savedReplies.search')} onChange={(e) => setSearch(e.target.value)} />
              {replies === null ? (
                <p className="cx-muted small mb-0">{t('auth.working')}</p>
              ) : shown.length === 0 ? (
                <p className="cx-muted small mb-0">{replies.length === 0 ? t('support.savedReplies.empty') : t('support.savedReplies.noMatch')}</p>
              ) : (
                <ul className="list-unstyled cx-saved-replies-list">
                  {shown.map((reply) => (
                    <li key={reply.id}>
                      <button type="button" className="cx-saved-reply" onClick={() => { onInsert(reply.body); setOpen(false); }}
                        aria-label={t('support.savedReplies.insert', { title: reply.title })}>
                        <span className="cx-saved-reply-title">{reply.title}</span>
                        <span className="cx-saved-reply-body">{reply.body}</span>
                      </button>
                      <span className="cx-saved-reply-actions">
                        <button type="button" className="btn btn-link btn-sm" aria-label={t('support.savedReplies.edit', { title: reply.title })}
                          onClick={() => setEditing({ id: reply.id, title: reply.title, body: reply.body })}>
                          <NavIcon name="edit" size={14} />
                        </button>
                        <button type="button" className="btn btn-link btn-sm text-danger" aria-label={t('support.savedReplies.delete', { title: reply.title })}
                          onClick={() => void remove(reply)}>
                          <NavIcon name="close" size={14} />
                        </button>
                      </span>
                    </li>
                  ))}
                </ul>
              )}
            </>
          )}
        </div>
      )}
    </div>
  );
}
