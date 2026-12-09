import * as Notifications from 'expo-notifications';
import { Stack, router } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { useEffect, useRef } from 'react';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { t } from '@/i18n';
import { pushTarget, setUpNotifications } from '@/push';
import { SessionProvider, useSession } from '@/session';
import { usePalette } from '@/theme';

setUpNotifications(t.notificationsChannel);

/**
 * Tapping a notification opens the conversation, message or thread it is about (Phase 74): also
 * when the tap started the app, once the saved sign-in is restored.
 */
function NotificationLinks() {
  const { ready, user } = useSession();
  const handled = useRef(new Set<string>());
  useEffect(() => {
    if (!ready || !user) return;
    const open = (response: Notifications.NotificationResponse | null) => {
      if (!response) return;
      const key = response.notification.request.identifier;
      if (handled.current.has(key)) return;
      handled.current.add(key);
      const target = pushTarget(response.notification.request.content.data?.url);
      if (target) router.push(target);
    };
    void Notifications.getLastNotificationResponseAsync().then(open, () => undefined);
    const subscription = Notifications.addNotificationResponseReceivedListener(open);
    return () => subscription.remove();
  }, [ready, user]);
  return null;
}

export default function RootLayout() {
  const palette = usePalette();
  return (
    <SafeAreaProvider>
      <SessionProvider>
        <StatusBar style="auto" />
        <NotificationLinks />
        <Stack
          screenOptions={{
            headerStyle: { backgroundColor: palette.bg },
            headerTintColor: palette.text,
            contentStyle: { backgroundColor: palette.bg },
          }}
        />
      </SessionProvider>
    </SafeAreaProvider>
  );
}
