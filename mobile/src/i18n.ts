import webEn from '../../web/apps/chat-web/src/i18n/locales/en.json';
import webEs from '../../web/apps/chat-web/src/i18n/locales/es.json';
import { ApiError } from './api/client';

/** The app's own texts; error messages come from the web app's translations. */
const texts = {
  en: {
    appName: 'Knock Twice',
    serverTitle: 'Your Knock Twice server',
    serverHelp: 'Enter the address you use to open Knock Twice in a browser.',
    serverLabel: 'Server address',
    serverPlaceholder: 'chat.example.com',
    serverInvalid: 'Enter an address such as chat.example.com.',
    serverNotFound: 'No Knock Twice server answered at this address.',
    continue: 'Continue',
    signInTitle: 'Sign in',
    email: 'Email',
    password: 'Password',
    signIn: 'Sign in',
    changeServer: 'Change server',
    signedInElsewhereOnly: 'Signing in with Google or Microsoft is not available in the app yet. Use your email and password.',
    chats: 'Chats',
    noChats: 'No conversations yet. Start one in Knock Twice on the web.',
    signOut: 'Sign out',
    loading: 'Loading…',
    messagePlaceholder: 'Write a message',
    send: 'Send',
    sending: 'Sending…',
    notSent: 'Not sent. Tap to try again.',
    deleted: 'This message was deleted.',
    files: (count: number) => (count === 1 ? '1 file (open it on the web)' : `${count} files (open them on the web)`),
    fileOnly: 'Sent a file',
    edited: 'edited',
    olderMessages: 'Older messages',
    reconnecting: 'Reconnecting…',
    offline: 'Offline. Messages will update when the connection is back.',
    someone: 'Someone',
    event: 'Conversation updated',
  },
  es: {
    appName: 'Knock Twice',
    serverTitle: 'Su servidor de Knock Twice',
    serverHelp: 'Escriba la dirección con la que abre Knock Twice en el navegador.',
    serverLabel: 'Dirección del servidor',
    serverPlaceholder: 'chat.ejemplo.com',
    serverInvalid: 'Escriba una dirección como chat.ejemplo.com.',
    serverNotFound: 'Ningún servidor de Knock Twice respondió en esta dirección.',
    continue: 'Continuar',
    signInTitle: 'Iniciar sesión',
    email: 'Correo electrónico',
    password: 'Contraseña',
    signIn: 'Iniciar sesión',
    changeServer: 'Cambiar de servidor',
    signedInElsewhereOnly: 'Todavía no puede iniciar sesión con Google o Microsoft en la aplicación. Use su correo y su contraseña.',
    chats: 'Chats',
    noChats: 'Aún no hay conversaciones. Empiece una en Knock Twice en la web.',
    signOut: 'Cerrar sesión',
    loading: 'Cargando…',
    messagePlaceholder: 'Escriba un mensaje',
    send: 'Enviar',
    sending: 'Enviando…',
    notSent: 'No se envió. Toque para volver a intentarlo.',
    deleted: 'Este mensaje se eliminó.',
    files: (count: number) => (count === 1 ? '1 archivo (ábralo en la web)' : `${count} archivos (ábralos en la web)`),
    fileOnly: 'Envió un archivo',
    edited: 'editado',
    olderMessages: 'Mensajes anteriores',
    reconnecting: 'Reconectando…',
    offline: 'Sin conexión. Los mensajes se actualizarán cuando vuelva la conexión.',
    someone: 'Alguien',
    event: 'Conversación actualizada',
  },
} as const;

export type Language = keyof typeof texts;

export function deviceLanguage(locale: string = Intl.DateTimeFormat().resolvedOptions().locale): Language {
  return locale.toLowerCase().startsWith('es') ? 'es' : 'en';
}

export const language: Language = deviceLanguage();
export const t = texts[language];

const webErrors: Record<Language, Record<string, string>> = { en: webEn.errors, es: webEs.errors };

/** A message for a failed call: the server's error code when it has one, otherwise network or unexpected. */
export function errorText(error: unknown, lang: Language = language): string {
  const errors = webErrors[lang];
  if (error instanceof ApiError) {
    if (error.code && errors[error.code]) return errors[error.code]!;
    if (error.kind === 'network' || error.kind === 'timeout') return errors.network ?? errors.unexpected!;
  }
  return errors.unexpected!;
}

export function formatTime(iso: string, lang: Language = language): string {
  const date = new Date(iso);
  const sameDay = new Date().toDateString() === date.toDateString();
  return sameDay
    ? date.toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' })
    : date.toLocaleDateString(lang, { day: 'numeric', month: 'short' });
}
