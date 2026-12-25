import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { navigate } from '../../app/router';
import type { AwaitingReplyItemResponse, ConversationSummaryResponse } from '../../shared/api/contracts';
import { Avatar } from '../../shared/components/Avatar';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { formatDateTime } from '../../shared/format';
import { RichText } from '../../shared/richText';
import { errorMessage } from '../auth/errors';
import { useOptionalAuth } from '../auth/AuthContext';
import { listConversations, listNeedsReply, markRead, markReplyDone } from '../conversations/conversationsApi';
import { messageHref } from '../conversations/conversationParts';
import { useRealtime } from '../realtime/RealtimeContext';

/**
 * Activity, Phase 65: **Unread** (conversations with unread messages) and **Needs my reply**
 * (someone wrote to you, mentioned you or answered you, and you have not written since).
 * Website conversations belong to the support page and are left out of both.
 */

/** Conversations with unread messages, newest first, without the ones in your own archive (Phase 77). */
export const unreadConversations = (all: ConversationSummaryResponse[]) =>
  all.filter((c) => c.unreadCount > 0 && c.type !== 'website' && !c.personallyArchived)
    .sort((a, b) => Date.parse(b.lastActivityAtUtc) - Date.parse(a.lastActivityAtUtc));

/** Reloads shortly after new messages, reads and reconnects. */
function useLiveReload(load: () => Promise<void>) {
  const { client } = useRealtime();
  useEffect(() => {
    void load();
    if (!client) return;
    let pending: ReturnType<typeof setTimeout> | undefined;
    const soon = () => {
      clearTimeout(pending);
      pending = setTimeout(() => void load(), 500);
    };
    const offs = [client.onMessage(soon), client.onConversationUpdated(soon), client.onReconnected(soon)];
    return () => {
      clearTimeout(pending);
      offs.forEach((off) => off());
    };
  }, [client, load]);
}

const time = (value: string, language: string) => {
  const date = new Date(value);
  return date.toDateString() === new Date().toDateString()
    ? date.toLocaleTimeString(language, { hour: '2-digit', minute: '2-digit' })
    : date.toLocaleDateString(language, { month: 'short', day: 'numeric' });
};

export function UnreadList({ onMarkAll, onChanged }: { onMarkAll: (action: (() => Promise<void>) | null) => void; onChanged: () => void }) {
  const { t, i18n } = useTranslation();
  const [items, setItems] = useState<ConversationSummaryResponse[] | null>(null);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(async () => {
    try {
      setItems(unreadConversations(await listConversations()));
    } catch (err) {
      setError(err);
    }
  }, []);
  useLiveReload(load);

  const read = useCallback(async (list: ConversationSummaryResponse[]) => {
    try {
      await Promise.all(list.map((c) => markRead(c.id, c.lastSequence)));
      await load();
      onChanged();
    } catch (err) {
      setError(err);
    }
  }, [load, onChanged]);

  useEffect(() => {
    onMarkAll(items && items.length > 0 ? () => read(items) : null);
  }, [items, onMarkAll, read]);

  const name = (c: ConversationSummaryResponse) =>
    c.type === 'direct' ? c.counterpart?.displayName ?? c.title : c.type === 'channel' ? `# ${c.title}` : c.title;

  return (
    <>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {items === null ? (
        error === null && <p className="cx-muted">{t('auth.working')}</p>
      ) : items.length === 0 ? (
        <p className="cx-activity-done">
          <NavIcon name="check" size={18} />
          {t('activity.unread.empty')}
        </p>
      ) : (
        <ul className="list-unstyled cx-mention-list mb-0">
          {items.map((c) => {
            const author = c.lastMessage?.author ?? null;
            const face = c.type === 'direct' ? c.counterpart : author;
            return (
              <li key={c.id} className="cx-mention-card is-unread">
                <span className="cx-unread-dot" aria-hidden="true" />
                {face && <Avatar user={face} size="sm" />}
                <div className="cx-mention-content">
                  <div className="cx-mention-line">
                    <strong>{name(c)}</strong>
                    <span className="cx-tab-count" aria-label={t('activity.unread.count', { count: c.unreadCount })}>{c.unreadCount}</span>
                    {c.organizationName && <span className="cx-muted">· {c.organizationName}</span>}
                    {c.muted && <span className="cx-muted">· {t('activity.unread.muted')}</span>}
                    <time className="cx-mention-time" dateTime={c.lastActivityAtUtc} title={formatDateTime(c.lastActivityAtUtc, i18n.language)}>
                      {time(c.lastActivityAtUtc, i18n.language)}
                    </time>
                  </div>
                  {c.lastMessage && (
                    <p className="cx-mention-text mb-0">
                      {author && c.type !== 'direct' && <span className="cx-muted">{author.displayName}: </span>}
                      {c.lastMessage.deleted ? <em className="cx-muted">{t('activity.unread.deleted')}</em> : c.lastMessage.excerpt}
                    </p>
                  )}
                  <div className="cx-mention-actions">
                    <button type="button" className="btn btn-link btn-sm cx-icon-button" onClick={() => navigate(`/conversations?id=${encodeURIComponent(c.id)}`)}>
                      {t('activity.openConversation')}
                      <NavIcon name="external" size={14} />
                    </button>
                    <button type="button" className="cx-tool" title={t('activity.markRead')} onClick={() => void read([c])}>
                      <NavIcon name="check" size={17} />
                      <span className="visually-hidden">{t('activity.markRead')}</span>
                    </button>
                  </div>
                </div>
              </li>
            );
          })}
        </ul>
      )}
    </>
  );
}

export function NeedsReplyList({ onChanged }: { onChanged: () => void }) {
  const { t, i18n } = useTranslation();
  const me = useOptionalAuth()?.user ?? null;
  const [items, setItems] = useState<AwaitingReplyItemResponse[] | null>(null);
  const [error, setError] = useState<unknown>(null);

  const load = useCallback(async () => {
    try {
      setItems(await listNeedsReply());
    } catch (err) {
      setError(err);
    }
  }, []);
  useLiveReload(load);

  const done = async (item: AwaitingReplyItemResponse) => {
    try {
      await markReplyDone(item.conversationId, item.entry.sequence);
      setItems((current) => current?.filter((i) => i.conversationId !== item.conversationId) ?? null);
      onChanged();
    } catch (err) {
      setError(err);
    }
  };

  const place = (item: AwaitingReplyItemResponse) =>
    item.conversationType === 'channel' ? `# ${item.conversationTitle ?? ''}` : item.conversationTitle ?? '';

  return (
    <>
      <p className="cx-muted">{t('activity.needsReply.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {items === null ? (
        error === null && <p className="cx-muted">{t('auth.working')}</p>
      ) : items.length === 0 ? (
        <p className="cx-activity-done">
          <NavIcon name="check" size={18} />
          {t('activity.needsReply.empty')}
        </p>
      ) : (
        <ul className="list-unstyled cx-mention-list mb-0">
          {items.map((item) => (
            <li key={item.conversationId} className="cx-mention-card is-unread">
              <span className="cx-unread-dot" aria-hidden="true" />
              {item.entry.actor && <Avatar user={item.entry.actor} size="sm" />}
              <div className="cx-mention-content">
                <div className="cx-mention-line">
                  <strong>{item.entry.actor?.displayName ?? t('conversations.someone')}</strong>
                  <span className="cx-muted">{t(`activity.needsReply.reason.${item.reason}`)}</span>
                  {item.reason !== 'direct' && <span className="cx-mention-place">{place(item)}</span>}
                  {item.waiting > 1 && <span className="cx-muted">· {t('activity.needsReply.waiting', { count: item.waiting })}</span>}
                  <time className="cx-mention-time" dateTime={item.entry.createdAtUtc} title={formatDateTime(item.entry.createdAtUtc, i18n.language)}>
                    {time(item.entry.createdAtUtc, i18n.language)}
                  </time>
                </div>
                <RichText
                  className="cx-mention-text"
                  text={item.entry.body ?? ''}
                  mentions={me ? { names: [me.displayName], self: me.displayName, everyone: false, here: false } : undefined}
                />
                <div className="cx-mention-actions">
                  <button type="button" className="btn btn-link btn-sm cx-icon-button" onClick={() => navigate(messageHref(item.conversationId, item.entry))}>
                    {t('activity.needsReply.reply')}
                    <NavIcon name="external" size={14} />
                  </button>
                  <button type="button" className="btn btn-link btn-sm" onClick={() => void done(item)}>
                    {t('activity.needsReply.done')}
                  </button>
                </div>
              </div>
            </li>
          ))}
        </ul>
      )}
    </>
  );
}
