import * as Notifications from 'expo-notifications';
import * as SecureStore from 'expo-secure-store';
import { Platform } from 'react-native';
import type { ApiClient } from './api/client';
import { knockTwice } from './api/knockTwice';
import { storeFileName } from './localStore';

/**
 * Push notifications on this phone (Phase 74). The server sends them through Firebase Cloud
 * Messaging (Android) or APNs (iOS) while the app is closed or in the background; the phone
 * registers its token with the server after signing in. Tapping a notification opens the
 * conversation, message or thread it is about.
 *
 * - on: registered.
 * - off: switched off on this phone.
 * - denied: the system's notification permission is off for the app.
 * - server: this server does not send to phones of this platform (no credentials set).
 * - unavailable: this build of the app cannot get a token (Android without google-services.json).
 */
export type PushState = 'on' | 'off' | 'denied' | 'server' | 'unavailable';

export const devicePlatform: 'android' | 'ios' = Platform.OS === 'ios' ? 'ios' : 'android';

const choiceKey = (server: string, userId: string) => `knocktwice.push.${storeFileName(server, userId).replace(/\.json$/, '')}`;

/** Shown while the app is open only if the server pushed anyway (for example, just after going back to it). */
export function setUpNotifications(channelName: string): void {
  Notifications.setNotificationHandler({
    handleNotification: async () => ({ shouldShowBanner: false, shouldShowList: true, shouldPlaySound: false, shouldSetBadge: false }),
  });
  if (Platform.OS === 'android') {
    void Notifications.setNotificationChannelAsync('messages', {
      name: channelName,
      importance: Notifications.AndroidImportance.HIGH,
      lightColor: '#0f766e',
    }).catch(() => undefined);
  }
}

async function token(): Promise<string | null> {
  try {
    const device = await Notifications.getDevicePushTokenAsync();
    return typeof device.data === 'string' && device.data ? device.data : null;
  } catch {
    return null; // no Firebase configuration in this build, or no push support (some emulators)
  }
}

/**
 * Brings this phone's registration up to date after signing in or starting the app: registers it
 * (asking for permission the first time) unless the person switched notifications off here.
 */
export async function syncPush(api: ApiClient, server: string, userId: string): Promise<PushState> {
  const choice = await SecureStore.getItemAsync(choiceKey(server, userId));
  if (choice === 'off') return 'off';
  return enable(api, server, userId, choice === null);
}

/** Switches notifications on for this phone (asks for permission when the system allows it). */
export function enablePush(api: ApiClient, server: string, userId: string): Promise<PushState> {
  return enable(api, server, userId, true);
}

async function enable(api: ApiClient, server: string, userId: string, ask: boolean): Promise<PushState> {
  const platforms = await knockTwice.pushPlatforms(api);
  if (!platforms.includes(devicePlatform)) return 'server';
  let permission = await Notifications.getPermissionsAsync();
  if (!permission.granted && ask && permission.canAskAgain) permission = await Notifications.requestPermissionsAsync();
  await SecureStore.setItemAsync(choiceKey(server, userId), 'on');
  if (!permission.granted) return 'denied';
  const value = await token();
  if (!value) return 'unavailable';
  await knockTwice.registerDevice(api, devicePlatform, value);
  return 'on';
}

/** Switches notifications off for this phone; it stays off until switched on again here. */
export async function disablePush(api: ApiClient, server: string, userId: string): Promise<PushState> {
  await SecureStore.setItemAsync(choiceKey(server, userId), 'off');
  await forgetDevice(api);
  return 'off';
}

/** Signing out: the server stops pushing to this phone (it would also stop once the session ends). */
export async function forgetDevice(api: ApiClient): Promise<void> {
  const value = await token();
  if (value) await knockTwice.unregisterDevice(api, devicePlatform, value).catch(() => undefined);
}

/** A new token (the services rotate them): registered again when notifications are on. */
export function onTokenChange(api: ApiClient, server: string, userId: string): () => void {
  const subscription = Notifications.addPushTokenListener((next) => {
    if (typeof next.data !== 'string') return;
    void SecureStore.getItemAsync(choiceKey(server, userId)).then((choice) => {
      if (choice !== 'off') void knockTwice.registerDevice(api, devicePlatform, next.data as string).catch(() => undefined);
    });
  });
  return () => subscription.remove();
}

/** Where a notification's web address leads in the app. */
export type PushTarget =
  | { pathname: '/contacts'; params: { tab: 'requests' } }
  | { pathname: '/conversations/[id]'; params: { id: string; messageId?: string } }
  | { pathname: '/conversations/[id]/thread/[messageId]'; params: { id: string; messageId: string } };

/**
 * The screen for a notification's web app path: `/conversations?id=…` (with `message` and
 * `thread` for reminders), `/support?…&id=…` for support cases,
 * `/contacts?tab=requests` for contact requests. Anything else opens nothing.
 */
export function pushTarget(url: unknown): PushTarget | null {
  if (typeof url !== 'string' || !url.startsWith('/')) return null;
  const [path, query = ''] = url.split('?', 2) as [string, string?];
  const params = new Map<string, string>();
  for (const pair of query.split('&')) {
    const [key, value = ''] = pair.split('=', 2) as [string, string?];
    if (key) params.set(decodeURIComponent(key), decodeURIComponent(value));
  }
  if (path === '/contacts' && params.get('tab') === 'requests') return { pathname: '/contacts', params: { tab: 'requests' } };
  const id = params.get('id');
  if (!id || (path !== '/conversations' && path !== '/support')) return null;
  const thread = params.get('thread');
  if (thread) return { pathname: '/conversations/[id]/thread/[messageId]', params: { id, messageId: thread } };
  const message = params.get('message');
  return { pathname: '/conversations/[id]', params: message ? { id, messageId: message } : { id } };
}

/** A quiet-hours time as typed ("7:30", "22", "0730") in the HH:mm form the server keeps, or null. */
export function quietTime(text: string): string | null {
  const value = text.trim();
  const match = /^(\d{1,2})(?:[:.h]?(\d{2}))?$/.exec(value);
  if (!match) return null;
  const hours = Number(match[1]);
  const minutes = match[2] === undefined ? 0 : Number(match[2]);
  if (hours > 23 || minutes > 59) return null;
  return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`;
}

/** The phone's IANA time zone, saved with quiet hours so they follow the person's clock. */
export function phoneTimeZone(): string | null {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || null;
  } catch {
    return null;
  }
}
