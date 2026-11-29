import '@testing-library/jest-dom/vitest';
import { afterEach, beforeAll } from 'vitest';
import { cleanup } from '@testing-library/react';
import { initI18n, loadTextSections } from '../i18n/i18n';

// Pages are rendered directly in tests, so the texts the app loads on demand are loaded up front.
beforeAll(async () => {
  await initI18n();
  await loadTextSections('admin', 'setup');
});

afterEach(() => {
  cleanup();
  window.localStorage.clear();
});
