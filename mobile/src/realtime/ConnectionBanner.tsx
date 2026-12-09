import { useEffect, useState } from 'react';
import { Text, View } from 'react-native';
import { t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import type { RealtimeStatus } from './realtime';

/** Says when live updates are paused (reconnect indicator, Release 3). */
export function ConnectionBanner() {
  const { realtime } = useSession();
  const palette = usePalette();
  const [status, setStatus] = useState<RealtimeStatus>(realtime?.status ?? 'connecting');
  useEffect(() => {
    if (!realtime) return;
    setStatus(realtime.status);
    return realtime.onStatus(setStatus);
  }, [realtime]);
  if (status === 'connected' || status === 'connecting') return null;
  return (
    <View accessibilityRole="alert" style={{ padding: 8, backgroundColor: palette.surface, borderBottomWidth: 1, borderBottomColor: palette.border }}>
      <Text style={{ color: palette.muted, textAlign: 'center' }}>{status === 'reconnecting' ? t.reconnecting : t.offline}</Text>
    </View>
  );
}
