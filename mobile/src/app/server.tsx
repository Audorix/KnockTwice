import { Stack, router } from 'expo-router';
import { useState } from 'react';
import { KeyboardAvoidingView, Platform, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { ApiClient } from '@/api/client';
import { knockTwice } from '@/api/knockTwice';
import { normalizeServerAddress } from '@/api/serverAddress';
import { CopyrightNotice, ErrorText, Field, PrimaryButton } from '@/components';
import { t } from '@/i18n';
import { useSession } from '@/session';
import { layout, usePalette } from '@/theme';

/** First start: which Knock Twice server to use (self-hosted, so there is no default). */
export default function ServerScreen() {
  const { server, chooseServer } = useSession();
  const palette = usePalette();
  const [address, setAddress] = useState(server ?? '');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async () => {
    const normalized = normalizeServerAddress(address);
    if (!normalized) {
      setError(t.serverInvalid);
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const config = await knockTwice.config(new ApiClient(normalized));
      if (!config || typeof config.passwordMinimumLength !== 'number') throw new Error('not knock twice');
      await chooseServer(normalized);
      router.replace('/sign-in');
    } catch {
      setError(t.serverNotFound);
    } finally {
      setBusy(false);
    }
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={layout.screen}>
      <Stack.Screen options={{ title: t.appName }} />
      <View style={layout.form}>
        <Text accessibilityRole="header" style={[layout.title, { color: palette.text }]}>
          {t.serverTitle}
        </Text>
        <Text style={{ color: palette.muted }}>{t.serverHelp}</Text>
        <Field
          label={t.serverLabel}
          value={address}
          onChangeText={setAddress}
          placeholder={t.serverPlaceholder}
          autoCapitalize="none"
          autoCorrect={false}
          keyboardType="url"
          returnKeyType="go"
          onSubmitEditing={() => void submit()}
        />
        {error && <ErrorText>{error}</ErrorText>}
        <PrimaryButton title={t.continue} busy={busy} onPress={() => void submit()} />
      </View>
      <View style={{ flex: 1 }} />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice />
      </SafeAreaView>
    </KeyboardAvoidingView>
  );
}
