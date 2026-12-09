import { Redirect, Stack, router } from 'expo-router';
import { useCallback, useEffect, useState } from 'react';
import { FlatList, Pressable, RefreshControl, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { ConversationSummaryResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { CopyrightNotice, ErrorText, LinkButton } from '@/components';
import { errorText, formatTime, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';

/** The conversation list, most recent first, kept current by realtime updates. */
export default function ConversationsScreen() {
  const { api, realtime, user, signOut, brandingRemoved } = useSession();
  const palette = usePalette();
  const [items, setItems] = useState<ConversationSummaryResponse[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);

  const load = useCallback(async () => {
    if (!api) return;
    try {
      const list = await knockTwice.conversations(api);
      setItems(list.filter((c) => !c.archivedAtUtc).sort((a, b) => (b.pinned ? 1 : 0) - (a.pinned ? 1 : 0) || b.lastActivityAtUtc.localeCompare(a.lastActivityAtUtc)));
      setError(null);
    } catch (err) {
      setError(errorText(err));
    }
  }, [api]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    if (!realtime) return;
    const offMessage = realtime.onMessage(() => void load());
    const offUpdated = realtime.onConversationUpdated(() => void load());
    const offReconnect = realtime.onReconnected(() => void load());
    return () => {
      offMessage();
      offUpdated();
      offReconnect();
    };
  }, [realtime, load]);

  if (!user) return <Redirect href="/" />;

  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen
        options={{
          title: t.chats,
          headerRight: () => <LinkButton title={t.signOut} onPress={() => void signOut().then(() => router.replace('/sign-in'))} />,
        }}
      />
      <ConnectionBanner />
      {error && (
        <View style={{ padding: 12 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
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
        ListEmptyComponent={<Text style={{ color: palette.muted, padding: 24 }}>{items === null ? t.loading : t.noChats}</Text>}
        renderItem={({ item }) => (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={item.unreadCount > 0 ? `${item.title}, ${item.unreadCount}` : item.title}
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
                </Text>
                <Text style={{ color: palette.muted, fontSize: 12 }}>{formatTime(item.lastActivityAtUtc)}</Text>
              </View>
              <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8, marginTop: 2 }}>
                <Text numberOfLines={1} style={{ flex: 1, color: palette.muted }}>
                  {item.lastMessage?.deleted ? t.deleted : item.lastMessage?.excerpt || (item.lastMessage ? t.fileOnly : '')}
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
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}
