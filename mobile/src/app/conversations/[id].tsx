import { Stack, useLocalSearchParams } from 'expo-router';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { FlatList, KeyboardAvoidingView, Platform, Pressable, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { CopyrightNotice, ErrorText, LinkButton } from '@/components';
import { errorText, formatTime, t } from '@/i18n';
import { ConnectionBanner } from '@/realtime/ConnectionBanner';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { inMainTimeline, newClientMessageId, upsertEntry } from '@/timeline';

interface Pending {
  clientMessageId: string;
  body: string;
  failed: boolean;
}

/** One conversation: its history, live updates and a composer that sends each message once. */
export default function ConversationScreen() {
  const { id, title } = useLocalSearchParams<{ id: string; title?: string }>();
  const { api, realtime, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [entries, setEntries] = useState<ConversationEntryResponse[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [draft, setDraft] = useState('');
  const [pending, setPending] = useState<Pending[]>([]);
  const lastRead = useRef(0);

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
        const next = upsertEntry(current, event.entry);
        markRead(next);
        return next;
      });
      if (event.entry.clientMessageId) setPending((p) => p.filter((m) => m.clientMessageId !== event.entry.clientMessageId));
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

  const deliver = async (message: Pending) => {
    if (!api) return;
    setPending((p) => p.map((m) => (m.clientMessageId === message.clientMessageId ? { ...m, failed: false } : m)));
    try {
      const saved = await knockTwice.send(api, id, message.clientMessageId, message.body);
      setEntries((current) => upsertEntry(current, saved));
      setPending((p) => p.filter((m) => m.clientMessageId !== message.clientMessageId));
    } catch (err) {
      setPending((p) => p.map((m) => (m.clientMessageId === message.clientMessageId ? { ...m, failed: true } : m)));
      setError(errorText(err));
    }
  };

  const send = () => {
    const body = draft.trim();
    if (!body) return;
    const message = { clientMessageId: newClientMessageId(), body, failed: false };
    setDraft('');
    setPending((p) => [...p, message]);
    void deliver(message);
  };

  // Newest first for the inverted list.
  const rows = useMemo(() => entries.filter(inMainTimeline).reverse(), [entries]);

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : 'height'} keyboardVerticalOffset={insets.top + 56} style={{ flex: 1 }}>
      <Stack.Screen options={{ title: title ?? t.chats }} />
      <ConnectionBanner />
      {error && (
        <View style={{ paddingHorizontal: 12, paddingTop: 8 }}>
          <ErrorText>{error}</ErrorText>
        </View>
      )}
      <FlatList
        inverted
        data={rows}
        keyExtractor={(e) => e.id}
        contentContainerStyle={{ padding: 12, gap: 8 }}
        ListHeaderComponent={
          <View style={{ gap: 8 }}>
            {pending.map((m) => (
              <Pressable
                key={m.clientMessageId}
                accessibilityRole={m.failed ? 'button' : undefined}
                disabled={!m.failed}
                onPress={() => void deliver(m)}
                style={{ alignSelf: 'flex-end', maxWidth: '85%', padding: 10, borderRadius: 12, backgroundColor: palette.mine, opacity: 0.7 }}
              >
                <Text style={{ color: palette.text }}>{m.body}</Text>
                <Text style={{ color: m.failed ? palette.danger : palette.muted, fontSize: 12, marginTop: 4 }}>{m.failed ? t.notSent : t.sending}</Text>
              </Pressable>
            ))}
          </View>
        }
        ListFooterComponent={cursor ? <LinkButton title={t.olderMessages} onPress={() => void older()} /> : undefined}
        ListEmptyComponent={!loaded ? <Text style={{ color: palette.muted }}>{t.loading}</Text> : undefined}
        renderItem={({ item }) => <Entry entry={item} mine={item.actor?.id === user?.id} />}
      />
      <View style={{ flexDirection: 'row', gap: 8, padding: 8, borderTopWidth: 1, borderTopColor: palette.border }}>
        <TextInput
          accessibilityLabel={t.messagePlaceholder}
          placeholder={t.messagePlaceholder}
          placeholderTextColor={palette.muted}
          value={draft}
          onChangeText={setDraft}
          multiline
          style={{ flex: 1, maxHeight: 120, borderWidth: 1, borderColor: palette.border, borderRadius: 18, paddingHorizontal: 14, paddingVertical: 8, color: palette.text, backgroundColor: palette.surface }}
        />
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={t.send}
          disabled={!draft.trim()}
          onPress={send}
          style={{ justifyContent: 'center', paddingHorizontal: 16, borderRadius: 18, backgroundColor: palette.primary, opacity: draft.trim() ? 1 : 0.5 }}
        >
          <Text style={{ color: palette.onPrimary, fontWeight: '700' }}>{t.send}</Text>
        </Pressable>
      </View>
      <View style={{ paddingBottom: insets.bottom }}>
        <CopyrightNotice hidden={brandingRemoved} />
      </View>
    </KeyboardAvoidingView>
  );
}

function Entry({ entry, mine }: { entry: ConversationEntryResponse; mine: boolean }) {
  const palette = usePalette();
  if (entry.kind !== 'message') {
    return <Text style={{ color: palette.muted, fontSize: 12, textAlign: 'center' }}>{entry.text ?? t.event}</Text>;
  }
  const files = entry.attachments?.length ?? 0;
  return (
    <View style={{ alignSelf: mine ? 'flex-end' : 'flex-start', maxWidth: '85%', padding: 10, borderRadius: 12, backgroundColor: mine ? palette.mine : palette.surface }}>
      {!mine && <Text style={{ color: palette.primary, fontWeight: '700', marginBottom: 2 }}>{entry.actor?.displayName ?? t.someone}</Text>}
      {entry.deletedAtUtc ? (
        <Text style={{ color: palette.muted, fontStyle: 'italic' }}>{t.deleted}</Text>
      ) : (
        <>
          {!!entry.body && <Text style={{ color: palette.text, fontSize: 16 }} selectable>{entry.body}</Text>}
          {files > 0 && <Text style={{ color: palette.muted, marginTop: 4 }}>{t.files(files)}</Text>}
        </>
      )}
      <Text style={{ color: palette.muted, fontSize: 11, marginTop: 4, alignSelf: 'flex-end' }}>
        {formatTime(entry.createdAtUtc)}
        {entry.editedAtUtc && !entry.deletedAtUtc ? ` · ${t.edited}` : ''}
      </Text>
    </View>
  );
}
