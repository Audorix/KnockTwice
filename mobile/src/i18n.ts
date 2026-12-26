import webEn from '../../web/apps/chat-web/src/i18n/locales/en.json';
import webEs from '../../web/apps/chat-web/src/i18n/locales/es.json';
import languageNames from '../../web/apps/chat-web/src/shared/translationLanguages.json';
import type { AiReceiver, ConversationEntryResponse, ConversationSummaryResponse } from '@contracts';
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
    noChats: 'No conversations yet. Write to a contact or a colleague, or find someone new.',
    newChat: 'New chat',
    colleagues: 'Colleagues',
    otherPeople: 'Other people',
    requested: 'Request sent',
    peopleSearch: 'Name or exact email',
    peopleEmpty: 'No contacts yet. Type an email address above to find someone.',
    writeTo: (name: string) => `Write to ${name}`,
    addNamed: (name: string) => `Add ${name} as a contact`,
    acceptNamed: (name: string) => `Accept the request from ${name}`,
    declineNamed: (name: string) => `Decline the request from ${name}`,
    cancelNamed: (name: string) => `Cancel your request to ${name}`,
    archiveTitle: 'Archive',
    archiveLink: (n: number) => `Archive (${n})`,
    archiveAdd: 'Archive',
    archiveRestore: 'Unarchive',
    archiveHint: 'Only you see this archive. A new message brings a conversation back, unless you muted it.',
    archiveEmpty: 'Your archive is empty.',
    signOut: 'Sign out',
    loading: 'Loading…',
    messagePlaceholder: 'Write a message',
    send: 'Send',
    sending: 'Sending…',
    notSent: 'Not sent. Tap for options.',
    waitingToSend: 'Waiting for the connection. It is sent when the app is back online.',
    notSentTitle: 'Message not sent',
    tryAgain: 'Try again',
    deleteMessage: 'Delete',
    draft: 'Draft',
    unsentCount: (count: number) => (count === 1 ? '1 message not sent' : `${count} messages not sent`),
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
    openDocument: (name: string, drive: string) => `Open ${name} in ${drive}`,
    partnerRoom: 'Partner room',
    partnerRoomNotice: 'Partner room: shared with people outside the organization.',
    edited: 'edited',
    imported: 'imported from Slack',
    olderMessages: 'Older messages',
    reconnecting: 'Reconnecting…',
    offline: 'Offline. Messages will update when the connection is back.',
    someone: 'Someone',
    event: 'Conversation updated',
    messageGone: 'That message is no longer available.',
    search: 'Search',
    searchPlaceholder: 'Search messages and file names',
    searchHint: 'Type at least two characters. Every word counts and may be the start of a word; accents and capitals do not matter.',
    searchAll: 'All',
    searchMessages: 'Messages',
    searchFiles: 'Files',
    noResults: (query: string) => `No messages match "${query}".`,
    loadMore: 'Load more',
    inThread: 'in a thread',
    activity: 'Activity',
    mentions: 'Mentions',
    unread: 'Unread',
    needsReply: 'Needs my reply',
    mentionsEmpty: 'Nobody has mentioned you yet.',
    unreadEmpty: 'No unread conversations.',
    needsReplyEmpty: 'Nothing is waiting for your reply.',
    needsReplyHint: 'Direct messages, mentions of you by name and replies to you from the last 30 days that you have not answered. Writing in the conversation answers them.',
    reason: { direct: 'wrote to you', mention: 'mentioned you in', reply: 'replied to you in' } as Record<string, string>,
    waiting: (count: number) => (count === 1 ? '1 message' : `${count} messages`),
    unreadMessages: (count: number) => (count === 1 ? '1 unread message' : `${count} unread messages`),
    markRead: 'Mark as read',
    markAllRead: 'Mark all as read',
    reply: 'Reply',
    replyDone: 'Done, no reply needed',
    directMessage: 'Direct message',
    muted: 'muted',
    settings: 'Settings',
    notifications: 'Notifications',
    notificationsChannel: 'Messages',
    notificationsOnPhone: 'Notifications on this phone',
    notificationsHelp: 'New messages, mentions and reminders arrive here while the app is closed.',
    pushState: {
      on: 'On.',
      off: 'Off on this phone.',
      denied: "Notifications are turned off for Knock Twice in the phone's settings.",
      server: 'This server does not send notifications to phones yet. Ask your administrator.',
      unavailable: 'This version of the app cannot receive notifications.',
    } as Record<string, string>,
    openPhoneSettings: 'Open phone settings',
    previews: 'Show message text',
    previewsHelp: 'Off: notifications only say who wrote.',
    quietHours: 'Quiet hours',
    quietHoursHelp: "No notifications during these hours. Times are in this phone's time zone.",
    quietFrom: 'From',
    quietTo: 'To',
    quietInvalid: 'Use times such as 22:00.',
    save: 'Save',
    saved: 'Saved.',
    account: 'Account',
    signedInAs: (name: string, server: string) => `${name} on ${server}`,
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
    noChats: 'Aún no hay conversaciones. Escriba a un contacto o a un compañero, o busque a alguien nuevo.',
    newChat: 'Nuevo chat',
    colleagues: 'Compañeros',
    otherPeople: 'Otras personas',
    requested: 'Solicitud enviada',
    peopleSearch: 'Nombre o correo exacto',
    peopleEmpty: 'Aún no tiene contactos. Escriba arriba una dirección de correo para buscar a alguien.',
    writeTo: (name: string) => `Escribir a ${name}`,
    addNamed: (name: string) => `Añadir a ${name} como contacto`,
    acceptNamed: (name: string) => `Aceptar la solicitud de ${name}`,
    declineNamed: (name: string) => `Rechazar la solicitud de ${name}`,
    cancelNamed: (name: string) => `Cancelar su solicitud a ${name}`,
    archiveTitle: 'Archivo',
    archiveLink: (n: number) => `Archivo (${n})`,
    archiveAdd: 'Archivar',
    archiveRestore: 'Desarchivar',
    archiveHint: 'Solo usted ve este archivo. Un mensaje nuevo devuelve la conversación a la lista, salvo que la haya silenciado.',
    archiveEmpty: 'Su archivo está vacío.',
    signOut: 'Cerrar sesión',
    loading: 'Cargando…',
    messagePlaceholder: 'Escriba un mensaje',
    send: 'Enviar',
    sending: 'Enviando…',
    notSent: 'No se envió. Toque para ver las opciones.',
    waitingToSend: 'Esperando la conexión. Se envía cuando la aplicación vuelva a estar en línea.',
    notSentTitle: 'Mensaje no enviado',
    tryAgain: 'Volver a intentarlo',
    deleteMessage: 'Eliminar',
    draft: 'Borrador',
    unsentCount: (count: number) => (count === 1 ? '1 mensaje sin enviar' : `${count} mensajes sin enviar`),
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
    openDocument: (name: string, drive: string) => `Abrir ${name} en ${drive}`,
    partnerRoom: 'Sala de socios',
    partnerRoomNotice: 'Sala de socios: compartida con personas ajenas a la organización.',
    edited: 'editado',
    imported: 'importado de Slack',
    olderMessages: 'Mensajes anteriores',
    reconnecting: 'Reconectando…',
    offline: 'Sin conexión. Los mensajes se actualizarán cuando vuelva la conexión.',
    someone: 'Alguien',
    event: 'Conversación actualizada',
    messageGone: 'Ese mensaje ya no está disponible.',
    search: 'Buscar',
    searchPlaceholder: 'Busca mensajes y nombres de archivo',
    searchHint: 'Escriba al menos dos caracteres. Cuentan todas las palabras y pueden ser el principio de una palabra; no importan los acentos ni las mayúsculas.',
    searchAll: 'Todo',
    searchMessages: 'Mensajes',
    searchFiles: 'Archivos',
    noResults: (query: string) => `Ningún mensaje coincide con «${query}».`,
    loadMore: 'Cargar más',
    inThread: 'en un hilo',
    activity: 'Actividad',
    mentions: 'Menciones',
    unread: 'Sin leer',
    needsReply: 'Pendiente de respuesta',
    mentionsEmpty: 'Todavía nadie le ha mencionado.',
    unreadEmpty: 'No hay conversaciones sin leer.',
    needsReplyEmpty: 'Nada espera su respuesta.',
    needsReplyHint: 'Mensajes directos, menciones de su nombre y respuestas a usted de los últimos 30 días que aún no ha contestado. Escribir en la conversación los contesta.',
    reason: { direct: 'le escribió', mention: 'le mencionó en', reply: 'le respondió en' } as Record<string, string>,
    waiting: (count: number) => (count === 1 ? '1 mensaje' : `${count} mensajes`),
    unreadMessages: (count: number) => (count === 1 ? '1 mensaje sin leer' : `${count} mensajes sin leer`),
    markRead: 'Marcar como leído',
    markAllRead: 'Marcar todo como leído',
    reply: 'Responder',
    replyDone: 'Hecho, sin respuesta',
    directMessage: 'Mensaje directo',
    muted: 'silenciada',
    settings: 'Ajustes',
    notifications: 'Notificaciones',
    notificationsChannel: 'Mensajes',
    notificationsOnPhone: 'Notificaciones en este teléfono',
    notificationsHelp: 'Los mensajes nuevos, las menciones y los recordatorios llegan aquí con la aplicación cerrada.',
    pushState: {
      on: 'Activadas.',
      off: 'Desactivadas en este teléfono.',
      denied: 'Las notificaciones de Knock Twice están desactivadas en los ajustes del teléfono.',
      server: 'Este servidor todavía no envía notificaciones a teléfonos. Consulte a su administrador.',
      unavailable: 'Esta versión de la aplicación no puede recibir notificaciones.',
    } as Record<string, string>,
    openPhoneSettings: 'Abrir ajustes del teléfono',
    previews: 'Mostrar el texto del mensaje',
    previewsHelp: 'Desactivado: las notificaciones solo dicen quién escribió.',
    quietHours: 'Horas de silencio',
    quietHoursHelp: 'Sin notificaciones durante estas horas. Las horas son las de la zona horaria de este teléfono.',
    quietFrom: 'Desde',
    quietTo: 'Hasta',
    quietInvalid: 'Use horas como 22:00.',
    save: 'Guardar',
    saved: 'Guardado.',
    account: 'Cuenta',
    signedInAs: (name: string, server: string) => `${name} en ${server}`,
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

const fillIn = (text: string, values: Record<string, string>) => text.replace(/\{\{(\w+)\}\}/g, (_, name: string) => values[name] ?? '');

/** The web app's texts about translation (Phase 89). */
export function webText(key: Exclude<keyof typeof webEn.translation, 'reply'>, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).translation[key], values);
}

type ContactText = 'title' | 'searchHint' | 'noResults' | 'add' | 'requestSent' | 'nowContacts' | 'incoming' | 'outgoing' | 'accept' | 'decline' | 'cancel' | 'noRequests';

/** The web app's texts about contacts (Phase 130). */
export function contactText(key: ContactText, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).contacts[key], values);
}

export const requestsTab = (language === 'es' ? webEs : webEn).contacts.tabs.requests;

/** The web app's texts about voice notes as text (Phase 92). */
export function transcriptText(key: keyof typeof webEn.transcript, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).transcript[key], values);
}

/** The languages messages can be translated into, in their own words. */
export const translationLanguages = Object.entries(languageNames);
export const languageName = (code: string) => (languageNames as Record<string, string>)[code] ?? code;

/** Who receives text for translation, as the web app names them. */
export function receiverText(receiver: AiReceiver | null, lang: Language = language): string {
  if (!receiver) return '';
  const names = (lang === 'es' ? webEs : webEn).ai.receiver;
  if (receiver.local) return names.local;
  return receiver.provider === 'Anthropic' ? fillIn(names.claude, { host: receiver.host ?? '' }) : (receiver.host ?? '');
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
      return fill(entry.text === 'access_expired' ? 'accessExpired' : 'memberLeft', { actor });
    case 'host_changed':
      return fill('hostChanged', { actor, subject });
    case 'exported':
      return fill('exported', { actor });
    case 'imported':
      return fill('imported', { actor });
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
