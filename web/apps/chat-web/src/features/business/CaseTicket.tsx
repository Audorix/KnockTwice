import { useCallback, useEffect, useId, useState, type FormEvent } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import type { CaseTicketResponse, TicketDraftResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import { useRealtime } from '../realtime/RealtimeContext';
import * as api from './ticketsApi';

/** Phase 86: the case's ticket in the organization's ticketing system: its number and status, or buttons to create or link one. */
export function CaseTicket({ conversationId }: { conversationId: string }) {
  const { t, i18n } = useTranslation();
  const { client } = useRealtime();
  const [confirm, confirmDialog] = useConfirm();
  const [view, setView] = useState<CaseTicketResponse | null>(null);
  const [open, setOpen] = useState<'create' | 'link' | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(() => api.getTicket(conversationId).then(setView, () => undefined), [conversationId]);
  useEffect(() => {
    void load();
  }, [load]);
  useEffect(() => client?.onConversationUpdated((event) => {
    if (event.conversationId === conversationId) void load();
  }), [client, conversationId, load]);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (reason) {
      setError(reason);
    }
    await load();
    setBusy(false);
  };

  const ticket = view?.ticket;
  if (!view || (!ticket && !view.available)) return null;
  const unlink = async () => {
    const creating = ticket?.state === 'creating';
    if (await confirm({
      title: t(creating ? 'tickets.discardTitle' : 'tickets.unlinkTitle'),
      text: t(creating ? 'tickets.discardText' : 'tickets.unlinkText'),
      confirmLabel: t(creating ? 'tickets.discard' : 'tickets.unlink'),
    })) await run(() => api.unlinkTicket(conversationId));
  };

  return (
    <div className="cx-case-ticket" role="group" aria-label={t('tickets.label')}>
      <span className="cx-meta">{t('tickets.label')}</span>
      {!ticket && (
        <>
          <button type="button" className="btn btn-outline-secondary btn-sm" onClick={() => setOpen('create')}>{t('tickets.create')}</button>
          <button type="button" className="btn btn-outline-secondary btn-sm" onClick={() => setOpen('link')}>{t('tickets.link')}</button>
        </>
      )}
      {ticket?.state === 'linked' && (
        <>
          <a href={ticket.url ?? undefined} target="_blank" rel="noopener noreferrer">{t('tickets.number', { number: ticket.number })}</a>
          <span className={`cx-ticket-status is-${ticket.status}`} title={ticket.checkedAtUtc ? t('tickets.checked', { when: new Date(ticket.checkedAtUtc).toLocaleString(i18n.language) }) : undefined}>
            {t(`tickets.statuses.${ticket.status ?? 'unknown'}`)}
          </span>
          {!ticket.updated && <span className="cx-meta">{t('tickets.notUpdated')}</span>}
        </>
      )}
      {ticket?.state === 'creating' && (
        <>
          <span role="status">
            {!ticket.error ? t('tickets.creating') : t(ticket.nextAttemptAtUtc ? 'tickets.waiting' : 'tickets.gaveUp', { reason: t(`errors.${ticket.error}`) })}
          </span>
          {ticket.error && view.available && <button type="button" className="btn btn-outline-secondary btn-sm" disabled={busy} onClick={() => void run(() => api.retryTicket(conversationId))}>{t('tickets.retry')}</button>}
        </>
      )}
      {ticket && view.canManage && (
        <button type="button" className="btn btn-link btn-sm" disabled={busy} onClick={() => void unlink()}>{t(ticket.state === 'creating' ? 'tickets.discard' : 'tickets.unlink')}</button>
      )}
      {error !== null && <span className="text-danger-emphasis" role="alert">{errorMessage(error, t)}</span>}
      {open && createPortal(
        <TicketDialog conversationId={conversationId} mode={open} onClose={() => setOpen(null)} onDone={(value) => { setView(value); setOpen(null); }} />, document.body)}
      {confirmDialog}
    </div>
  );
}

function TicketDialog({ conversationId, mode, onClose, onDone }: {
  conversationId: string;
  mode: 'create' | 'link';
  onClose: () => void;
  onDone: (view: CaseTicketResponse) => void;
}) {
  const { t } = useTranslation();
  const id = useId();
  const [draft, setDraft] = useState<TicketDraftResponse | null>(null);
  const [subject, setSubject] = useState('');
  const [summary, setSummary] = useState('');
  const [reference, setReference] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (mode !== 'create') return;
    let current = true;
    api.getDraft(conversationId).then((value) => {
      if (!current) return;
      setDraft(value);
      setSubject(value.subject);
      setSummary(value.summary);
    }, (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [conversationId, mode]);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      onDone(await (mode === 'create' ? api.createTicket(conversationId, subject, summary) : api.linkTicket(conversationId, reference)));
    } catch (reason) {
      setError(reason); // What was typed stays.
      setBusy(false);
    }
  };

  const ready = mode === 'create' ? draft && subject.trim() && summary.trim() : reference.trim();
  return (
    <div className="cx-dialog-backdrop">
      <form className="cx-dialog cx-ticket-dialog" role="dialog" aria-modal="true" aria-labelledby={`${id}-title`} onSubmit={(e) => void submit(e)}
        onKeyDown={(e) => { if (e.key === 'Escape' && !busy) { e.stopPropagation(); onClose(); } }}>
        <h2 id={`${id}-title`} className="cx-confirm-title">{t(mode === 'create' ? 'tickets.createTitle' : 'tickets.linkTitle')}</h2>
        {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
        {mode === 'link' ? (
          <>
            <label className="form-label" htmlFor={`${id}-reference`}>{t('tickets.reference')}</label>
            <input id={`${id}-reference`} className="form-control" autoFocus maxLength={300} value={reference} onChange={(e) => setReference(e.target.value)} />
            <p className="form-text">{t('tickets.referenceHint')}</p>
          </>
        ) : !draft ? (
          error === null && <p className="cx-muted">{t('auth.working')}</p>
        ) : (
          <>
            <p className="cx-muted">{t('tickets.createHint')}</p>
            <label className="form-label" htmlFor={`${id}-subject`}>{t('tickets.subject')}</label>
            <input id={`${id}-subject`} className="form-control mb-3" autoFocus maxLength={150} value={subject} onChange={(e) => setSubject(e.target.value)} />
            <label className="form-label" htmlFor={`${id}-summary`}>{t('tickets.summary')}</label>
            <textarea id={`${id}-summary`} className="form-control mb-3" rows={6} maxLength={10000} value={summary} onChange={(e) => setSummary(e.target.value)} />
            <h3 className="cx-ticket-also">{t('tickets.also')}</h3>
            <dl className="cx-ticket-fields">
              {draft.fields.map((field) => (
                <div key={field.name}>
                  <dt>{t(`tickets.fields.${field.name}`)}</dt>
                  <dd>{field.name === 'priority' ? t(`support.priority.${field.value}`) : field.value}</dd>
                </div>
              ))}
            </dl>
            {draft.fields.some((field) => field.name === 'customerEmail') && <p className="cx-muted small">{t('tickets.emailHint')}</p>}
          </>
        )}
        <div className="cx-confirm-actions">
          <button type="button" className="btn btn-outline-primary" disabled={busy} onClick={onClose}>{t('confirm.cancel')}</button>
          <button type="submit" className="btn btn-primary" disabled={busy || !ready}>{busy ? t('auth.working') : t(mode === 'create' ? 'tickets.create' : 'tickets.link')}</button>
        </div>
      </form>
    </div>
  );
}
