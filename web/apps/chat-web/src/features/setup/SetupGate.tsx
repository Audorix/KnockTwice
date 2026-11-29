import { lazy, Suspense, useEffect, useState, type ReactNode } from 'react';
import { loadTextSections } from '../../i18n/i18n';
import { getSetupStatus } from './setupApi';

// Only a new installation needs the wizard: its code and texts load when setup is required.
const SetupWizard = lazy(async () => {
  const [module] = await Promise.all([import('./SetupWizard'), loadTextSections('setup')]);
  return { default: module.SetupWizard };
});

/**
 * Shows the setup wizard while the API runs in setup mode, the application otherwise. If the
 * status cannot be read (API down), the application renders and reports the outage itself.
 */
export function SetupGate({ children }: { children: ReactNode }) {
  const [state, setState] = useState<'checking' | 'setup' | 'app'>('checking');

  useEffect(() => {
    const controller = new AbortController();
    getSetupStatus(controller.signal).then(
      (status) => setState(status.required ? 'setup' : 'app'),
      () => {
        if (!controller.signal.aborted) setState('app');
      },
    );
    return () => controller.abort();
  }, []);

  if (state === 'checking') return null;
  return state === 'setup' ? <Suspense fallback={null}><SetupWizard /></Suspense> : <>{children}</>;
}
