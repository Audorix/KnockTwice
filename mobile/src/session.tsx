import * as SecureStore from 'expo-secure-store';
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { AppState } from 'react-native';
import type { CurrentUserResponse } from '@contracts';
import { ApiClient } from './api/client';
import { knockTwice } from './api/knockTwice';
import { language } from './i18n';
import { fileBacking, LocalStore, storeFileName } from './localStore';
import { Outbox } from './outbox';
import { forgetDevice, onTokenChange, syncPush, type PushState } from './push';
import { Realtime } from './realtime/realtime';

const serverKey = 'knocktwice.server';

interface Session {
  ready: boolean;
  server: string | null;
  api: ApiClient | null;
  realtime: Realtime | null;
  user: CurrentUserResponse | null;
  /** Drafts and unsent messages of the signed-in account, kept on the device. */
  store: LocalStore | null;
  outbox: Outbox | null;
  /** Push notifications on this phone (Phase 74); null until checked after signing in. */
  push: PushState | null;
  setPush: (state: PushState) => void;
  /** Replaces the signed-in user after changing preferences. */
  setUser: (user: CurrentUserResponse) => void;
  /** The server has a branding removal key: the copyright notice is hidden. */
  brandingRemoved: boolean;
  chooseServer: (address: string) => Promise<void>;
  forgetServer: () => Promise<void>;
  signIn: (email: string, password: string) => Promise<void>;
  signOut: () => Promise<void>;
}

const SessionContext = createContext<Session | null>(null);

/**
 * The chosen server and who is signed in. The session itself is the server's cookie, kept by the
 * platform's cookie store; the server address is kept in secure storage.
 */
export function SessionProvider({ children }: { children: ReactNode }) {
  const [ready, setReady] = useState(false);
  const [server, setServer] = useState<string | null>(null);
  const [user, setUser] = useState<CurrentUserResponse | null>(null);
  const [brandingRemoved, setBrandingRemoved] = useState(false);
  const [push, setPush] = useState<PushState | null>(null);
  const api = useMemo(() => (server ? new ApiClient(server, undefined, () => language) : null), [server]);
  const realtime = useMemo(() => (server && user ? new Realtime(server) : null), [server, user]);
  const userId = user?.id ?? null;
  const store = useMemo(() => (server && userId ? new LocalStore(fileBacking(storeFileName(server, userId))) : null), [server, userId]);
  const outbox = useMemo(() => (store && api ? new Outbox(store, api) : null), [store, api]);

  useEffect(() => {
    void (async () => {
      const saved = await SecureStore.getItemAsync(serverKey);
      if (saved) {
        setServer(saved);
        try {
          setUser(await knockTwice.me(new ApiClient(saved, undefined, () => language)));
        } catch {
          // Offline or the server is down: show sign-in, which says so when it is tried.
        }
      }
      setReady(true);
    })();
  }, []);

  useEffect(() => {
    if (!api) return;
    void knockTwice.config(api).then((config) => setBrandingRemoved(config?.brandingRemoved === true), () => undefined);
  }, [api]);

  useEffect(() => {
    if (!realtime) return;
    void realtime.start();
    return () => void realtime.stop();
  }, [realtime]);

  // Unsent messages go out again when the app starts, returns to the foreground or reconnects.
  // In the background the live connection closes, so the server sends push notifications instead.
  useEffect(() => {
    if (!outbox) return;
    void outbox.flush();
    const foreground = AppState.addEventListener('change', (state) => {
      if (state === 'active') {
        void realtime?.resume();
        void outbox.flush();
      } else if (state === 'background') {
        void realtime?.pause();
      }
    });
    const offReconnect = realtime?.onReconnected(() => void outbox.flush());
    return () => {
      foreground.remove();
      offReconnect?.();
    };
  }, [outbox, realtime]);

  // Push: registered after signing in (asking for permission the first time), and again when the token changes.
  useEffect(() => {
    if (!api || !server || !userId) {
      setPush(null);
      return;
    }
    let current = true;
    syncPush(api, server, userId).then(
      (state) => current && setPush(state),
      () => current && setPush(null), // offline: checked again on the next start
    );
    const offToken = onTokenChange(api, server, userId);
    return () => {
      current = false;
      offToken();
    };
  }, [api, server, userId]);

  const chooseServer = useCallback(async (address: string) => {
    await SecureStore.setItemAsync(serverKey, address);
    setUser(null);
    setServer(address);
  }, []);

  const forgetServer = useCallback(async () => {
    await SecureStore.deleteItemAsync(serverKey);
    setUser(null);
    setServer(null);
  }, []);

  const signIn = useCallback(async (email: string, password: string) => {
    if (!api) return;
    setUser(await knockTwice.signIn(api, email, password));
  }, [api]);

  const signOut = useCallback(async () => {
    if (api) {
      await forgetDevice(api);
      await knockTwice.signOut(api).catch(() => undefined);
    }
    store?.clear();
    setUser(null);
  }, [api, store]);

  const value = useMemo(
    () => ({ ready, server, api, realtime, user, store, outbox, push, setPush, setUser, brandingRemoved, chooseServer, forgetServer, signIn, signOut }),
    [ready, server, api, realtime, user, store, outbox, push, brandingRemoved, chooseServer, forgetServer, signIn, signOut],
  );
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): Session {
  const session = useContext(SessionContext);
  if (!session) throw new Error('useSession outside SessionProvider');
  return session;
}
