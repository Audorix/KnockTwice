import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { SharedFileResponse } from '../../shared/api/contracts';
import { trapTab } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { formatDateTime } from '../../shared/format';
import { formatBytes } from '../attachments/Attachments';
import { attachmentUrl } from '../attachments/attachmentsApi';
import { errorMessage } from '../auth/errors';
import * as api from './conversationsApi';

export type SharedFileFilter = 'all' | 'media' | 'files';
const filters: readonly SharedFileFilter[] = ['all', 'media', 'files'];

/** "PDF", "PNG"… from the file name. */
const fileTypeLabel = (name: string) => (name.includes('.') ? name.slice(name.lastIndexOf('.') + 1).toUpperCase() : '');

/**
 * The Shared files tab (redesign 2026-11) with the Phase 68 gallery: All, Media (a grid of image,
 * video and audio previews) or Files. Every item leads back to its message with "Show in chat";
 * opening a media tile shows it full size, with the previous and next items one key away.
 */
export function SharedFiles({
  conversationId,
  language,
  onShow,
  canPin = false,
  onPinsChanged,
}: {
  conversationId: string;
  language: string;
  /** Leaves the tab and shows the message (or its thread) the file came with. */
  onShow: (item: SharedFileResponse) => void;
  /** Phase 71: the caller may pin files for everyone (same rule as message pins). */
  canPin?: boolean;
  /** Phase 71: a file was pinned or unpinned. */
  onPinsChanged?: () => void;
}) {
  const { t } = useTranslation();
  const [filter, setFilter] = useState<SharedFileFilter>('all');
  const [items, setItems] = useState<SharedFileResponse[] | null>(null);
  const [cursor, setCursor] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [viewing, setViewing] = useState<number | null>(null);

  useEffect(() => {
    let current = true;
    setItems(null);
    setError(null);
    setViewing(null);
    api.listSharedFiles(conversationId, null, filter).then(
      (page) => {
        if (!current) return;
        setItems(page.items);
        setCursor(page.hasMore ? page.nextCursor : null);
      },
      (err: unknown) => current && setError(err),
    );
    return () => {
      current = false;
    };
  }, [conversationId, filter]);

  const more = () =>
    void api.listSharedFiles(conversationId, cursor, filter).then((page) => {
      setItems((current) => [...(current ?? []), ...page.items]);
      setCursor(page.hasMore ? page.nextCursor : null);
    }, setError);

  const media = filter === 'media' ? (items ?? []) : [];

  // Phase 71: pin or unpin for everyone; the item shows the new state once the server agrees.
  const togglePin = async (item: SharedFileResponse) => {
    setError(null);
    try {
      await api.setFilePinned(conversationId, item.file.id, !item.pinned);
      setItems((current) => (current ?? []).map((f) => (f.file.id === item.file.id ? { ...f, pinned: !item.pinned } : f)));
      onPinsChanged?.();
    } catch (err) {
      setError(err);
    }
  };
  const pinButton = (item: SharedFileResponse) =>
    canPin && (
      <button
        type="button"
        className={`cx-tool${item.pinned ? ' is-on' : ''}`}
        aria-pressed={!!item.pinned}
        title={t(item.pinned ? 'gallery.unpin' : 'gallery.pin')}
        onClick={() => void togglePin(item)}
      >
        <NavIcon name="pin" size={18} />
        <span className="visually-hidden">{`${t(item.pinned ? 'gallery.unpin' : 'gallery.pin')}: ${item.file.fileName}`}</span>
      </button>
    );

  return (
    <div className="cx-shared-files" role="tabpanel">
      <div className="cx-gallery-filters" role="group" aria-label={t('gallery.filterLabel')}>
        {filters.map((key) => (
          <button
            key={key}
            type="button"
            className={`cx-chip${filter === key ? ' is-active' : ''}`}
            aria-pressed={filter === key}
            onClick={() => setFilter(key)}
          >
            {t(`gallery.filters.${key}`)}
          </button>
        ))}
      </div>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {items === null ? (
        error === null && <p className="cx-muted">{t('auth.working')}</p>
      ) : items.length === 0 ? (
        <p className="cx-muted">{t(filter === 'media' ? 'gallery.noMedia' : 'conversations.noFiles')}</p>
      ) : filter === 'media' ? (
        <ul className="cx-gallery-grid list-unstyled mb-0" aria-label={t('gallery.gridLabel')}>
          {media.map((f, index) => (
            <li key={f.file.id}>
              <button
                type="button"
                className={`cx-gallery-tile is-${f.file.kind}`}
                onClick={() => setViewing(index)}
                aria-label={t('gallery.open', { name: f.file.fileName })}
              >
                <Preview item={f} />
              </button>
            </li>
          ))}
        </ul>
      ) : (
        <ul className="list-unstyled mb-0">
          {items.map((f) => (
            <li key={f.file.id} className="cx-attachment is-file cx-shared-file">
              {f.file.kind === 'image' ? (
                <img className="cx-shared-thumb" src={attachmentUrl(f.file.id)} alt="" loading="lazy" decoding="async" />
              ) : (
                <span className="cx-shared-thumb is-glyph" aria-hidden="true">
                  {f.file.kind === 'audio' ? <AudioGlyph /> : f.file.kind === 'video' ? <PlayGlyph /> : <NavIcon name="file" size={24} />}
                </span>
              )}
              <span className="cx-attachment-text">
                <span className="cx-attachment-name">{f.file.fileName}</span>
                <span className="cx-meta">
                  {fileTypeLabel(f.file.fileName)} · {formatBytes(f.file.size, language)} · {f.author?.displayName ?? t('conversations.someone')} ·{' '}
                  {formatDateTime(f.sharedAtUtc, language)}
                </span>
              </span>
              {pinButton(f)}
              <button type="button" className="cx-tool" title={t('gallery.showInChat')} onClick={() => onShow(f)}>
                <NavIcon name="message" size={18} />
                <span className="visually-hidden">{`${t('gallery.showInChat')}: ${f.file.fileName}`}</span>
              </button>
              <a className="cx-tool" href={attachmentUrl(f.file.id, true)} download={f.file.fileName} title={t('attachments.download')}>
                <NavIcon name="download" size={18} />
                <span className="visually-hidden">{`${t('attachments.download')} ${f.file.fileName}`}</span>
              </a>
            </li>
          ))}
        </ul>
      )}
      {cursor && (
        <button type="button" className="btn btn-sm btn-outline-secondary mt-2" onClick={more}>
          {t('conversations.olderFiles')}
        </button>
      )}
      {viewing !== null && media[viewing] && (
        <MediaViewer
          items={media}
          index={viewing}
          language={language}
          onMove={setViewing}
          pinButton={pinButton}
          onShow={(item) => {
            setViewing(null);
            onShow(item);
          }}
          onClose={() => setViewing(null)}
        />
      )}
    </div>
  );
}

/** A square preview: the image itself, the first frame of a video, or a note glyph for audio. */
function Preview({ item }: { item: SharedFileResponse }) {
  const [failed, setFailed] = useState(false);
  const src = attachmentUrl(item.file.id);
  if (item.file.kind === 'image' && !failed) {
    return <img src={src} alt="" loading="lazy" decoding="async" onError={() => setFailed(true)} />;
  }
  if (item.file.kind === 'video' && !failed) {
    return (
      <>
        {/* #t=0.1 asks for an early frame; only metadata and that frame are fetched (byte ranges, Phase 67). */}
        <video src={`${src}#t=0.1`} preload="metadata" muted playsInline tabIndex={-1} aria-hidden="true" onError={() => setFailed(true)} />
        <span className="cx-gallery-badge" aria-hidden="true">
          <PlayGlyph />
        </span>
      </>
    );
  }
  return (
    <span className="cx-gallery-placeholder">
      {item.file.kind === 'audio' ? <AudioGlyph /> : item.file.kind === 'video' ? <PlayGlyph /> : <NavIcon name="file" size={28} />}
      <span className="cx-gallery-name">{item.file.fileName}</span>
    </span>
  );
}

function MediaViewer({
  items,
  index,
  language,
  onMove,
  pinButton,
  onShow,
  onClose,
}: {
  items: readonly SharedFileResponse[];
  index: number;
  language: string;
  onMove: (index: number) => void;
  pinButton: (item: SharedFileResponse) => ReactNode;
  onShow: (item: SharedFileResponse) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const item = items[index]!;
  const dialog = useRef<HTMLDivElement>(null);
  const [unplayable, setUnplayable] = useState(false);
  const src = attachmentUrl(item.file.id);

  useEffect(() => setUnplayable(false), [item.file.id]);
  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    dialog.current?.focus();
    return () => opener?.focus?.();
  }, []);

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Escape') {
      event.stopPropagation();
      onClose();
    } else if (event.key === 'ArrowLeft' && index > 0 && !(event.target instanceof HTMLMediaElement)) {
      onMove(index - 1);
    } else if (event.key === 'ArrowRight' && index < items.length - 1 && !(event.target instanceof HTMLMediaElement)) {
      onMove(index + 1);
    } else {
      trapTab(event);
    }
  };

  return (
    <div className="cx-dialog-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div
        ref={dialog}
        className="cx-dialog cx-media-viewer"
        role="dialog"
        aria-modal="true"
        aria-labelledby="media-viewer-title"
        tabIndex={-1}
        onKeyDown={onKeyDown}
      >
        <header className="cx-dialog-head">
          <div className="flex-grow-1 text-truncate">
            <h2 id="media-viewer-title" className="cx-media-viewer-title text-truncate">
              {item.file.fileName}
            </h2>
            <p className="cx-meta mb-0">
              {item.author?.displayName ?? t('conversations.someone')} · {formatDateTime(item.sharedAtUtc, language)} · {formatBytes(item.file.size, language)}
            </p>
          </div>
          <button type="button" className="cx-tool" onClick={onClose} aria-label={t('gallery.close')}>
            <NavIcon name="close" size={20} />
          </button>
        </header>
        <div className="cx-media-viewer-stage">
          {unplayable ? (
            <p className="cx-muted">{t('attachments.cannotPlay')}</p>
          ) : item.file.kind === 'image' ? (
            <img src={src} alt={item.file.fileName} />
          ) : item.file.kind === 'video' ? (
            <video key={item.file.id} src={src} controls autoPlay playsInline preload="metadata" aria-label={item.file.fileName} onError={() => setUnplayable(true)} />
          ) : (
            <audio key={item.file.id} src={src} controls autoPlay preload="metadata" aria-label={item.file.fileName} onError={() => setUnplayable(true)} />
          )}
        </div>
        <footer className="cx-dialog-foot">
          <span className="d-flex gap-2">
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={index === 0} onClick={() => onMove(index - 1)}>
              <NavIcon name="chevron-left" size={16} /> {t('gallery.previous')}
            </button>
            <button type="button" className="btn btn-sm btn-outline-secondary" disabled={index === items.length - 1} onClick={() => onMove(index + 1)}>
              {t('gallery.next')} <NavIcon name="chevron-right" size={16} />
            </button>
          </span>
          <span className="cx-meta">{t('gallery.position', { current: index + 1, total: items.length })}</span>
          <span className="d-flex gap-2 align-items-center">
            {pinButton(item)}
            <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => onShow(item)}>
              {t('gallery.showInChat')}
            </button>
            <a className="btn btn-sm btn-primary" href={attachmentUrl(item.file.id, true)} download={item.file.fileName}>
              {t('attachments.download')}
            </a>
          </span>
        </footer>
      </div>
    </div>
  );
}

function PlayGlyph() {
  return (
    <svg viewBox="0 0 24 24" width="24" height="24" aria-hidden="true" focusable="false">
      <path d="M8 5.5v13l10.5-6.5z" fill="currentColor" />
    </svg>
  );
}

function AudioGlyph() {
  return (
    <svg viewBox="0 0 24 24" width="28" height="28" aria-hidden="true" focusable="false">
      <path d="M9 18V5l11-2v13" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" />
      <circle cx="6.5" cy="18" r="2.5" fill="none" stroke="currentColor" strokeWidth="1.8" />
      <circle cx="17.5" cy="16" r="2.5" fill="none" stroke="currentColor" strokeWidth="1.8" />
    </svg>
  );
}
