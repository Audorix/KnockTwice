import { Redirect } from 'expo-router';
import { ActivityIndicator, View } from 'react-native';
import { useSession } from '@/session';
import { usePalette } from '@/theme';

/** Start: choose a server, then sign in, then the chats. */
export default function Start() {
  const { ready, server, user } = useSession();
  const palette = usePalette();
  if (!ready) {
    return (
      <View style={{ flex: 1, alignItems: 'center', justifyContent: 'center', backgroundColor: palette.bg }}>
        <ActivityIndicator color={palette.primary} />
      </View>
    );
  }
  if (!server) return <Redirect href="/server" />;
  if (!user) return <Redirect href="/sign-in" />;
  return <Redirect href="/conversations" />;
}
