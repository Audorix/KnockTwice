import { useEffect, useLayoutEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import type { ConversationEntryResponse, DeletedMessageResponse, ConversationSummaryResponse, PinnedFileResponse, PinnedMessageResponse, SharedFileResponse } from '../../shared/api/contracts';
import { NavIcon } from '../../shared/components/NavIcon';
import { attachmentUrl } from '../attachments/attachmentsApi';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from './conversationsApi';
import { toPlainText } from '../../shared/richText';
import { localInputValue, presetTimes } from '../planning/TimeMenu';
import { ToolButton } from '../../shared/components/ToolButton';

/** Phase 18 (ADR-032): pins, saved messages and forwarding. */

export interface MessageTools {
  canPin: boolean;
  canForward: boolean;
  onTogglePin: () => void;
  onToggleSaved: () => void;
  onForward: () => void;
  /** Phase 20: remind me about this message at a time. */
  onRemind: (at: Date) => void;
  /** Phase 63: copy a link that opens the conversation at this message. */
  onCopyLink?: (() => void) | undefined;
}

/** The "More" menu of a message: save, pin, forward, remind me. */
export function MessageMenu({ entry, tools, compact = false }: { entry: ConversationEntryResponse; tools: MessageTools; compact?: boolean }) {
  const { t, i18n } = useTranslation();
  const [open, setOpen] = useState(false);
  const [remind, setRemind] = useState(false);
  const [custom, setCustom] = useState('');
  const box = useRef<HTMLSpanElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const menu = useRef<HTMLSpanElement>(null);
  const [menuPosition, setMenuPosition] = useState({ top: 0, left: 0, visible: false });

  useEffect(() => {
    if (!open) setRemind(false);
    else setCustom(localInputValue(new Date(Date.now() + 60 * 60_000)));
  }, [open]);

  useEffect(() => {
    if (!open) return;
    const close = (event: MouseEvent) => {
      const target = event.target as Node;
      if (box.current?.contains(target) || menu.current?.contains(target)) return;
      setOpen(false);
    };
    document.addEventListener('mousedown', close);
    return () => document.removeEventListener('mousedown', close);
  }, [open]);

  useLayoutEffect(() => {
    if (!open) {
      setMenuPosition((position) => position.visible ? { ...position, visible: false } : position);
      return;
    }

    const place = () => {
      const anchor = trigger.current?.getBoundingClientRect();
      const popup = menu.current?.getBoundingClientRect();
      if (!anchor || !popup) return;

      const margin = 8;
      const gap = 6;
      const below = window.innerHeight - anchor.bottom - gap;
      const above = anchor.top - gap;
      const openAbove = popup.height <= above || below < popup.height;
      const rawTop = openAbove ? anchor.top - popup.height - gap : anchor.bottom + gap;
      const top = Math.max(margin, Math.min(rawTop, window.innerHeight - popup.height - margin));
      const left = Math.max(margin, Math.min(anchor.right - popup.width, window.innerWidth - popup.width - margin));
      setMenuPosition({ top, left, visible: true });
    };

    place();
    window.addEventListener('resize', place);
    window.addEventListener('scroll', place, true);
    return () => {
      window.removeEventListener('resize', place);
      window.removeEventListener('scroll', place, true);
    };
  }, [open, remind, custom, tools.canPin, tools.canForward]);

  const run = (action: () => void) => {
    setOpen(false);
    action();
  };

  return (
    <span className="cx-reaction-picker" ref={box}>
      {compact ? (
        <ToolButton icon="dots" label={t('tools.more')} aria-expanded={open} aria-haspopup="menu" onClick={(event) => {
          trigger.current = event.currentTarget;
          setOpen((o) => !o);
        }} />
      ) : (
        <button ref={trigger} type="button" className="btn btn-sm btn-link p-0" aria-expanded={open} aria-haspopup="menu" onClick={() => setOpen((o) => !o)}>
          {t('tools.more')}
        </button>
      )}
      {open && remind && createPortal(
        <span ref={menu} className="cx-reaction-menu cx-tools-menu cx-time-menu cx-message-menu-portal" role="menu" aria-label={t('planning.remindMe')}
          style={{ top: menuPosition.top, left: menuPosition.left, visibility: menuPosition.visible ? 'visible' : 'hidden' }}
          onKeyDown={(e) => e.key === 'Escape' && setOpen(false)}>
          {presetTimes().map((choice) => (
            <button key={choice.key} type="button" role="menuitem" className="cx-tools-item" onClick={() => run(() => tools.onRemind(choice.at))}>
              {t(`planning.presets.${choice.key}`)}{' '}
              <span className="cx-meta">{choice.at.toLocaleString(i18n.language, { weekday: 'short', hour: '2-digit', minute: '2-digit' })}</span>
            </button>
          ))}
          <form
            className="cx-time-custom"
            onSubmit={(e) => {
              e.preventDefault();
              const at = new Date(custom);
              if (!Number.isNaN(at.getTime())) run(() => tools.onRemind(at));
            }}
          >
            <label className="visually-hidden" htmlFor={`remind-${entry.id}`}>
              {t('planning.customTime')}
            </label>
            <input id={`remind-${entry.id}`} type="datetime-local" className="form-control form-control-sm" value={custom} onChange={(e) => setCustom(e.target.value)} />
            <button type="submit" className="btn btn-sm btn-outline-primary">
              {t('planning.set')}
            </button>
          </form>
        </span>, document.body,
      )}
      {open && !remind && createPortal(
        <span ref={menu} className="cx-reaction-menu cx-tools-menu cx-message-menu-portal" role="menu"
          style={{ top: menuPosition.top, left: menuPosition.left, visibility: menuPosition.visible ? 'visible' : 'hidden' }}
          onKeyDown={(e) => e.key === 'Escape' && setOpen(false)}>
          <button type="button" role="menuitem" className="cx-tools-item" onClick={() => setRemind(true)}>
            {t('planning.remindMe')}
          </button>
          <button type="button" role="menuitem" className="cx-tools-item" onClick={() => run(tools.onToggleSaved)}>
            {t(entry.saved ? 'tools.unsave' : 'tools.save')}
          </button>
          {tools.canPin && (
            <button type="button" role="menuitem" className="cx-tools-item" onClick={() => run(tools.onTogglePin)}>
              {t(entry.pinned ? 'tools.unpin' : 'tools.pin')}
            </button>
          )}
          {tools.canForward && (
            <button type="button" role="menuitem" className="cx-tools-item" onClick={() => run(tools.onForward)}>
              {t('tools.forward')}
            </button>
          )}
          {tools.onCopyLink && (
            <button type="button" role="menuitem" className="cx-tools-item" onClick={() => run(tools.onCopyLink!)}>
              {t('tools.copyLink')}
            </button>
          )}
        </span>, document.body,
      )}
    </span>
  );
}

/** The conversation's pinned messages and (Phase 71) files; picking one jumps to it. */
export function PinsPanel({
  pins,
  files = [],
  language,
  canUnpin,
  onJump,
  onUnpin,
  onShowFile,
  onUnpinFile,
  onClose,
}: {
  pins: PinnedMessageResponse[];
  files?: PinnedFileResponse[];
  language: string;
  canUnpin: boolean;
  onJump: (entry: ConversationEntryResponse) => void;
  onUnpin: (entry: ConversationEntryResponse) => void;
  onShowFile?: (file: SharedFileResponse) => void;
  onUnpinFile?: (file: SharedFileResponse) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  return (
    <section className="cx-pins" aria-labelledby="pins-title">
      <div className="d-flex justify-content-between align-items-center mb-1">
        <h3 id="pins-title" className="h6 mb-0">
          {files.length === 0 ? t('tools.pinnedTitle', { count: pins.length }) : t('tools.pinnedButton', { count: pins.length + files.length })}
        </h3>
        <button type="button" className="btn-close btn-sm" aria-label={t('tools.closePins')} onClick={onClose} />
      </div>
      <ul className="list-unstyled mb-0">
        {pins.map((pin) => (
          <li key={pin.entry.id} className="cx-pin">
            <button type="button" className="cx-pin-open" onClick={() => onJump(pin.entry)}>
              <strong>{pin.entry.actor?.displayName ?? t('conversations.someone')}</strong>{' '}
              <span className="cx-pin-text">{toPlainText(pin.entry.body) || t('attachments.count', { count: pin.entry.attachments?.length ?? 0 })}</span>
              <span className="cx-meta d-block">
                {t('tools.pinnedBy', { name: pin.pinnedBy?.displayName ?? t('conversations.someone'), date: formatDateTime(pin.pinnedAtUtc, language) })}
              </span>
            </button>
            {canUnpin && (
              <button type="button" className="btn btn-sm btn-link p-0" onClick={() => onUnpin(pin.entry)}>
                {t('tools.unpin')}
              </button>
            )}
          </li>
        ))}
      </ul>
      {files.length > 0 && (
        <>
          <h4 className="cx-pins-subtitle">{t('tools.pinnedFilesTitle', { count: files.length })}</h4>
          <ul className="list-unstyled mb-0" aria-label={t('tools.pinnedFilesTitle', { count: files.length })}>
            {files.map((pin) => (
              <li key={pin.file.file.id} className="cx-pin">
                <button type="button" className="cx-pin-open" onClick={() => onShowFile?.(pin.file)}>
                  <NavIcon name="file" size={16} /> <strong className="cx-pin-text">{pin.file.file.fileName}</strong>
                  <span className="cx-meta d-block">
                    {t('tools.pinnedBy', { name: pin.pinnedBy?.displayName ?? t('conversations.someone'), date: formatDateTime(pin.pinnedAtUtc, language) })}
                  </span>
                </button>
                <span className="d-flex gap-2 align-items-center">
                  <a
                    className="btn btn-sm btn-link p-0"
                    href={attachmentUrl(pin.file.file.id, true)}
                    download={pin.file.file.fileName}
                    aria-label={`${t('attachments.download')} ${pin.file.file.fileName}`}
                  >
                    {t('attachments.download')}
                  </a>
                  {canUnpin && (
                    <button
                      type="button"
                      className="btn btn-sm btn-link p-0"
                      aria-label={`${t('tools.unpin')} ${pin.file.file.fileName}`}
                      onClick={() => onUnpinFile?.(pin.file)}
                    >
                      {t('tools.unpin')}
                    </button>
                  )}
                </span>
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

function newClientId(): string {
  return typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(36).slice(2)}`;
}

/** Picks a conversation and an optional comment, then forwards a copy of the message. */
export function ForwardDialog({
  conversationId,
  entry,
  onDone,
  onClose,
}: {
  conversationId: string;
  entry: ConversationEntryResponse;
  onDone: (targetConversationId: string) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const [conversations, setConversations] = useState<ConversationSummaryResponse[] | null>(null);
  const [filter, setFilter] = useState('');
  const [target, setTarget] = useState('');
  const [comment, setComment] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  // One idempotency key per dialog: a retry after a network error never forwards twice.
  const clientMessageId = useMemo(() => newClientId(), []);
  const dialog = useRef<HTMLDivElement>(null);

  useEffect(() => {
    api.listConversations().then((list) => setConversations(list.filter((c) => c.type !== 'website')), setError);
    dialog.current?.focus();
  }, []);

  const shown = (conversations ?? []).filter((c) => c.title.toLowerCase().includes(filter.trim().toLowerCase())).slice(0, 50);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!target || busy) return;
    setBusy(true);
    setError(null);
    try {
      await api.forwardMessage(conversationId, entry.id, { targetConversationId: target, clientMessageId, ...(comment.trim() ? { comment: comment.trim() } : {}) });
      onDone(target);
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="cx-modal-backdrop" role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div
        className="cx-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="forward-title"
        tabIndex={-1}
        ref={dialog}
        onKeyDown={(e) => e.key === 'Escape' && onClose()}
      >
        <form onSubmit={(e) => void submit(e)}>
          <div className="d-flex justify-content-between align-items-center mb-2">
            <h3 id="forward-title" className="h5 mb-0">
              {t('tools.forwardTitle')}
            </h3>
            <button type="button" className="btn-close" aria-label={t('conversations.cancel')} onClick={onClose} />
          </div>
          <blockquote className="cx-quote">
            <strong>{entry.actor?.displayName ?? t('conversations.someone')}</strong> {toPlainText(entry.body).slice(0, 140)}
          </blockquote>
          {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
          <label className="form-label" htmlFor="forward-filter">
            {t('tools.forwardTo')}
          </label>
          <input id="forward-filter" className="form-control form-control-sm mb-2" value={filter} placeholder={t('tools.forwardFilter')} onChange={(e) => setFilter(e.target.value)} />
          <div className="cx-forward-list" role="radiogroup" aria-label={t('tools.forwardTo')}>
            {conversations === null && error === null && <p className="cx-muted small mb-0">{t('auth.working')}</p>}
            {shown.map((c) => (
              <label key={c.id} className="form-check cx-forward-option">
                <input type="radio" className="form-check-input" name="forward-target" value={c.id} checked={target === c.id} onChange={() => setTarget(c.id)} />
                <span className="form-check-label">
                  {c.type === 'channel' ? `# ${c.title}` : c.title}
                  {c.id === conversationId && <span className="cx-meta"> — {t('tools.thisConversation')}</span>}
                </span>
              </label>
            ))}
          </div>
          <label className="form-label mt-2" htmlFor="forward-comment">
            {t('tools.forwardComment')}
          </label>
          <textarea id="forward-comment" className="form-control" rows={2} maxLength={4000} value={comment} onChange={(e) => setComment(e.target.value)} />
          <div className="d-flex justify-content-end gap-2 mt-3">
            <button type="button" className="btn btn-outline-secondary" onClick={onClose}>
              {t('conversations.cancel')}
            </button>
            <button type="submit" className="btn btn-primary" disabled={!target || busy}>
              {t('tools.forward')}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}

/** Phase 78: the messages you deleted here, with their text: restore them or erase them for good. */
export function DeletedMessagesDialog({ items, language, onRestore, onErase, onClose }: {
  items: DeletedMessageResponse[];
  language: string;
  onRestore: (messageId: string) => Promise<void>;
  onErase: (messageId: string) => Promise<void>;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const [confirm, confirmDialog] = useConfirm();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const dialog = useRef<HTMLDivElement>(null);
  useEffect(() => dialog.current?.focus(), []);

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
      // The pressed button goes with its message: keep the focus inside, so Escape still works.
      dialog.current?.focus();
    }
  };

  const erase = async (item: DeletedMessageResponse) => {
    if (await confirm({ title: t('restore.eraseTitle'), text: t('restore.eraseText'), confirmLabel: t('restore.erase') })) await run(() => onErase(item.id));
  };

  return (
    <>
      <div className="cx-modal-backdrop" role="presentation" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
        <div className="cx-modal" role="dialog" aria-modal="true" aria-labelledby="deleted-title" tabIndex={-1} ref={dialog} onKeyDown={(e) => e.key === 'Escape' && onClose()}>
          <div className="d-flex justify-content-between align-items-center mb-2">
            <h3 id="deleted-title" className="h5 mb-0">{t('restore.title')}</h3>
            <button type="button" className="btn-close" aria-label={t('restore.close')} onClick={onClose} />
          </div>
          <p className="cx-meta">{t('restore.hint')}</p>
          {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
          {items.length === 0 && <p className="cx-muted mb-0">{t('restore.empty')}</p>}
          <ul className="list-unstyled mb-0">
            {items.map((item) => (
              <li key={item.id} className="cx-deleted-item">
                <p className="cx-meta mb-1">
                  {item.author?.displayName ?? t('conversations.someone')} · {new Date(item.createdAtUtc).toLocaleString(language, { dateStyle: 'medium', timeStyle: 'short' })}
                </p>
                {item.body && <p className="cx-deleted-text mb-1">{toPlainText(item.body)}</p>}
                {(item.attachments.length > 0 || !!item.documents?.length) && <p className="cx-meta mb-1">{[...item.attachments.map((f) => f.fileName), ...(item.documents ?? []).map((d) => d.name)].join(', ')}</p>}
                <div className="d-flex flex-wrap gap-2 align-items-center">
                  <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} onClick={() => void run(() => onRestore(item.id))}>
                    {t('restore.action')}
                  </button>
                  <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} onClick={() => void erase(item)}>
                    {t('restore.erase')}
                  </button>
                  <span className="cx-meta">{t('restore.until', { date: new Date(item.restorableUntilUtc).toLocaleDateString(language) })}</span>
                </div>
              </li>
            ))}
          </ul>
        </div>
      </div>
      {confirmDialog}
    </>
  );
}
