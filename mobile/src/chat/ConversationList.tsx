import { Redirect, Stack, router, useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { FlatList, Pressable, RefreshControl, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { ConversationSummaryResponse } from '@contracts';
import { chatList, conversationDrafts } from '@/activity';
import { knockTwice, type DraftResponse } from '@/api/knockTwice';
import { CopyrightNotice, ErrorText, LinkButton, PrimaryButton } from '@/components';
import { contactText, errorText, formatTime, t } from '@/i18n';
import { incomingRequests } from '@/people';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';

/**
 * The conversation list, most recent first, kept current by realtime updates. Shows each
 * conversation's draft and messages still waiting to be sent (Phase 73). With `archive` it lists
 * the person's own archive instead (Phase 77).
 */
export function ConversationList({ archive = false }: { archive?: boolean }) {
  const { api, realtime, user, store, outbox, brandingRemoved } = useSession();
  const palette = usePalette();
  const [items, setItems] = useState<ConversationSummaryResponse[] | null>(null);
  const [serverDrafts, setServerDrafts] = useState<DraftResponse[]>([]);
  const [mentions, setMentions] = useState(0);
  const [requests, setRequests] = useState(0);
  const [archivedCount, setArchivedCount] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const [storeVersion, setStoreVersion] = useState(0);

  useEffect(() => store?.subscribe(() => setStoreVersion((n) => n + 1)), [store]);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const drafts = useMemo(() => conversationDrafts(serverDrafts, store), [serverDrafts, store, storeVersion]);

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const list = await knockTwice.conversations(api);
      setItems(chatList(list, archive));
      setArchivedCount(chatList(list, true).length);
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
    // Optional extras: a failure leaves the list as it is.
    knockTwice.drafts(api).then(setServerDrafts, () => undefined);
    knockTwice.unreadMentions(api).then(setMentions, () => undefined);
    knockTwice.contactRequests(api).then((all) => setRequests(incomingRequests(all).length), () => undefined);
  }, [api, archive]);

  // A message from the outbox went out (for example, when the app started again).
  useEffect(() => outbox?.onDelivered(() => void load()), [outbox, load]);

  // On opening and on coming back from a conversation (its draft and unread count changed).
  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );

  useEffect(() => {
    if (!realtime) return;
    const offMessage = realtime.onMessage(() => void load());
    const offUpdated = realtime.onConversationUpdated(() => void load());
    const offContacts = realtime.onContactsChanged(() => void load());
    const offReconnect = realtime.onReconnected(() => void load());
    return () => {
      offMessage();
      offUpdated();
      offContacts();
      offReconnect();
    };
  }, [realtime, load]);

  if (!user) return <Redirect href="/" />;
  const unsent = (conversationId: string) => store?.outbox(conversationId).length ?? 0;

  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen
        options={{
          title: archive ? t.archiveTitle : t.chats,
          headerRight: archive ? undefined : () => <LinkButton title={t.settings} onPress={() => router.push('/settings')} />,
        }}
      />
      <ConnectionBanner />
      {archive && <Text style={{ color: palette.muted, paddingHorizontal: 16, paddingVertical: 10 }}>{t.archiveHint}</Text>}
      {!archive && (
      <View style={{ flexDirection: 'row', gap: 8, paddingHorizontal: 12, paddingVertical: 8, borderBottomWidth: 1, borderBottomColor: palette.border }}>
        <Pressable
          accessibilityRole="search"
          accessibilityLabel={t.search}
          onPress={() => router.push('/search')}
          style={{ flex: 1, justifyContent: 'center', borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 9, backgroundColor: palette.surface }}
        >
          <Text numberOfLines={1} style={{ color: palette.muted }}>
            {t.search}
          </Text>
        </Pressable>
        <CountButton
          title={contactText('title')}
          count={requests}
          onPress={() => router.push(requests > 0 ? { pathname: '/contacts', params: { tab: 'requests' } } : '/contacts')}
        />
        <CountButton title={t.activity} count={mentions} onPress={() => router.push('/activity')} />
      </View>
      )}
      {error && (
        <View style={{ padding: 12 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      <View style={{ flex: 1 }}>
      <FlatList
        data={items ?? []}
        keyExtractor={(c) => c.id}
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={() => {
              setRefreshing(true);
              void load().finally(() => setRefreshing(false));
            }}
          />
        }
        contentContainerStyle={archive ? undefined : { paddingBottom: 76 }}
        ListEmptyComponent={
          <View style={{ padding: 24, gap: 16 }}>
            <Text style={{ color: palette.muted }}>{items === null ? t.loading : archive ? t.archiveEmpty : t.noChats}</Text>
            {items !== null && !archive && <PrimaryButton title={t.newChat} onPress={() => router.push('/contacts')} />}
          </View>
        }
        ListFooterComponent={
          !archive && archivedCount > 0 ? (
            <View style={{ alignItems: 'center', paddingVertical: 8 }}>
              <LinkButton title={t.archiveLink(archivedCount)} onPress={() => router.push('/conversations/archived')} />
            </View>
          ) : undefined
        }
        renderItem={({ item }) => (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={[item.title, item.partnerRoom && t.partnerRoom, item.unreadCount > 0 && item.unreadCount].filter(Boolean).join(', ')}
            onPress={() => router.push({ pathname: '/conversations/[id]', params: { id: item.id, title: item.title } })}
            style={({ pressed }) => ({
              flexDirection: 'row',
              gap: 12,
              paddingHorizontal: 16,
              paddingVertical: 12,
              borderBottomWidth: 1,
              borderBottomColor: palette.border,
              backgroundColor: pressed ? palette.surface : palette.bg,
            })}
          >
            <View style={{ flex: 1, minWidth: 0 }}>
              <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
                <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.text, fontSize: 16, fontWeight: item.unreadCount > 0 ? '700' : '500' }}>
                  {item.title}
                  {item.partnerRoom && <Text style={{ color: palette.primary, fontSize: 12, fontWeight: '600' }}>{`  ${t.partnerRoom}`}</Text>}
                </Text>
                <Text style={{ color: palette.muted, fontSize: 12 }}>{formatTime(item.lastActivityAtUtc)}</Text>
              </View>
              <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8, marginTop: 2 }}>
                <Text numberOfLines={1} style={{ flex: 1, color: palette.muted }}>
                  {unsent(item.id) > 0 ? (
                    <Text style={{ color: palette.danger }}>{t.unsentCount(unsent(item.id))}</Text>
                  ) : drafts.has(item.id) ? (
                    <>
                      <Text style={{ color: palette.danger, fontWeight: '600' }}>{t.draft}: </Text>
                      {drafts.get(item.id)!.replace(/\s+/g, ' ')}
                    </>
                  ) : item.lastMessage?.deleted ? (
                    t.deleted
                  ) : (
                    item.lastMessage?.excerpt || (item.lastMessage ? t.fileOnly : '')
                  )}
                </Text>
                {item.unreadCount > 0 && (
                  <View style={{ minWidth: 22, paddingHorizontal: 6, borderRadius: 11, backgroundColor: palette.primary, alignItems: 'center' }}>
                    <Text style={{ color: palette.onPrimary, fontSize: 12, fontWeight: '700' }}>{item.unreadCount}</Text>
                  </View>
                )}
              </View>
            </View>
          </Pressable>
        )}
      />
      {!archive && (items?.length ?? 0) > 0 && (
          <Pressable
            accessibilityRole="button"
            onPress={() => router.push('/contacts')}
            style={({ pressed }) => ({
              position: 'absolute',
              right: 16,
              bottom: 16,
              paddingHorizontal: 20,
              paddingVertical: 14,
              borderRadius: 26,
              backgroundColor: palette.primary,
              opacity: pressed ? 0.85 : 1,
              elevation: 4,
            })}
          >
            <Text style={{ color: palette.onPrimary, fontWeight: '700' }}>{t.newChat}</Text>
          </Pressable>
      )}
      </View>
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}

/** A button beside the search field, with a count when something waits there. */
function CountButton({ title, count, onPress }: { title: string; count: number; onPress: () => void }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={count > 0 ? `${title}, ${count}` : title}
      onPress={onPress}
      style={{ flexDirection: 'row', alignItems: 'center', gap: 6, paddingHorizontal: 12, borderRadius: 10, borderWidth: 1, borderColor: palette.border }}
    >
      <Text style={{ color: palette.primary, fontWeight: '600' }}>{title}</Text>
      {count > 0 && (
        <View style={{ minWidth: 20, paddingHorizontal: 5, borderRadius: 10, backgroundColor: palette.primary, alignItems: 'center' }}>
          <Text style={{ color: palette.onPrimary, fontSize: 12, fontWeight: '700' }}>{count}</Text>
        </View>
      )}
    </Pressable>
  );
}
