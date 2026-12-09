import { Stack } from 'expo-router';
import { StatusBar } from 'expo-status-bar';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { SessionProvider } from '@/session';
import { usePalette } from '@/theme';

export default function RootLayout() {
  const palette = usePalette();
  return (
    <SafeAreaProvider>
      <SessionProvider>
        <StatusBar style="auto" />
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
