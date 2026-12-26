import { router, Stack, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { FlatList, KeyboardAvoidingView, Platform, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { Composer } from '@/chat/Composer';
import { MessageActions } from '@/chat/MessageActions';
import { MessageBubble } from '@/chat/MessageBubble';
import { useMessageTools } from '@/chat/useMessageTools';
import { TranslateButton, TranslationNote } from '@/chat/useTranslator';
import { CopyrightNotice, ErrorText, LinkButton } from '@/components';
import { errorText, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { inMainTimeline, receiveEntry, upsertEntry } from '@/timeline';

/**
 * One conversation: its history, live updates, files, reactions, threads and pins. Opened from
 * search or Activity with `messageId`, it loads older pages until that message is there, then
 * shows it highlighted.
 */
export default function ConversationScreen() {
  const { id, title, messageId } = useLocalSearchParams<{ id: string; title?: string; messageId?: string }>();
  const { api, realtime, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [entries, setEntries] = useState<ConversationEntryResponse[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const lastRead = useRef(0);
  const tools = useMessageTools(id, entries, setEntries, setError);
  const list = useRef<FlatList<ConversationEntryResponse>>(null);
  const jump = useRef<{ message: string; tries: number } | null>(messageId ? { message: messageId, tries: 0 } : null);
  const [highlight, setHighlight] = useState<string | null>(null);

  const markRead = useCallback(
    (list: readonly ConversationEntryResponse[]) => {
      const last = list.at(-1)?.sequence ?? 0;
      if (!api || last <= lastRead.current) return;
      lastRead.current = last;
      void knockTwice.markRead(api, id, last).catch(() => undefined);
    },
    [api, id],
  );

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const page = await knockTwice.history(api, id);
      setEntries((current) => {
        const merged = page.items.reduce(upsertEntry, current.filter((e) => e.sequence < (page.items[0]?.sequence ?? Infinity)));
        markRead(merged);
        return merged;
      });
      setCursor((current) => (loaded ? current : page.hasMore ? page.nextCursor : null));
      setLoaded(true);
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api, id, loaded, markRead]);

  useEffect(() => {
    void load();
    // Only on open; later changes arrive through realtime.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [api, id]);

  useEffect(() => {
    if (!realtime) return;
    void realtime.join(id);
    const offMessage = realtime.onMessage((_type, event) => {
      if (event.conversationId !== id) return;
      setEntries((current) => {
        const next = receiveEntry(current, event.entry);
        markRead(next);
        return next;
      });
    });
    const offReconnect = realtime.onReconnected(() => void load());
    return () => {
      offMessage();
      offReconnect();
      void realtime.leave(id);
    };
  }, [realtime, id, load, markRead]);

  const older = async () => {
    if (!api || !cursor) return;
    try {
      const page = await knockTwice.history(api, id, cursor);
      setEntries((current) => page.items.reduce(upsertEntry, current));
      setCursor(page.hasMore ? page.nextCursor : null);
    } catch (err) {
      setError(errorText(err));
    }
  };

  // The person's own archive (Phase 77): the conversation moves between the two lists.
  const toggleArchived = async () => {
    if (!api || !tools.conversation) return;
    try {
      await knockTwice.setArchived(api, id, !tools.conversation.personallyArchived);
      if (router.canGoBack()) router.back();
      else router.replace('/conversations');
    } catch (err) {
      setError(errorText(err));
    }
  };

  // Newest first for the inverted list.
  const rows = useMemo(() => entries.filter(inMainTimeline).reverse(), [entries]);

  // Loads older pages until the target message is there (at most 30 pages), then scrolls to it.
  useEffect(() => {
    const target = jump.current;
    if (!target || !loaded) return;
    const index = rows.findIndex((e) => e.id === target.message);
    if (index >= 0) {
      jump.current = null;
      setHighlight(target.message);
      requestAnimationFrame(() => list.current?.scrollToIndex({ index, viewPosition: 0.5, animated: true }));
      const timer = setTimeout(() => setHighlight(null), 4000);
      return () => clearTimeout(timer);
    }
    if (cursor && target.tries < 30) {
      target.tries++;
      void older();
    } else if (!cursor) {
      jump.current = null;
      setError(t.messageGone);
    }
    return undefined;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [rows, loaded, cursor]);
  const onSaved = useCallback((entry: ConversationEntryResponse) => setEntries((current) => receiveEntry(current, entry)), []);
  const knownClientIds = useMemo(() => new Set(entries.map((e) => e.clientMessageId).filter((c): c is string => !!c)), [entries]);

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen
        options={{
          title: title ?? tools.conversation?.title ?? t.chats,
          headerRight: () => (
            <View style={{ flexDirection: 'row', gap: 4 }}>
              {tools.conversation && tools.conversation.type !== 'website' && <TranslateButton {...tools.translation} />}
              {tools.conversation && tools.conversation.type !== 'website' && (
                <LinkButton title={tools.conversation.personallyArchived ? t.archiveRestore : t.archiveAdd} onPress={() => void toggleArchived()} />
              )}
              <LinkButton title={t.pins} onPress={() => router.push({ pathname: '/conversations/[id]/pins', params: { id } })} />
            </View>
          ),
        }}
      />
      <ConnectionBanner />
      {error && (
        <View style={{ paddingHorizontal: 12, paddingTop: 8 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      {tools.conversation?.partnerRoom && (
        <Text style={{ color: palette.muted, fontSize: 12, paddingHorizontal: 12, paddingTop: 6 }}>{t.partnerRoomNotice}</Text>
      )}
      <TranslationNote {...tools.translation} />
      <FlatList
        ref={list}
        inverted
        onViewableItemsChanged={tools.translation.onViewableItemsChanged}
        onScrollToIndexFailed={(info) => {
          // Rows have different heights: get close first, then try again once they are measured.
          list.current?.scrollToOffset({ offset: info.averageItemLength * info.index, animated: false });
          setTimeout(() => list.current?.scrollToIndex({ index: info.index, viewPosition: 0.5, animated: true }), 100);
        }}
        data={rows}
        keyExtractor={(e) => e.id}
        contentContainerStyle={{ padding: 12, gap: 8 }}
        ListFooterComponent={cursor ? <LinkButton title={t.olderMessages} onPress={() => void older()} /> : undefined}
        ListEmptyComponent={!loaded ? <Text style={{ color: palette.muted }}>{t.loading}</Text> : undefined}
        renderItem={({ item }) => (
          <MessageBubble entry={item} mine={item.actor?.id === tools.userId} userId={tools.userId} actions={tools.bubble} highlighted={item.id === highlight} />
        )}
      />
      <Composer
        conversationId={id}
        knownClientIds={knownClientIds}
        onSaved={onSaved}
        onError={setError}
      />
      <View style={{ paddingBottom: insets.bottom }}>
        <CopyrightNotice hidden={brandingRemoved} />
      </View>
      <MessageActions entry={tools.selected} userId={tools.userId} pinnedFileIds={tools.pinnedFileIds} handlers={tools.handlers} onClose={tools.closeActions} />
    </KeyboardAvoidingView>
  );
}
