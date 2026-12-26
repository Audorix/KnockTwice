import { Redirect, Stack, router } from 'expo-router';
import { useState } from 'react';
import { Linking, Modal, Pressable, ScrollView, Switch, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { CopyrightNotice, ErrorText, Field, LinkButton, PrimaryButton } from '@/components';
import { knockTwice } from '@/api/knockTwice';
import { errorText, languageName, t, translationLanguages, webText } from '@/i18n';
import { disablePush, enablePush, phoneTimeZone, quietTime } from '@/push';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/**
 * Settings (Phase 74): notifications on this phone, message previews and quiet hours (kept on the
 * server, so they apply on every device), and signing out.
 */
export default function SettingsScreen() {
  const { api, server, user, push, setPush, setUser, signOut, brandingRemoved } = useSession();
  const palette = usePalette();
  const quiet = user?.preferences.quietHours;
  const [quietOn, setQuietOn] = useState(quiet?.enabled ?? false);
  const [from, setFrom] = useState(quiet?.start ?? '22:00');
  const [to, setTo] = useState(quiet?.end ?? '07:00');
  const [busy, setBusy] = useState<'push' | 'quiet' | 'previews' | 'language' | null>(null);
  const [choosing, setChoosing] = useState(false);
  const insets = useSafeAreaInsets();
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (!user || !api || !server) return <Redirect href="/" />;
  const host = server.replace(/^https?:\/\//, '');

  async function run(kind: 'push' | 'quiet' | 'previews' | 'language', action: () => Promise<void>) {
    setBusy(kind);
    setError(null);
    setSaved(false);
    try {
      await action();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  const togglePush = (on: boolean) =>
    run('push', async () => setPush(await (on ? enablePush(api, server, user.id) : disablePush(api, server, user.id))));

  const togglePreviews = (on: boolean) =>
    run('previews', async () => setUser(await knockTwice.savePreferences(api, { notificationPreviews: on })));

  const saveQuiet = (enabled: boolean) => {
    const start = quietTime(from);
    const end = quietTime(to);
    if (enabled && (!start || !end || start === end)) {
      setError(t.quietInvalid);
      return;
    }
    void run('quiet', async () => {
      const next = await knockTwice.savePreferences(api, {
        quietHours: { enabled, start: start ?? quiet?.start ?? '22:00', end: end ?? quiet?.end ?? '07:00', timeZone: phoneTimeZone() },
      });
      setUser(next);
      setQuietOn(enabled);
      if (start) setFrom(start);
      if (end) setTo(end);
      setSaved(true);
    });
  };

  const section = { color: palette.muted, fontSize: 13, fontWeight: '700' as const, textTransform: 'uppercase' as const, marginTop: 8 };
  const row = { flexDirection: 'row' as const, alignItems: 'center' as const, justifyContent: 'space-between' as const, gap: 12 };
  const help = { color: palette.muted, fontSize: 13 };

  return (
    <ScrollView contentContainerStyle={{ padding: 16, gap: 12 }}>
      <Stack.Screen options={{ title: t.settings }} />

      <Text style={section}>{t.notifications}</Text>
      <View style={row}>
        <Text style={{ color: palette.text, fontSize: 16, flex: 1 }}>{t.notificationsOnPhone}</Text>
        <Switch
          accessibilityLabel={t.notificationsOnPhone}
          value={push === 'on'}
          disabled={busy === 'push' || push === 'server' || push === 'unavailable' || push === null}
          onValueChange={(on) => void togglePush(on)}
        />
      </View>
      <Text style={help}>{push ? t.pushState[push] : t.loading}</Text>
      {push === 'denied' && <LinkButton title={t.openPhoneSettings} onPress={() => void Linking.openSettings()} />}
      <Text style={help}>{t.notificationsHelp}</Text>

      <View style={row}>
        <Text style={{ color: palette.text, fontSize: 16, flex: 1 }}>{t.previews}</Text>
        <Switch
          accessibilityLabel={t.previews}
          value={user.preferences.notificationPreviews ?? true}
          disabled={busy === 'previews'}
          onValueChange={(on) => void togglePreviews(on)}
        />
      </View>
      <Text style={help}>{t.previewsHelp}</Text>

      <Text style={section}>{t.quietHours}</Text>
      <View style={row}>
        <Text style={{ color: palette.text, fontSize: 16, flex: 1 }}>{t.quietHours}</Text>
        <Switch accessibilityLabel={t.quietHours} value={quietOn} disabled={busy === 'quiet'} onValueChange={(on) => saveQuiet(on)} />
      </View>
      <Text style={help}>{t.quietHoursHelp}</Text>
      <View style={{ flexDirection: 'row', gap: 12 }}>
        <View style={{ flex: 1, gap: 6 }}>
          <Field label={t.quietFrom} value={from} onChangeText={setFrom} keyboardType="numbers-and-punctuation" maxLength={5} />
        </View>
        <View style={{ flex: 1, gap: 6 }}>
          <Field label={t.quietTo} value={to} onChangeText={setTo} keyboardType="numbers-and-punctuation" maxLength={5} />
        </View>
      </View>
      <PrimaryButton title={t.save} busy={busy === 'quiet'} onPress={() => saveQuiet(quietOn)} />
      {saved && <Text style={{ color: palette.text }}>{t.saved}</Text>}
      {error && <ErrorText>{error}</ErrorText>}

      {/* Servers before Phase 89 do not know this setting. */}
      {user.preferences.translationLanguage !== undefined && (
        <>
          <Text style={section}>{webText('title')}</Text>
          <Pressable accessibilityRole="button" disabled={busy === 'language'} onPress={() => setChoosing(true)} style={row}>
            <Text style={{ color: palette.text, fontSize: 16, flex: 1 }}>{webText('setting')}</Text>
            <Text style={{ color: palette.primary, fontWeight: '600' }}>
              {user.preferences.translationLanguage ? languageName(user.preferences.translationLanguage) : webText('sameAsDisplay')}
            </Text>
          </Pressable>
          <Text style={help}>{webText('settingHint')}</Text>
          <Modal visible={choosing} animationType="slide" onRequestClose={() => setChoosing(false)}>
            <View style={{ flex: 1, backgroundColor: palette.bg, paddingTop: insets.top }}>
              <LinkButton title={t.cancel} onPress={() => setChoosing(false)} />
              <ScrollView contentContainerStyle={{ paddingBottom: insets.bottom + 12 }}>
                {[['display', webText('sameAsDisplay')] as const, ...translationLanguages].map(([code, name]) => {
                  const selected = code === (user.preferences.translationLanguage ?? 'display');
                  return (
                    <Pressable
                      key={code}
                      accessibilityRole="radio"
                      accessibilityState={{ checked: selected }}
                      onPress={() => {
                        setChoosing(false);
                        void run('language', async () => setUser(await knockTwice.savePreferences(api, { translationLanguage: code })));
                      }}
                      style={{ paddingVertical: 14, paddingHorizontal: 20 }}
                    >
                      <Text style={{ color: selected ? palette.primary : palette.text, fontSize: 16, fontWeight: selected ? '700' : '400' }}>{name}</Text>
                    </Pressable>
                  );
                })}
              </ScrollView>
            </View>
          </Modal>
        </>
      )}

      <Text style={section}>{t.account}</Text>
      <Text style={{ color: palette.text }}>{t.signedInAs(user.displayName, host)}</Text>
      <LinkButton title={t.signOut} onPress={() => void signOut().then(() => router.replace('/sign-in'))} />
      <CopyrightNotice hidden={brandingRemoved} />
    </ScrollView>
  );
}
