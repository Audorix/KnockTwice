import i18n, { type BackendModule, type ResourceKey } from 'i18next';
import LanguageDetector from 'i18next-browser-languagedetector';
import { initReactI18next } from 'react-i18next';
import en from './locales/en.json';
import { setDeletedUserLabelProvider, setLanguageProvider } from '../shared/api/httpClient';

export const supportedLanguages = ['en', 'es'] as const;
export type SupportedLanguage = (typeof supportedLanguages)[number];
export const fallbackLanguage: SupportedLanguage = 'en';

/** localStorage key holding the user's explicit language choice. */
export const languageStorageKey = 'chatx.language';

/**
 * Only the fallback language is bundled up front. Other languages are separate chunks, fetched
 * the first time they are needed (detected at start-up, selected, or set by the user's server
 * preference); i18next waits for them before switching, so no untranslated keys are shown.
 */
export const resources = {
  // A copy: area sections are merged into the store later and must not change the imported module.
  en: { translation: { ...en } },
} as const;

type LazyLanguage = Exclude<SupportedLanguage, typeof fallbackLanguage>;

type TextLoader = () => Promise<{ default: ResourceKey }>;

const lazyTranslations: Record<LazyLanguage, TextLoader> = {
  es: () => import('./locales/es.json'),
};

/**
 * Texts used by one area only. They are not part of the up-front download: an area loads its
 * section with its own code (see loadTextSections), for the current language and the fallback.
 * Keys keep their usual paths (for example `admin.title`).
 */
export type TextSection = 'admin' | 'setup';

const sectionLoaders: Record<TextSection, Record<SupportedLanguage, TextLoader>> = {
  admin: { en: () => import('./locales/admin/en.json'), es: () => import('./locales/admin/es.json') },
  setup: { en: () => import('./locales/setup/en.json'), es: () => import('./locales/setup/es.json') },
};

const sectionRequests = new Map<TextSection, Promise<void>>();

async function readSections(language: SupportedLanguage, sections: Iterable<TextSection>): Promise<Record<string, unknown>> {
  const parts = await Promise.all([...sections].map((section) => sectionLoaders[section][language]()));
  return Object.assign({}, ...parts.map((part) => part.default as Record<string, unknown>));
}

async function loadSection(section: TextSection): Promise<void> {
  // The current language, the fallback, and any other language already loaded in this session.
  const languages = new Set<SupportedLanguage>([fallbackLanguage, currentLanguage()]);
  for (const language of supportedLanguages) if (i18n.hasResourceBundle(language, 'translation')) languages.add(language);
  await Promise.all([...languages].map(async (language) => {
    const texts = (await sectionLoaders[section][language]()).default;
    i18n.addResourceBundle(language, 'translation', texts, true, true);
  }));
}

/** Makes the texts of these areas available; resolves when they can be used. Safe to call repeatedly. */
export function loadTextSections(...sections: TextSection[]): Promise<void> {
  return Promise.all(sections.map((section) => {
    let request = sectionRequests.get(section);
    if (!request) {
      request = loadSection(section).catch((error: unknown) => {
        sectionRequests.delete(section);
        throw error;
      });
      sectionRequests.set(section, request);
    }
    return request;
  })).then(() => undefined);
}

const lazyLocales: BackendModule = {
  type: 'backend',
  init: () => {},
  read: (language, namespace, callback) => {
    if (namespace !== 'translation') return callback(null, {});
    if (!isSupportedLanguage(language)) return callback(null, {});
    // A language loaded later also gets the sections of the areas already opened.
    const base: Promise<{ default: ResourceKey }> = language === fallbackLanguage ? Promise.resolve({ default: en }) : lazyTranslations[language as LazyLanguage]();
    Promise.all([base, readSections(language, sectionRequests.keys())]).then(
      ([module, sections]) => callback(null, { ...(module.default as Record<string, unknown>), ...sections }),
      (error: unknown) => callback(error instanceof Error ? error : new Error(String(error)), null),
    );
  },
};

export function isSupportedLanguage(value: string | undefined): value is SupportedLanguage {
  return supportedLanguages.includes(value as SupportedLanguage);
}

/** Maps any detected tag ("es-MX", "EN") to a supported base language, or the fallback. */
export function toSupportedLanguage(tag: string | undefined): SupportedLanguage {
  const base = tag?.toLowerCase().split('-')[0];
  return isSupportedLanguage(base) ? base : fallbackLanguage;
}

export function currentLanguage(): SupportedLanguage {
  return toSupportedLanguage(i18n.resolvedLanguage ?? i18n.language);
}

function syncDocument(language: string): void {
  if (typeof document === 'undefined') return;
  document.documentElement.lang = toSupportedLanguage(language);
  document.title = i18n.t('app.documentTitle');
}

/**
 * Detection order: an explicit stored choice, then the browser language, then English.
 * Only an explicit selection (see LanguageSelector) is written to storage.
 */
export async function initI18n(): Promise<typeof i18n> {
  if (i18n.isInitialized) return i18n;

  setLanguageProvider(currentLanguage);
  setDeletedUserLabelProvider(() => (i18n.isInitialized ? i18n.t('users.deleted') : undefined));
  i18n.on('languageChanged', syncDocument);
  await i18n
    .use(lazyLocales)
    .use(LanguageDetector)
    .use(initReactI18next)
    .init({
      resources,
      partialBundledLanguages: true,
      supportedLngs: [...supportedLanguages],
      fallbackLng: fallbackLanguage,
      load: 'languageOnly',
      interpolation: { escapeValue: false },
      returnNull: false,
      detection: {
        order: ['localStorage', 'navigator'],
        lookupLocalStorage: languageStorageKey,
        caches: [],
        convertDetectedLanguage: (lng: string) => toSupportedLanguage(lng),
      },
    });
  syncDocument(i18n.language);
  return i18n;
}

/** Changes the UI language and persists the explicit choice. */
export async function selectLanguage(language: SupportedLanguage): Promise<void> {
  try {
    window.localStorage.setItem(languageStorageKey, language);
  } catch {
    // Storage can be unavailable (private mode, blocked site data); the choice still applies now.
  }
  await i18n.changeLanguage(language);
}

export default i18n;
