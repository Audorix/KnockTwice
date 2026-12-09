import * as SecureStore from 'expo-secure-store';
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { CurrentUserResponse } from '@contracts';
import { ApiClient } from './api/client';
import { knockTwice } from './api/knockTwice';
import { language } from './i18n';
import { Realtime } from './realtime/realtime';

const serverKey = 'knocktwice.server';

interface Session {
  ready: boolean;
  server: string | null;
  api: ApiClient | null;
  realtime: Realtime | null;
  user: CurrentUserResponse | null;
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
  const api = useMemo(() => (server ? new ApiClient(server, undefined, () => language) : null), [server]);
  const realtime = useMemo(() => (server && user ? new Realtime(server) : null), [server, user]);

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
    if (api) await knockTwice.signOut(api).catch(() => undefined);
    setUser(null);
  }, [api]);

  const value = useMemo(
    () => ({ ready, server, api, realtime, user, brandingRemoved, chooseServer, forgetServer, signIn, signOut }),
    [ready, server, api, realtime, user, brandingRemoved, chooseServer, forgetServer, signIn, signOut],
  );
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): Session {
  const session = useContext(SessionContext);
  if (!session) throw new Error('useSession outside SessionProvider');
  return session;
}
