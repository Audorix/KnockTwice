import webEn from '../../web/apps/chat-web/src/i18n/locales/en.json';
import webEs from '../../web/apps/chat-web/src/i18n/locales/es.json';
import type { ConversationEntryResponse, ConversationSummaryResponse } from '@contracts';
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
    attach: 'Attach',
    photos: 'Photos and videos',
    documents: 'Files',
    cancel: 'Cancel',
    close: 'Close',
    uploading: 'Uploading…',
    scanning: 'Checking the file…',
    uploadFailed: 'Not uploaded. Tap to remove.',
    removeFile: (name: string) => `Remove ${name}`,
    openFile: (name: string) => `Open ${name}`,
    openWith: 'Open with',
    tooLarge: (size: string) => `Files can be up to ${size}.`,
    tooMany: (count: number) => `You can send up to ${count} files at once.`,
    messageActions: 'Message actions',
    replyInThread: 'Reply in thread',
    pin: 'Pin for everyone',
    unpin: 'Unpin',
    pinFile: (name: string) => `Pin ${name} for everyone`,
    unpinFile: (name: string) => `Unpin ${name}`,
    pinned: 'Pinned',
    pins: 'Pins',
    noPins: 'Nothing is pinned yet.',
    pinnedMessages: 'Messages',
    pinnedFiles: 'Files',
    pinnedBy: (name: string) => `Pinned by ${name}`,
    reaction: (emoji: string, count: number, mine: boolean) => `${emoji} ${count}${mine ? ', including you' : ''}`,
    thread: 'Thread',
    replies: (count: number) => (count === 1 ? '1 reply' : `${count} replies`),
    newReplies: (count: number) => `${count} new`,
    follow: 'Follow',
    unfollow: 'Unfollow',
    alsoInConversation: 'Also send to the conversation',
    noReplies: 'No replies yet.',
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
    attach: 'Adjuntar',
    photos: 'Fotos y vídeos',
    documents: 'Archivos',
    cancel: 'Cancelar',
    close: 'Cerrar',
    uploading: 'Subiendo…',
    scanning: 'Revisando el archivo…',
    uploadFailed: 'No se subió. Toque para quitarlo.',
    removeFile: (name: string) => `Quitar ${name}`,
    openFile: (name: string) => `Abrir ${name}`,
    openWith: 'Abrir con',
    tooLarge: (size: string) => `Los archivos pueden ocupar hasta ${size}.`,
    tooMany: (count: number) => `Puede enviar hasta ${count} archivos a la vez.`,
    messageActions: 'Acciones del mensaje',
    replyInThread: 'Responder en el hilo',
    pin: 'Fijar para todos',
    unpin: 'Dejar de fijar',
    pinFile: (name: string) => `Fijar ${name} para todos`,
    unpinFile: (name: string) => `Dejar de fijar ${name}`,
    pinned: 'Fijado',
    pins: 'Fijados',
    noPins: 'Todavía no hay nada fijado.',
    pinnedMessages: 'Mensajes',
    pinnedFiles: 'Archivos',
    pinnedBy: (name: string) => `Fijado por ${name}`,
    reaction: (emoji: string, count: number, mine: boolean) => `${emoji} ${count}${mine ? ', incluida la suya' : ''}`,
    thread: 'Hilo',
    replies: (count: number) => (count === 1 ? '1 respuesta' : `${count} respuestas`),
    newReplies: (count: number) => `${count} nuevas`,
    follow: 'Seguir',
    unfollow: 'Dejar de seguir',
    alsoInConversation: 'Enviar también a la conversación',
    noReplies: 'Todavía no hay respuestas.',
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
const translations = texts;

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

type EntryForText = Pick<ConversationEntryResponse, 'kind' | 'actor' | 'subject' | 'text' | 'replyTo'>;
const webEntries: Record<Language, Record<string, string>> = { en: webEn.conversations.entries, es: webEs.conversations.entries };
const webRoles: Record<Language, Record<string, string>> = { en: webEn.conversations.roles, es: webEs.conversations.roles };

/** One readable line for a timeline event, with the web app's texts ("Ana pinned a message: …"). */
export function describeEntry(entry: EntryForText, type: ConversationSummaryResponse['type'] | undefined, lang: Language = language): string {
  const texts = webEntries[lang];
  const fill = (key: string, values: Record<string, string>) =>
    (texts[key] ?? '').replace(/\{\{(\w+)\}\}/g, (_, name: string) => values[name] ?? '');
  const someone = (lang === 'es' ? webEs : webEn).conversations.someone;
  const actor = entry.actor?.displayName ?? someone;
  const subject = entry.subject?.displayName ?? someone;
  const title = entry.text ?? '';
  switch (entry.kind) {
    case 'created':
      if (type === 'website') return fill('createdWebsite', { actor });
      if (type === 'channel') return fill('createdChannel', { actor, title });
      return type === 'direct' ? fill('createdDirect', { actor }) : fill('created', { actor, title });
    case 'member_added':
      return entry.actor && entry.actor.id === entry.subject?.id ? fill('memberJoined', { actor }) : fill('memberAdded', { actor, subject });
    case 'assigned':
      if (entry.subject && entry.text === 'routed') return fill('assignedRouted', { subject });
      return entry.subject ? fill('assigned', { actor, subject }) : fill('unassigned', { actor });
    case 'status_changed':
      return fill(entry.text === 'closed' ? 'closed' : entry.text === 'pending' ? 'pending' : 'reopened', { actor });
    case 'visibility_changed':
      return fill(entry.text === 'private' ? 'madePrivate' : 'madePublic', { actor });
    case 'archived':
      return fill(entry.text === 'restored' ? 'restored' : 'archived', { actor });
    case 'pinned':
      return !entry.replyTo || entry.replyTo.deleted ? fill('pinnedDeleted', { actor }) : fill('pinned', { actor, excerpt: entry.replyTo.excerpt ?? '' });
    case 'member_removed':
      return fill('memberRemoved', { actor, subject });
    case 'member_left':
      return fill('memberLeft', { actor });
    case 'renamed':
      return fill('renamed', { actor, title });
    case 'description_changed':
      return fill(entry.text ? 'described' : 'descriptionCleared', { actor });
    case 'role_changed':
      return fill('roleChanged', { actor, subject, role: webRoles[lang][entry.text ?? 'member'] ?? entry.text ?? '' });
    default:
      return translations[lang].event;
  }
}
