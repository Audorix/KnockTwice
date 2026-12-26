import * as SecureStore from 'expo-secure-store';
import { useCallback, useEffect, useMemo, useReducer, useRef } from 'react';
import { Alert, Pressable, Text, View } from 'react-native';
import type { ConversationEntryResponse } from '@contracts';
import { ApiError } from '@/api/client';
import { knockTwice } from '@/api/knockTwice';
import { LinkButton } from '@/components';
import { errorText, languageName, receiverText, t, webText } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { Translator } from './translator';

/** The conversation's translations, and asking the person before text goes to a receiver for the first time. */
export function useTranslator(
  conversationId: string,
  entries: readonly ConversationEntryResponse[],
  onError: (error: unknown) => void,
  /** A message outside of the list: the first message of a thread. */
  alwaysVisible?: string,
) {
  const { api, user } = useSession();
  const [version, changed] = useReducer((n: number) => n + 1, 0);
  const language = user?.preferences.translationLanguage ?? user?.preferences.uiLanguage ?? 'en';
  const userId = user?.id;
  const translator = useMemo(
    () =>
      new Translator(
        {
          check: async () => (api ? await knockTwice.translation(api, conversationId) : null),
          translate: (messageId, target) => knockTwice.translate(api!, conversationId, messageId, target),
          setAutomatic: (automatic) => knockTwice.setAutomaticTranslation(api!, conversationId, automatic),
        },
        language,
        userId,
        changed,
      ),
    [api, conversationId, language, userId],
  );
  useEffect(() => void translator.check(), [translator]);

  const visible = useRef<ReadonlySet<string>>(new Set());
  const look = useRef(() => {});
  look.current = () => translator.seen(entries.filter((e) => e.id === alwaysVisible || visible.current.has(e.id)));
  useEffect(() => look.current(), [entries, translator, version]);
  /** Stable, as FlatList requires. */
  const onViewableItemsChanged = useCallback(({ viewableItems }: { viewableItems: { item: ConversationEntryResponse }[] }) => {
    visible.current = new Set(viewableItems.map((v) => v.item.id));
    look.current();
  }, []);

  const receiver = receiverText(translator.state?.receiver ?? null);
  const accept = useCallback(async () => {
    // SecureStore keys allow only letters, digits, ".", "-" and "_".
    const key = `knocktwice.translation.${userId}`;
    if ((await SecureStore.getItemAsync(key).catch(() => null)) === receiver) return true;
    const yes = await new Promise<boolean>((resolve) =>
      Alert.alert(webText('consentTitle'), webText('consentText', { receiver }), [
        { text: t.cancel, style: 'cancel', onPress: () => resolve(false) },
        { text: webText('consentAction'), onPress: () => resolve(true) },
      ], { cancelable: true, onDismiss: () => resolve(false) }),
    );
    if (yes) await SecureStore.setItemAsync(key, receiver).catch(() => undefined);
    return yes;
  }, [receiver, userId]);

  return {
    translator,
    onViewableItemsChanged,
    translate: (entry: ConversationEntryResponse) => void accept().then((yes) => (yes ? translator.translate(entry) : undefined)),
    toggleAutomatic: () => {
      const on = !translator.automatic;
      void (async () => {
        if (!on || (await accept())) await translator.setAutomatic(on);
      })().catch(onError);
    },
  };
}

type Tools = ReturnType<typeof useTranslator>;

/** In the header: the chat translated for its reader, on or off. */
export function TranslateButton({ translator, toggleAutomatic }: Pick<Tools, 'translator' | 'toggleAutomatic'>) {
  if (!translator.available && !translator.automatic) return null;
  return (
    <Pressable
      accessibilityRole="switch"
      accessibilityLabel={webText('startMenu')}
      accessibilityState={{ checked: translator.automatic }}
      hitSlop={8}
      onPress={toggleAutomatic}
      style={{ padding: 8, opacity: translator.automatic ? 1 : 0.55 }}
    >
      <Text style={{ fontSize: 18 }}>🌐</Text>
    </Pressable>
  );
}

/** While the chat is translated: into what, who receives the text, and what stops it. */
export function TranslationNote({ translator, toggleAutomatic }: Pick<Tools, 'translator' | 'toggleAutomatic'>) {
  const palette = usePalette();
  if (!translator.automatic) return null;
  const { state, problem } = translator;
  const text = !translator.available
    ? errorText(new ApiError('http', { status: 409, code: state?.reason ?? 'ai_off' }))
    : problem !== null
      ? errorText(problem)
      : `${webText('done', { language: languageName(translator.language) })}. ${webText('sentTo', { receiver: receiverText(state?.receiver ?? null) })}`;
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, paddingHorizontal: 12, paddingTop: 6 }}>
      <Text style={{ flex: 1, color: problem !== null || !translator.available ? palette.danger : palette.muted, fontSize: 12 }}>{text}</Text>
      {translator.available && problem !== null && <LinkButton title={t.tryAgain} onPress={() => translator.resume()} />}
      <LinkButton title={webText('stop')} onPress={toggleAutomatic} />
    </View>
  );
}
