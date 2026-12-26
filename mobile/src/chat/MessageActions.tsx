import { Modal, Pressable, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ConversationEntryResponse, MessageAttachmentResponse } from '@contracts';
import { languageName, t, webText } from '@/i18n';
import { usePalette } from '@/theme';
import { hasReacted, quickEmoji } from './rules';

export interface MessageActionHandlers {
  toggleReaction: (entry: ConversationEntryResponse, emoji: string) => void;
  /** Absent inside a thread or on a thread reply. */
  openThread?: (entry: ConversationEntryResponse) => void;
  /** Phase 89: into the reader's language; absent when this message cannot be translated. */
  translate?: { language: string; run: (entry: ConversationEntryResponse) => void };
  togglePin?: (entry: ConversationEntryResponse) => void;
  toggleFilePin?: (file: MessageAttachmentResponse) => void;
}

/** The long-press sheet: react, reply in a thread, and pin the message or its files for everyone. */
export function MessageActions({
  entry,
  userId,
  pinnedFileIds,
  handlers,
  onClose,
}: {
  entry: ConversationEntryResponse | null;
  userId?: string;
  pinnedFileIds: ReadonlySet<string>;
  handlers: MessageActionHandlers;
  onClose: () => void;
}) {
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const run = (action: () => void) => {
    onClose();
    action();
  };
  return (
    <Modal visible={!!entry} transparent animationType="slide" onRequestClose={onClose}>
      <Pressable accessibilityLabel={t.close} onPress={onClose} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
      {entry && (
        <View accessibilityLabel={t.messageActions} style={{ backgroundColor: palette.bg, paddingTop: 12, paddingBottom: insets.bottom + 8, borderTopLeftRadius: 16, borderTopRightRadius: 16 }}>
          <View style={{ flexDirection: 'row', justifyContent: 'space-around', paddingHorizontal: 12, paddingBottom: 8 }}>
            {quickEmoji.map((emoji) => {
              const reacted = hasReacted(entry.reactions, emoji, userId);
              return (
                <Pressable
                  key={emoji}
                  accessibilityRole="button"
                  accessibilityLabel={emoji}
                  accessibilityState={{ selected: reacted }}
                  onPress={() => run(() => handlers.toggleReaction(entry, emoji))}
                  style={{ padding: 8, borderRadius: 24, backgroundColor: reacted ? palette.mine : palette.surface }}
                >
                  <Text style={{ fontSize: 26 }}>{emoji}</Text>
                </Pressable>
              );
            })}
          </View>
          {handlers.openThread && !entry.threadRootId && <Row label={t.replyInThread} onPress={() => run(() => handlers.openThread!(entry))} />}
          {handlers.translate && (
            <Row label={webText('action', { language: languageName(handlers.translate.language) })} onPress={() => run(() => handlers.translate!.run(entry))} />
          )}
          {handlers.togglePin && <Row label={entry.pinned ? t.unpin : t.pin} onPress={() => run(() => handlers.togglePin!(entry))} />}
          {handlers.toggleFilePin &&
            (entry.attachments ?? []).map((file) => (
              <Row
                key={file.id}
                label={pinnedFileIds.has(file.id) ? t.unpinFile(file.fileName) : t.pinFile(file.fileName)}
                onPress={() => run(() => handlers.toggleFilePin!(file))}
              />
            ))}
          <Row label={t.cancel} onPress={onClose} muted />
        </View>
      )}
    </Modal>
  );
}

function Row({ label, onPress, muted }: { label: string; onPress: () => void; muted?: boolean }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      style={({ pressed }) => ({ paddingVertical: 14, paddingHorizontal: 20, backgroundColor: pressed ? palette.surface : 'transparent' })}
    >
      <Text numberOfLines={1} style={{ color: muted ? palette.muted : palette.text, fontSize: 16 }}>
        {label}
      </Text>
    </Pressable>
  );
}
