import { Fragment, useState } from 'react';
import { Image, Linking, Pressable, Text, View } from 'react-native';
import type { ConversationEntryResponse, LinkedDocumentResponse, MessageAttachmentResponse } from '@contracts';
import { formatSize, isImage } from '@/files';
import { describeEntry, errorText, formatTime, languageName, t, webText } from '@/i18n';
import { usePalette } from '@/theme';
import { hasReacted } from './rules';
import type { Translated } from './translator';
import { VoiceText, type Transcription } from './useTranscriber';

export interface BubbleActions {
  /** Full URL of a file's content (images load with the cookie session). */
  contentUrl: (attachmentId: string) => string;
  openFile: (file: MessageAttachmentResponse) => void;
  toggleReaction: (entry: ConversationEntryResponse, emoji: string) => void;
  showActions: (entry: ConversationEntryResponse) => void;
  /** Phase 89: the message in the reader's language, once there is one. */
  translation?: (entry: ConversationEntryResponse) => Translated | undefined;
  /** Phase 92: voice notes as text. */
  transcription?: Transcription;
  /** Absent inside a thread. */
  openThread?: (entry: ConversationEntryResponse) => void;
  /** For event lines ("started the conversation" reads differently in a direct chat). */
  conversationType?: 'direct' | 'group' | 'website' | 'channel';
}

/** One timeline entry: a message with its files, reactions and thread summary, or an event line. */
export function MessageBubble({
  entry,
  mine,
  userId,
  actions,
  highlighted,
}: {
  entry: ConversationEntryResponse;
  mine: boolean;
  userId?: string;
  actions: BubbleActions;
  /** Opened from search or Activity: shown with a border for a few seconds. */
  highlighted?: boolean;
}) {
  const palette = usePalette();
  if (entry.kind !== 'message') {
    return <Text style={{ color: palette.muted, fontSize: 12, textAlign: 'center' }}>{describeEntry(entry, actions.conversationType)}</Text>;
  }
  const deleted = !!entry.deletedAtUtc;
  const files = deleted ? [] : (entry.attachments ?? []);
  const documents = deleted ? [] : (entry.documents ?? []);
  const reactions = deleted ? [] : (entry.reactions ?? []);
  const thread = entry.thread;
  return (
    <View style={{ alignSelf: mine ? 'flex-end' : 'flex-start', maxWidth: '85%', gap: 4 }}>
      <Pressable
        accessibilityHint={deleted ? undefined : t.messageActions}
        disabled={deleted}
        onLongPress={() => actions.showActions(entry)}
        delayLongPress={350}
        style={{
          padding: 10,
          borderRadius: 12,
          backgroundColor: mine ? palette.mine : palette.surface,
          gap: 6,
          borderWidth: 2,
          borderColor: highlighted ? palette.primary : 'transparent',
        }}
      >
        {!mine && <Text style={{ color: palette.primary, fontWeight: '700' }}>{entry.actor?.displayName ?? t.someone}</Text>}
        {entry.pinned && !deleted && <Text style={{ color: palette.muted, fontSize: 12 }}>📌 {t.pinned}</Text>}
        {deleted ? (
          <Text style={{ color: palette.muted, fontStyle: 'italic' }}>{t.deleted}</Text>
        ) : (
          !!entry.body && <MessageText body={entry.body} translation={actions.translation?.(entry)} />
        )}
        {!!entry.translatedTo && !entry.deletedAtUtc && (
          <Text style={{ color: palette.muted, fontSize: 12 }}>🌐 {webText('sentAs', { language: languageName(entry.translatedTo) })}</Text>
        )}
        {files.map((file) => (
          <Fragment key={file.id}>
            <FileItem file={file} url={actions.contentUrl(file.id)} onOpen={() => actions.openFile(file)} />
            {file.kind === 'audio' && <VoiceText file={file} transcription={actions.transcription} />}
          </Fragment>
        ))}
        {documents.map((document) => (
          <DocumentItem key={document.url} document={document} />
        ))}
        <Text style={{ color: palette.muted, fontSize: 11, alignSelf: 'flex-end' }}>
          {formatTime(entry.createdAtUtc)}
          {entry.editedAtUtc && !deleted ? ` · ${t.edited}` : ''}
          {entry.importedFrom && !deleted ? ` · ${t.imported}` : ''}
        </Text>
      </Pressable>
      {reactions.length > 0 && (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, alignSelf: mine ? 'flex-end' : 'flex-start' }}>
          {reactions.map((r) => {
            const reacted = hasReacted(reactions, r.emoji, userId);
            return (
              <Pressable
                key={r.emoji}
                accessibilityRole="button"
                accessibilityLabel={t.reaction(r.emoji, r.count, reacted)}
                accessibilityState={{ selected: reacted }}
                onPress={() => actions.toggleReaction(entry, r.emoji)}
                style={{ flexDirection: 'row', gap: 4, paddingHorizontal: 8, paddingVertical: 3, borderRadius: 12, borderWidth: 1, borderColor: reacted ? palette.primary : palette.border, backgroundColor: palette.bg }}
              >
                <Text>{r.emoji}</Text>
                <Text style={{ color: palette.text }}>{r.count}</Text>
              </Pressable>
            );
          })}
        </View>
      )}
      {actions.openThread && thread && thread.replyCount > 0 && (
        <Pressable accessibilityRole="button" onPress={() => actions.openThread?.(entry)} style={{ alignSelf: mine ? 'flex-end' : 'flex-start', paddingVertical: 2 }}>
          <Text style={{ color: palette.primary, fontWeight: '600' }}>
            {t.replies(thread.replyCount)}
            {thread.unread ? ` · ${t.newReplies(thread.unread)}` : ''}
          </Text>
        </Pressable>
      )}
    </View>
  );
}

/** A message's text: as written, or translated with the original one tap away. */
function MessageText({ body, translation }: { body: string; translation: Translated | undefined }) {
  const palette = usePalette();
  const [showOriginal, setShowOriginal] = useState(false);
  const small = { color: palette.muted, fontSize: 12 };
  const text = (value: string) => (
    <Text style={{ color: palette.text, fontSize: 16 }} selectable>
      {value}
    </Text>
  );
  const same = translation?.text?.trim() === body.trim();
  if (!translation?.text || same) {
    return (
      <>
        {text(body)}
        {translation && !translation.automatic && same && <Text style={small}>{webText('same', { language: languageName(translation.language) })}</Text>}
        {translation && !translation.automatic && translation.text === undefined && translation.error === undefined && <Text style={small}>{webText('working')}</Text>}
        {translation?.error !== undefined && (
          <Text accessibilityRole="alert" style={{ color: palette.danger, fontSize: 12 }}>
            {webText('failed')} {errorText(translation.error)}
          </Text>
        )}
      </>
    );
  }
  return (
    <>
      {text(translation.text)}
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 8 }}>
        <Text style={small}>🌐 {webText('done', { language: languageName(translation.language) })}</Text>
        <Pressable accessibilityRole="button" accessibilityState={{ expanded: showOriginal }} hitSlop={8} onPress={() => setShowOriginal((shown) => !shown)}>
          <Text style={{ color: palette.primary, fontSize: 12, fontWeight: '600' }}>{webText(showOriginal ? 'hideOriginal' : 'showOriginal')}</Text>
        </Pressable>
      </View>
      {showOriginal && (
        <View accessibilityLabel={webText('original')} style={{ borderStartWidth: 2, borderColor: palette.primary, paddingStart: 8 }}>
          {text(body)}
        </View>
      )}
    </>
  );
}

/** Phases 81 and 82: a document on a company drive. It opens there, with the reader's own access. */
function DocumentItem({ document }: { document: LinkedDocumentResponse }) {
  const palette = usePalette();
  const drive = document.provider === 'google' ? 'Google Drive' : 'OneDrive / SharePoint';
  return (
    <Pressable
      accessibilityRole="link"
      accessibilityLabel={t.openDocument(document.name, drive)}
      disabled={!/^https:\/\//i.test(document.url)}
      onPress={() => void Linking.openURL(document.url).catch(() => undefined)}
      style={{ flexDirection: 'row', alignItems: 'center', gap: 8, padding: 8, borderRadius: 8, backgroundColor: palette.bg, borderWidth: 1, borderColor: palette.border }}
    >
      <Text style={{ fontSize: 20 }}>🔗</Text>
      <View style={{ flexShrink: 1 }}>
        <Text numberOfLines={1} style={{ color: palette.text, fontWeight: '600' }}>
          {document.name}
        </Text>
        <Text style={{ color: palette.muted, fontSize: 12 }}>{drive}</Text>
      </View>
    </Pressable>
  );
}

function FileItem({ file, url, onOpen }: { file: MessageAttachmentResponse; url: string; onOpen: () => void }) {
  const palette = usePalette();
  if (isImage(file)) {
    return (
      <Pressable accessibilityRole="imagebutton" accessibilityLabel={t.openFile(file.fileName)} onPress={onOpen}>
        <Image source={{ uri: url }} resizeMode="cover" style={{ width: 220, height: 220, borderRadius: 8, backgroundColor: palette.border }} />
      </Pressable>
    );
  }
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={t.openFile(file.fileName)}
      onPress={onOpen}
      style={{ flexDirection: 'row', alignItems: 'center', gap: 8, padding: 8, borderRadius: 8, backgroundColor: palette.bg, borderWidth: 1, borderColor: palette.border }}
    >
      <Text style={{ fontSize: 20 }}>{file.kind === 'audio' ? '🎵' : file.kind === 'video' ? '🎬' : '📄'}</Text>
      <View style={{ flexShrink: 1 }}>
        <Text numberOfLines={1} style={{ color: palette.text, fontWeight: '600' }}>
          {file.fileName}
        </Text>
        <Text style={{ color: palette.muted, fontSize: 12 }}>{formatSize(file.size)}</Text>
      </View>
    </Pressable>
  );
}
