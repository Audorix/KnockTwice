import { Stack, router } from 'expo-router';
import { useState } from 'react';
import { KeyboardAvoidingView, Platform, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { CopyrightNotice, ErrorText, Field, LinkButton, PrimaryButton } from '@/components';
import { errorText, t } from '@/i18n';
import { useSession } from '@/session';
import { layout, usePalette } from '@/theme';

export default function SignInScreen() {
  const { server, signIn, forgetServer, brandingRemoved } = useSession();
  const palette = usePalette();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      await signIn(email.trim(), password);
      setPassword('');
      router.replace('/conversations');
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <KeyboardAvoidingView behavior={Platform.OS === 'ios' ? 'padding' : undefined} style={layout.screen}>
      <Stack.Screen options={{ title: t.signInTitle }} />
      <View style={layout.form}>
        <Text style={{ color: palette.muted }}>{server}</Text>
        <Field
          label={t.email}
          value={email}
          onChangeText={setEmail}
          autoCapitalize="none"
          autoComplete="email"
          keyboardType="email-address"
          textContentType="username"
        />
        <Field
          label={t.password}
          value={password}
          onChangeText={setPassword}
          secureTextEntry
          autoComplete="current-password"
          textContentType="password"
          returnKeyType="go"
          onSubmitEditing={() => void submit()}
        />
        {error && <ErrorText>{error}</ErrorText>}
        <PrimaryButton title={t.signIn} busy={busy} disabled={!email.trim() || !password} onPress={() => void submit()} />
        <Text style={{ color: palette.muted, fontSize: 13 }}>{t.signedInElsewhereOnly}</Text>
        <LinkButton
          title={t.changeServer}
          onPress={() => {
            void forgetServer().then(() => router.replace('/server'));
          }}
        />
      </View>
      <View style={{ flex: 1 }} />
      <SafeAreaView edges={['bottom']}>
        <CopyrightNotice hidden={brandingRemoved} />
      </SafeAreaView>
    </KeyboardAvoidingView>
  );
}
