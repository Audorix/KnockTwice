import { useEffect, useRef, useState } from 'react';
import { Modal, Pressable, Switch, Text, TextInput, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { AttachmentLimitsResponse, ConversationEntryResponse } from '@contracts';
import { knockTwice, type LocalFile } from '@/api/knockTwice';
import { formatSize, pickDocuments, pickPhotos, uploadState, waitUntilReady } from '@/files';
import { errorText, t } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { newClientMessageId } from '@/timeline';

interface Upload {
  key: string;
  name: string;
  id?: string;
  status: 'uploading' | 'waiting' | 'ready' | 'failed';
}

interface Pending {
  clientMessageId: string;
  body: string;
  attachmentIds: string[];
  alsoInConversation: boolean;
  failed: boolean;
}

/**
 * Writes and sends messages, with photos and files uploaded first. Each message keeps its client
 * message id on every retry, so the server stores it once.
 */
export function Composer({
  conversationId,
  threadRootId,
  knownClientIds,
  onSaved,
  onError,
}: {
  conversationId: string;
  /** Set inside a thread: replies go there, with the option to show them in the conversation too. */
  threadRootId?: string;
  /** Client ids already in the timeline (a realtime event can arrive before the send call returns). */
  knownClientIds: ReadonlySet<string>;
  onSaved: (entry: ConversationEntryResponse) => void;
  onError: (message: string | null) => void;
}) {
  const { api } = useSession();
  const palette = usePalette();
  const insets = useSafeAreaInsets();
  const [draft, setDraft] = useState('');
  const [uploads, setUploads] = useState<Upload[]>([]);
  const [pending, setPending] = useState<Pending[]>([]);
  const [alsoInConversation, setAlsoInConversation] = useState(false);
  const [menu, setMenu] = useState(false);
  const limits = useRef<AttachmentLimitsResponse | null>(null);

  useEffect(() => {
    setPending((list) => (list.some((m) => knownClientIds.has(m.clientMessageId)) ? list.filter((m) => !knownClientIds.has(m.clientMessageId)) : list));
  }, [knownClientIds]);

  const update = (key: string, change: Partial<Upload>) => setUploads((list) => list.map((u) => (u.key === key ? { ...u, ...change } : u)));

  const attach = async (pick: () => Promise<LocalFile[]>) => {
    setMenu(false);
    if (!api) return;
    try {
      limits.current ??= await knockTwice.limits(api);
      const picked = await pick();
      if (picked.length === 0) return;
      const max = limits.current.maxPerMessage;
      if (uploads.length + picked.length > max) {
        onError(t.tooMany(max));
        return;
      }
      const tooLarge = picked.find((f) => f.size !== undefined && f.size > limits.current!.maxFileSize);
      if (tooLarge) {
        onError(t.tooLarge(formatSize(limits.current.maxFileSize)));
        return;
      }
      onError(null);
      for (const file of picked) void upload(file);
    } catch (err) {
      onError(errorText(err));
    }
  };

  const upload = async (file: LocalFile) => {
    if (!api) return;
    const key = newClientMessageId();
    setUploads((list) => [...list, { key, name: file.name, status: 'uploading' }]);
    try {
      const saved = await knockTwice.upload(api, conversationId, file);
      const state = uploadState(saved.status);
      update(key, { id: saved.id, status: state });
      if (state === 'waiting') update(key, { status: await waitUntilReady(api, saved.id) });
    } catch (err) {
      update(key, { status: 'failed' });
      onError(errorText(err));
    }
  };

  const remove = (item: Upload) => {
    setUploads((list) => list.filter((u) => u.key !== item.key));
    if (api && item.id && item.status !== 'failed') void knockTwice.discardUpload(api, item.id).catch(() => undefined);
  };

  const deliver = async (message: Pending) => {
    if (!api) return;
    setPending((p) => p.map((m) => (m.clientMessageId === message.clientMessageId ? { ...m, failed: false } : m)));
    try {
      const saved = await knockTwice.send(api, conversationId, { ...message, threadRootId: threadRootId ?? null });
      onSaved(saved);
      setPending((p) => p.filter((m) => m.clientMessageId !== message.clientMessageId));
      onError(null);
    } catch (err) {
      setPending((p) => p.map((m) => (m.clientMessageId === message.clientMessageId ? { ...m, failed: true } : m)));
      onError(errorText(err));
    }
  };

  const busy = uploads.some((u) => u.status === 'uploading' || u.status === 'waiting');
  const ready = uploads.filter((u) => u.status === 'ready' && u.id).map((u) => u.id!);
  const canSend = !busy && (draft.trim().length > 0 || ready.length > 0);

  const send = () => {
    if (!canSend) return;
    const message: Pending = { clientMessageId: newClientMessageId(), body: draft.trim(), attachmentIds: ready, alsoInConversation: !!threadRootId && alsoInConversation, failed: false };
    setDraft('');
    setUploads((list) => list.filter((u) => u.status !== 'ready'));
    setPending((p) => [...p, message]);
    void deliver(message);
  };

  return (
    <View>
      {pending.map((m) => (
        <Pressable
          key={m.clientMessageId}
          accessibilityRole={m.failed ? 'button' : undefined}
          disabled={!m.failed}
          onPress={() => void deliver(m)}
          style={{ alignSelf: 'flex-end', maxWidth: '85%', margin: 8, marginBottom: 0, padding: 10, borderRadius: 12, backgroundColor: palette.mine, opacity: 0.7 }}
        >
          {!!m.body && <Text style={{ color: palette.text }}>{m.body}</Text>}
          {m.attachmentIds.length > 0 && <Text style={{ color: palette.muted }}>📎 {m.attachmentIds.length}</Text>}
          <Text style={{ color: m.failed ? palette.danger : palette.muted, fontSize: 12, marginTop: 4 }}>{m.failed ? t.notSent : t.sending}</Text>
        </Pressable>
      ))}
      {uploads.length > 0 && (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6, paddingHorizontal: 8, paddingTop: 8 }}>
          {uploads.map((u) => (
            <Pressable
              key={u.key}
              accessibilityRole="button"
              accessibilityLabel={t.removeFile(u.name)}
              onPress={() => remove(u)}
              style={{ maxWidth: '100%', paddingHorizontal: 10, paddingVertical: 6, borderRadius: 14, borderWidth: 1, borderColor: u.status === 'failed' ? palette.danger : palette.border, backgroundColor: palette.surface }}
            >
              <Text numberOfLines={1} style={{ color: palette.text }}>
                {u.name} ✕
              </Text>
              {u.status !== 'ready' && (
                <Text style={{ color: u.status === 'failed' ? palette.danger : palette.muted, fontSize: 12 }}>
                  {u.status === 'uploading' ? t.uploading : u.status === 'waiting' ? t.scanning : t.uploadFailed}
                </Text>
              )}
            </Pressable>
          ))}
        </View>
      )}
      {threadRootId && (
        <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingHorizontal: 12, paddingTop: 6 }}>
          <Text style={{ color: palette.text, flexShrink: 1 }}>{t.alsoInConversation}</Text>
          <Switch accessibilityLabel={t.alsoInConversation} value={alsoInConversation} onValueChange={setAlsoInConversation} />
        </View>
      )}
      <View style={{ flexDirection: 'row', gap: 8, padding: 8, borderTopWidth: 1, borderTopColor: palette.border, marginTop: 8 }}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={t.attach}
          onPress={() => setMenu(true)}
          style={{ justifyContent: 'center', alignItems: 'center', width: 40, borderRadius: 20, backgroundColor: palette.surface, borderWidth: 1, borderColor: palette.border }}
        >
          <Text style={{ color: palette.primary, fontSize: 22, fontWeight: '700' }}>+</Text>
        </Pressable>
        <TextInput
          accessibilityLabel={t.messagePlaceholder}
          placeholder={t.messagePlaceholder}
          placeholderTextColor={palette.muted}
          value={draft}
          onChangeText={setDraft}
          multiline
          style={{ flex: 1, maxHeight: 120, borderWidth: 1, borderColor: palette.border, borderRadius: 18, paddingHorizontal: 14, paddingVertical: 8, color: palette.text, backgroundColor: palette.surface }}
        />
        <Pressable
          accessibilityRole="button"
          accessibilityLabel={t.send}
          accessibilityState={{ disabled: !canSend }}
          disabled={!canSend}
          onPress={send}
          style={{ justifyContent: 'center', paddingHorizontal: 16, borderRadius: 18, backgroundColor: palette.primary, opacity: canSend ? 1 : 0.5 }}
        >
          <Text style={{ color: palette.onPrimary, fontWeight: '700' }}>{t.send}</Text>
        </Pressable>
      </View>
      <Modal visible={menu} transparent animationType="slide" onRequestClose={() => setMenu(false)}>
        <Pressable accessibilityLabel={t.close} onPress={() => setMenu(false)} style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.35)' }} />
        <View style={{ backgroundColor: palette.bg, paddingTop: 8, paddingBottom: insets.bottom + 8, borderTopLeftRadius: 16, borderTopRightRadius: 16 }}>
          {[
            { label: t.photos, onPress: () => void attach(pickPhotos) },
            { label: t.documents, onPress: () => void attach(pickDocuments) },
            { label: t.cancel, onPress: () => setMenu(false) },
          ].map((row) => (
            <Pressable key={row.label} accessibilityRole="button" onPress={row.onPress} style={{ paddingVertical: 14, paddingHorizontal: 20 }}>
              <Text style={{ color: palette.text, fontSize: 16 }}>{row.label}</Text>
            </Pressable>
          ))}
        </View>
      </Modal>
    </View>
  );
}
