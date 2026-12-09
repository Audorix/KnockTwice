import { Redirect, router, Stack, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { FlatList, Pressable, RefreshControl, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { AwaitingReplyItemResponse, ConversationSummaryResponse, MentionItemResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { unreadConversations } from '@/activity';
import { CopyrightNotice, ErrorText, LinkButton } from '@/components';
import { errorText, formatTime, t } from '@/i18n';
import { conversationName, excerpt, messageTarget } from '@/search';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

type Tab = 'mentions' | 'unread' | 'replies';

interface Lists {
  mentions: MentionItemResponse[];
  mentionsCursor: string | null;
  unreadMentions: number;
  unread: ConversationSummaryResponse[];
  replies: AwaitingReplyItemResponse[];
}

/**
 * Activity (the web app's Phases 17 and 65): mentions of you, conversations with unread messages,
 * and what is waiting for your reply. Kept current by realtime updates.
 */
export default function ActivityScreen() {
  const { api, realtime, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const [tab, setTab] = useState<Tab>('mentions');
  const [lists, setLists] = useState<Lists | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const [mentions, unreadMentions, conversations, replies] = await Promise.all([
        knockTwice.mentions(api),
        knockTwice.unreadMentions(api),
        knockTwice.conversations(api),
        knockTwice.needsReply(api),
      ]);
      setLists({ mentions: mentions.items, mentionsCursor: mentions.hasMore ? mentions.nextCursor : null, unreadMentions, unread: unreadConversations(conversations), replies });
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api]);

  // On opening and on coming back from a conversation (reading it changes all three lists).
  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );

  // New messages, reads on other devices and reconnects: reload shortly after.
  useEffect(() => {
    if (!realtime) return;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const soon = () => {
      clearTimeout(timer);
      timer = setTimeout(() => void load(), 500);
    };
    const offs = [realtime.onMessage(soon), realtime.onConversationUpdated(soon), realtime.onReconnected(soon)];
    return () => {
      clearTimeout(timer);
      offs.forEach((off) => off());
    };
  }, [realtime, load]);

  const olderMentions = async () => {
    if (!api || !lists?.mentionsCursor) return;
    try {
      const page = await knockTwice.mentions(api, lists.mentionsCursor);
      setLists((current) =>
        current && {
          ...current,
          mentions: [...current.mentions, ...page.items.filter((i) => !current.mentions.some((m) => m.entry.id === i.entry.id))],
          mentionsCursor: page.hasMore ? page.nextCursor : null,
        },
      );
    } catch (err) {
      setError(errorText(err));
    }
  };

  const act = async (action: () => Promise<unknown>) => {
    try {
      await action();
      await load();
    } catch (err) {
      setError(errorText(err));
    }
  };

  const markRead = (items: readonly ConversationSummaryResponse[]) =>
    act(() => Promise.all(items.map((c) => knockTwice.markRead(api!, c.id, c.lastSequence))));

  if (!user) return <Redirect href="/" />;

  const tabs: { key: Tab; label: string; count: number }[] = [
    { key: 'mentions', label: t.mentions, count: lists?.unreadMentions ?? 0 },
    { key: 'unread', label: t.unread, count: lists?.unread.length ?? 0 },
    { key: 'replies', label: t.needsReply, count: lists?.replies.length ?? 0 },
  ];

  const row = { paddingHorizontal: 16, paddingVertical: 12, gap: 4, borderBottomWidth: 1, borderBottomColor: palette.border };
  const dot = (on: boolean) => (on ? <View style={{ width: 8, height: 8, borderRadius: 4, backgroundColor: palette.primary, marginTop: 6 }} /> : <View style={{ width: 8 }} />);
  const empty = (text: string) => <Text style={{ color: palette.muted, padding: 16 }}>{lists === null ? t.loading : text}</Text>;
  const refresh = (
    <RefreshControl
      refreshing={refreshing}
      onRefresh={() => {
        setRefreshing(true);
        void load().finally(() => setRefreshing(false));
      }}
    />
  );

  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen
        options={{
          title: t.activity,
          headerRight: () =>
            tab === 'unread' && (lists?.unread.length ?? 0) > 0 ? <LinkButton title={t.markAllRead} onPress={() => void markRead(lists!.unread)} /> : null,
        }}
      />
      <View accessibilityRole="tablist" style={{ flexDirection: 'row', borderBottomWidth: 1, borderBottomColor: palette.border }}>
        {tabs.map((x) => (
          <Pressable
            key={x.key}
            accessibilityRole="tab"
            accessibilityState={{ selected: tab === x.key }}
            accessibilityLabel={x.count > 0 ? `${x.label}, ${x.count}` : x.label}
            onPress={() => setTab(x.key)}
            style={{ flex: 1, alignItems: 'center', paddingVertical: 12, borderBottomWidth: 2, borderBottomColor: tab === x.key ? palette.primary : 'transparent' }}
          >
            <Text numberOfLines={1} style={{ color: tab === x.key ? palette.primary : palette.text, fontWeight: '600' }}>
              {x.label}
              {x.count > 0 ? ` ${x.count}` : ''}
            </Text>
          </Pressable>
        ))}
      </View>
      {error && (
        <View style={{ padding: 12 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}

      {tab === 'mentions' && (
        <FlatList
          data={lists?.mentions ?? []}
          keyExtractor={(m) => m.entry.id}
          refreshControl={refresh}
          ListEmptyComponent={empty(t.mentionsEmpty)}
          ListFooterComponent={lists?.mentionsCursor ? <LinkButton title={t.loadMore} onPress={() => void olderMentions()} /> : undefined}
          renderItem={({ item }) => (
            <Pressable accessibilityRole="button" onPress={() => router.push(messageTarget(item.conversationId, item.entry))} style={[row, { flexDirection: 'row', gap: 10 }]}>
              {dot(item.unread)}
              <View style={{ flex: 1, gap: 4 }}>
                <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
                  <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.text }}>
                    <Text style={{ fontWeight: '700' }}>{item.entry.actor?.displayName ?? t.someone}</Text>
                    <Text style={{ color: palette.muted }}>
                      {' · '}
                      {item.conversationType === 'direct' ? t.directMessage : conversationName({ type: item.conversationType as ConversationSummaryResponse['type'], title: item.conversationTitle ?? '', counterpart: null })}
                      {item.entry.threadRootId ? ` · ${t.inThread}` : ''}
                    </Text>
                  </Text>
                  <Text style={{ color: palette.muted, fontSize: 12 }}>{formatTime(item.entry.createdAtUtc)}</Text>
                </View>
                <Text numberOfLines={3} style={{ color: palette.text }}>
                  {item.entry.deletedAtUtc ? t.deleted : excerpt(item.entry.body ?? '', [])}
                </Text>
              </View>
            </Pressable>
          )}
        />
      )}

      {tab === 'unread' && (
        <FlatList
          data={lists?.unread ?? []}
          keyExtractor={(c) => c.id}
          refreshControl={refresh}
          ListEmptyComponent={empty(t.unreadEmpty)}
          renderItem={({ item }) => {
            const author = item.lastMessage?.author;
            return (
              <Pressable
                accessibilityRole="button"
                onPress={() => router.push({ pathname: '/conversations/[id]', params: { id: item.id, title: item.title } })}
                style={[row, { flexDirection: 'row', gap: 10 }]}
              >
                {dot(true)}
                <View style={{ flex: 1, gap: 4 }}>
                  <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
                    <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.text, fontWeight: '700' }}>
                      {conversationName(item)}
                      {item.muted ? <Text style={{ color: palette.muted, fontWeight: '400' }}> · {t.muted}</Text> : null}
                    </Text>
                    <Text style={{ color: palette.muted, fontSize: 12 }}>{formatTime(item.lastActivityAtUtc)}</Text>
                  </View>
                  <Text style={{ color: palette.primary, fontSize: 13 }}>{t.unreadMessages(item.unreadCount)}</Text>
                  {item.lastMessage && (
                    <Text numberOfLines={2} style={{ color: palette.muted }}>
                      {author && item.type !== 'direct' ? `${author.displayName}: ` : ''}
                      {item.lastMessage.deleted ? t.deleted : item.lastMessage.excerpt || t.fileOnly}
                    </Text>
                  )}
                  <View style={{ alignSelf: 'flex-start' }}>
                    <LinkButton title={t.markRead} onPress={() => void markRead([item])} />
                  </View>
                </View>
              </Pressable>
            );
          }}
        />
      )}

      {tab === 'replies' && (
        <FlatList
          data={lists?.replies ?? []}
          keyExtractor={(r) => r.conversationId}
          refreshControl={refresh}
          ListHeaderComponent={<Text style={{ color: palette.muted, paddingHorizontal: 16, paddingTop: 12 }}>{t.needsReplyHint}</Text>}
          ListEmptyComponent={empty(t.needsReplyEmpty)}
          renderItem={({ item }) => (
            <View style={[row, { flexDirection: 'row', gap: 10 }]}>
              {dot(true)}
              <View style={{ flex: 1, gap: 4 }}>
                <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
                  <Text numberOfLines={2} style={{ flexShrink: 1, color: palette.text }}>
                    <Text style={{ fontWeight: '700' }}>{item.entry.actor?.displayName ?? t.someone}</Text>
                    <Text style={{ color: palette.muted }}> {t.reason[item.reason] ?? ''}</Text>
                    {item.reason !== 'direct' && (
                      <Text style={{ fontWeight: '600' }}>
                        {' '}
                        {conversationName({ type: item.conversationType as ConversationSummaryResponse['type'], title: item.conversationTitle ?? '', counterpart: null })}
                      </Text>
                    )}
                    {item.waiting > 1 && <Text style={{ color: palette.muted }}> · {t.waiting(item.waiting)}</Text>}
                  </Text>
                  <Text style={{ color: palette.muted, fontSize: 12 }}>{formatTime(item.entry.createdAtUtc)}</Text>
                </View>
                <Text numberOfLines={3} style={{ color: palette.text }}>
                  {excerpt(item.entry.body ?? '', [])}
                </Text>
                <View style={{ flexDirection: 'row', gap: 4 }}>
                  <LinkButton title={t.reply} onPress={() => router.push(messageTarget(item.conversationId, item.entry))} />
                  <LinkButton title={t.replyDone} onPress={() => void act(() => knockTwice.markReplyDone(api!, item.conversationId, item.entry.sequence))} />
                </View>
              </View>
            </View>
          )}
        />
      )}

      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}
