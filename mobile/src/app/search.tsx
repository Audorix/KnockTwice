import { Redirect, router, Stack } from 'expo-router';
import { useEffect, useRef, useState } from 'react';
import { FlatList, Pressable, Text, TextInput, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import type { SearchResultResponse } from '@contracts';
import { knockTwice } from '@/api/knockTwice';
import { CopyrightNotice, ErrorText, LinkButton } from '@/components';
import { errorText, formatTime, t } from '@/i18n';
import { conversationName, excerpt, highlight, messageTarget, queryTerms, searchable } from '@/search';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

type Scope = 'all' | 'messages' | 'files';
const scopes: { key: Scope; label: string }[] = [
  { key: 'all', label: t.searchAll },
  { key: 'messages', label: t.searchMessages },
  { key: 'files', label: t.searchFiles },
];

/** Search across your conversations (the server's Phase 14 search), newest first. */
export default function SearchScreen() {
  const { api, user, brandingRemoved } = useSession();
  const palette = usePalette();
  const [query, setQuery] = useState('');
  const [scope, setScope] = useState<Scope>('all');
  const [results, setResults] = useState<SearchResultResponse[] | null>(null);
  const [cursor, setCursor] = useState<string | null>(null);
  const [searched, setSearched] = useState('');
  const [error, setError] = useState<string | null>(null);
  const request = useRef(0);
  const loadingMore = useRef(false);

  const hasFiles = scope === 'all' ? undefined : scope === 'files';

  // Searches a moment after typing stops; an older answer never replaces a newer one.
  useEffect(() => {
    const text = query.trim();
    const mine = ++request.current;
    if (!api || !searchable(text)) {
      setResults(null);
      setCursor(null);
      return;
    }
    const timer = setTimeout(() => {
      knockTwice.search(api, text, hasFiles === undefined ? {} : { hasFiles }).then(
        (page) => {
          if (mine !== request.current) return;
          setResults(page.items);
          setCursor(page.nextCursor);
          setSearched(text);
          setError(null);
        },
        (err) => {
          if (mine === request.current) setError(errorText(err));
        },
      );
    }, 300);
    return () => clearTimeout(timer);
  }, [api, query, hasFiles]);

  const more = async () => {
    if (!api || !cursor || loadingMore.current) return;
    loadingMore.current = true;
    const mine = request.current;
    try {
      const page = await knockTwice.search(api, searched, { ...(hasFiles === undefined ? {} : { hasFiles }), cursor });
      if (mine !== request.current) return;
      setResults((current) => [...(current ?? []), ...page.items.filter((i) => !current?.some((c) => c.message.id === i.message.id))]);
      setCursor(page.nextCursor);
    } catch (err) {
      setError(errorText(err));
    } finally {
      loadingMore.current = false;
    }
  };

  if (!user) return <Redirect href="/" />;
  const terms = queryTerms(searched);

  return (
    <View style={{ flex: 1 }}>
      <Stack.Screen options={{ title: t.search }} />
      <View style={{ padding: 12, gap: 10, borderBottomWidth: 1, borderBottomColor: palette.border }}>
        <TextInput
          accessibilityLabel={t.search}
          placeholder={t.searchPlaceholder}
          placeholderTextColor={palette.muted}
          value={query}
          onChangeText={setQuery}
          autoFocus
          autoCorrect={false}
          returnKeyType="search"
          style={{ borderWidth: 1, borderColor: palette.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, color: palette.text, backgroundColor: palette.surface }}
        />
        <View accessibilityRole="tablist" style={{ flexDirection: 'row', gap: 8 }}>
          {scopes.map((s) => (
            <Pressable
              key={s.key}
              accessibilityRole="tab"
              accessibilityState={{ selected: scope === s.key }}
              onPress={() => setScope(s.key)}
              style={{ paddingHorizontal: 14, paddingVertical: 6, borderRadius: 16, borderWidth: 1, borderColor: scope === s.key ? palette.primary : palette.border, backgroundColor: scope === s.key ? palette.primary : palette.bg }}
            >
              <Text style={{ color: scope === s.key ? palette.onPrimary : palette.text, fontWeight: '600' }}>{s.label}</Text>
            </Pressable>
          ))}
        </View>
        {error && <ErrorText>{error}</ErrorText>}
      </View>
      <FlatList
        data={results ?? []}
        keyExtractor={(r) => r.message.id}
        keyboardShouldPersistTaps="handled"
        onEndReached={() => void more()}
        onEndReachedThreshold={0.5}
        ListEmptyComponent={
          <Text style={{ color: palette.muted, padding: 16 }}>{results === null ? t.searchHint : t.noResults(searched)}</Text>
        }
        ListFooterComponent={cursor ? <LinkButton title={t.loadMore} onPress={() => void more()} /> : undefined}
        renderItem={({ item }) => {
          const m = item.message;
          const files = m.attachments ?? [];
          const text = m.body ? excerpt(m.body, terms) : '';
          return (
            <Pressable
              accessibilityRole="button"
              onPress={() => router.push(messageTarget(item.conversation.id, m))}
              style={({ pressed }) => ({ paddingHorizontal: 16, paddingVertical: 12, gap: 4, borderBottomWidth: 1, borderBottomColor: palette.border, backgroundColor: pressed ? palette.surface : palette.bg })}
            >
              <View style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
                <Text numberOfLines={1} style={{ flexShrink: 1, color: palette.text, fontWeight: '700' }}>
                  {conversationName(item.conversation)}
                  {m.threadRootId ? <Text style={{ color: palette.muted, fontWeight: '400' }}> · {t.inThread}</Text> : null}
                </Text>
                <Text style={{ color: palette.muted, fontSize: 12 }}>{formatTime(m.createdAtUtc)}</Text>
              </View>
              <Text style={{ color: palette.muted, fontSize: 13 }}>{m.actor?.displayName ?? t.someone}</Text>
              {!!text && (
                <Text numberOfLines={3} style={{ color: palette.text }}>
                  {highlight(text, terms).map((part, i) =>
                    part.match ? (
                      <Text key={i} style={{ fontWeight: '700', backgroundColor: palette.mine }}>
                        {part.text}
                      </Text>
                    ) : (
                      part.text
                    ),
                  )}
                </Text>
              )}
              {files.map((f) => (
                <Text key={f.id} numberOfLines={1} style={{ color: palette.text }}>
                  📎{' '}
                  {highlight(f.fileName, terms).map((part, i) =>
                    part.match ? (
                      <Text key={i} style={{ fontWeight: '700', backgroundColor: palette.mine }}>
                        {part.text}
                      </Text>
                    ) : (
                      part.text
                    ),
                  )}
                </Text>
              ))}
            </Pressable>
          );
        }}
      />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </View>
  );
}
