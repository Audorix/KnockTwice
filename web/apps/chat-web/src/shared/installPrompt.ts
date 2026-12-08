import { useEffect, useState } from 'react';

/**
 * Phase 63: installing Knock Twice as an app. Browsers fire `beforeinstallprompt` once, early, and
 * only if the app can be installed; it is kept here until the person asks to install.
 */
interface InstallPromptEvent extends Event {
  prompt: () => Promise<void>;
  userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

let deferred: InstallPromptEvent | null = null;
const listeners = new Set<() => void>();
const changed = () => listeners.forEach((listener) => listener());

export function listenForInstallPrompt(): void {
  if (typeof window === 'undefined') return;
  window.addEventListener('beforeinstallprompt', (event) => {
    event.preventDefault();
    deferred = event as InstallPromptEvent;
    changed();
  });
  window.addEventListener('appinstalled', () => {
    deferred = null;
    changed();
  });
  // The service worker (public/sw.js) only shows push notifications; registering it up front lets
  // every browser offer to install the app.
  if ('serviceWorker' in navigator && window.isSecureContext) {
    navigator.serviceWorker.register('/sw.js', { scope: '/' }).catch(() => undefined);
  }
}

export type InstallState = 'installed' | 'available' | 'ios' | 'unavailable';

function currentState(): InstallState {
  if (typeof window === 'undefined') return 'unavailable';
  const standalone = window.matchMedia?.('(display-mode: standalone)').matches || (navigator as { standalone?: boolean }).standalone === true;
  if (standalone) return 'installed';
  if (deferred) return 'available';
  // iPhone and iPad have no install prompt: the person uses Share > Add to Home Screen.
  if (/iphone|ipad|ipod/i.test(navigator.userAgent)) return 'ios';
  return 'unavailable';
}

export function useInstallPrompt(): { state: InstallState; install: () => Promise<boolean> } {
  const [state, setState] = useState<InstallState>(currentState);
  useEffect(() => {
    const update = () => setState(currentState());
    listeners.add(update);
    return () => void listeners.delete(update);
  }, []);
  const install = async () => {
    const event = deferred;
    if (!event) return false;
    await event.prompt();
    const { outcome } = await event.userChoice;
    deferred = null;
    changed();
    return outcome === 'accepted';
  };
  return { state, install };
}
