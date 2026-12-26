import { router } from 'expo-router';
import { useCallback, useEffect, useMemo, useState, type Dispatch, type SetStateAction } from 'react';
import type { ConversationEntryResponse, ConversationSummaryResponse, MessageAttachmentResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { openAttachment } from '@/files';
import { errorText, t } from '@/i18n';
import { useSession } from '@/session';
import type { BubbleActions } from './MessageBubble';
import type { MessageActionHandlers } from './MessageActions';
import { canPinIn, hasReacted, withReactions } from './rules';
import { useTranscriber } from './useTranscriber';
import { useTranslator } from './useTranslator';

/**
 * What a message can do in a conversation or thread screen: open files, react, pin for everyone
 * translate and open its thread. Live reaction changes update the entries too.
 */
export function useMessageTools(
  conversationId: string,
  entries: readonly ConversationEntryResponse[],
  setEntries: Dispatch<SetStateAction<ConversationEntryResponse[]>>,
  setError: (message: string | null) => void,
  options: { inThread?: boolean; alwaysVisible?: string } = {},
) {
  const { api, realtime, user } = useSession();
  const [conversation, setConversation] = useState<ConversationSummaryResponse | null>(null);
  const [pinnedFileIds, setPinnedFileIds] = useState<ReadonlySet<string>>(new Set());
  const [selected, setSelected] = useState<ConversationEntryResponse | null>(null);
  const canPin = canPinIn(conversation);

  const refreshFilePins = useCallback(async () => {
    if (!api) return;
    const pins = await knockTwice.filePins(api, conversationId).catch(() => null);
    if (pins) setPinnedFileIds(new Set(pins.map((p) => p.file.file.id)));
  }, [api, conversationId]);

  useEffect(() => {
    if (!api) return;
    knockTwice.detail(api, conversationId).then((d) => setConversation(d.conversation), () => undefined);
    void refreshFilePins();
  }, [api, conversationId, refreshFilePins]);

  useEffect(() => {
    if (!realtime) return;
    return realtime.onReaction((event) => {
      if (event.conversationId === conversationId) setEntries((list) => withReactions(list, event.messageId, event.reactions));
    });
  }, [realtime, conversationId, setEntries]);

  const fail = useCallback((err: unknown) => setError(errorText(err)), [setError]);

  const translation = useTranslator(conversationId, entries, fail, options.alwaysVisible);
  const { translator } = translation;
  const transcription = useTranscriber(conversationId, entries);

  const toggleReaction = useCallback(
    (entry: ConversationEntryResponse, emoji: string) => {
      if (!api) return;
      const reacted = !hasReacted(entry.reactions, emoji, user?.id);
      knockTwice.setReaction(api, conversationId, entry.id, emoji, reacted).then((reactions) => setEntries((list) => withReactions(list, entry.id, reactions)), fail);
    },
    [api, conversationId, user?.id, setEntries, fail],
  );

  const togglePin = useCallback(
    (entry: ConversationEntryResponse) => {
      if (!api) return;
      const pinned = !entry.pinned;
      knockTwice.setPinned(api, conversationId, entry.id, pinned).then(() => setEntries((list) => list.map((e) => (e.id === entry.id ? { ...e, pinned } : e))), fail);
    },
    [api, conversationId, setEntries, fail],
  );

  const toggleFilePin = useCallback(
    (file: MessageAttachmentResponse) => {
      if (!api) return;
      knockTwice.setFilePinned(api, conversationId, file.id, !pinnedFileIds.has(file.id)).then(() => void refreshFilePins(), fail);
    },
    [api, conversationId, pinnedFileIds, refreshFilePins, fail],
  );

  const openThread = useCallback(
    (entry: ConversationEntryResponse) => router.push({ pathname: '/conversations/[id]/thread/[messageId]', params: { id: conversationId, messageId: entry.id } }),
    [conversationId],
  );

  const bubble: BubbleActions = useMemo(
    () => ({
      contentUrl: (attachmentId) => api?.url(knockTwice.contentPath(attachmentId)) ?? '',
      openFile: (file) => {
        if (api) openAttachment(api, file, t.openWith).catch(fail);
      },
      toggleReaction,
      showActions: setSelected,
      translation: (entry) => translator.find(entry),
      transcription,
      ...(options.inThread ? {} : { openThread }),
      ...(conversation ? { conversationType: conversation.type } : {}),
    }),
    [api, fail, toggleReaction, openThread, options.inThread, conversation, translator, transcription],
  );

  const handlers: MessageActionHandlers = {
    toggleReaction,
    ...(options.inThread ? {} : { openThread }),
    ...(selected && translator.canTranslate(selected) && !translator.find(selected)?.text ? { translate: { language: translator.language, run: translation.translate } } : {}),
    ...(canPin ? { togglePin, toggleFilePin } : {}),
  };

  return { translation, conversation, canPin, bubble, handlers, pinnedFileIds, selected, closeActions: () => setSelected(null), userId: user?.id };
}
