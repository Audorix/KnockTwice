import * as SecureStore from 'expo-secure-store';
import { useCallback, useEffect, useMemo, useReducer } from 'react';
import { Alert, Pressable, Text, View } from 'react-native';
import type { ConversationEntryResponse, MessageAttachmentResponse } from '@contracts';
import { ApiError } from '@/api/client';
import { knockTwice } from '@/api/knockTwice';
import { errorText, formatTime, receiverText, t, transcriptText } from '@/i18n';
import { useSession } from '@/session';
import { usePalette } from '@/theme';
import { Transcriber } from './transcriber';

/** Voice notes of a conversation as text, and asking the person before one goes to a receiver for the first time. */
export function useTranscriber(conversationId: string, entries: readonly ConversationEntryResponse[]) {
  const { api, user } = useSession();
  const [version, changed] = useReducer((n: number) => n + 1, 0);
  const userId = user?.id;
  const transcriber = useMemo(
    () =>
      new Transcriber(
        {
          check: async () => (api ? await knockTwice.transcription(api, conversationId) : null),
          find: (id) => knockTwice.transcript(api!, id),
          ask: (id) => knockTwice.askForTranscript(api!, id),
          cancel: (id) => knockTwice.cancelTranscript(api!, id),
        },
        changed,
      ),
    [api, conversationId],
  );
  useEffect(() => () => transcriber.stop(), [transcriber]);
  const wanted = entries.some((e) => !e.deletedAtUtc && e.attachments?.some((a) => a.kind === 'audio' && a.transcript == null));
  useEffect(() => {
    if (wanted) void transcriber.check();
  }, [transcriber, wanted]);

  const ask = useCallback(
    async (attachmentId: string) => {
      const receiver = receiverText(transcriber.state?.receiver ?? null);
      // SecureStore keys allow only letters, digits, ".", "-" and "_".
      const key = `knocktwice.transcription.${userId}`;
      if ((await SecureStore.getItemAsync(key).catch(() => null)) !== receiver) {
        const yes = await new Promise<boolean>((resolve) =>
          Alert.alert(transcriptText('consentTitle'), transcriptText('consentText', { receiver }), [
            { text: t.cancel, style: 'cancel', onPress: () => resolve(false) },
            { text: transcriptText('action'), onPress: () => resolve(true) },
          ], { cancelable: true, onDismiss: () => resolve(false) }),
        );
        if (!yes) return;
        await SecureStore.setItemAsync(key, receiver).catch(() => undefined);
      }
      await transcriber.ask(attachmentId);
    },
    [transcriber, userId],
  );
  // A new object after every change, so that messages are drawn again.
  return useMemo(() => ({ transcriber, ask: (id: string) => void ask(id), version }), [ask, transcriber, version]);
}

export type Transcription = ReturnType<typeof useTranscriber>;

/** Under a voice note: its text, or the way to it. */
export function VoiceText({ file, transcription }: { file: MessageAttachmentResponse; transcription: Transcription | undefined }) {
  const palette = usePalette();
  const small = { color: palette.muted, fontSize: 12 };
  const { job = null, error } = transcription?.transcriber.find(file.id) ?? {};
  const text = file.transcript ?? (job?.state === 'done' ? job.text : null);
  if (text != null) {
    return text ? (
      <View style={{ borderStartWidth: 2, borderColor: palette.primary, paddingStart: 8 }}>
        <Text style={small}>{transcriptText('label')}</Text>
        <Text style={{ color: palette.text, fontSize: 16 }} selectable>
          {text}
        </Text>
      </View>
    ) : (
      <Text style={small}>{transcriptText('nothing')}</Text>
    );
  }
  if (!transcription) return null;
  const { transcriber, ask } = transcription;
  const link = (title: string, onPress: () => void) => (
    <Pressable accessibilityRole="button" hitSlop={8} onPress={onPress}>
      <Text style={{ color: palette.primary, fontSize: 13, fontWeight: '600' }}>{title}</Text>
    </Pressable>
  );
  if (job?.state === 'waiting' || job?.state === 'running') {
    return (
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', columnGap: 12 }}>
        <Text style={small}>
          {job.state === 'running' ? transcriptText('running') : job.nextAttemptAt ? transcriptText('again', { time: formatTime(job.nextAttemptAt) }) : transcriptText('waiting')}
        </Text>
        {job.canCancel && link(transcriptText('cancel'), () => void transcriber.cancel(file.id))}
      </View>
    );
  }
  const problem = error !== undefined ? errorText(error) : job?.error ? errorText(new ApiError('http', { status: 409, code: job.error })) : null;
  return (
    <>
      {problem !== null && (
        <Text accessibilityRole="alert" style={{ color: palette.danger, fontSize: 12 }}>
          {transcriptText('failed')} {problem}
        </Text>
      )}
      {transcriber.available && link(transcriptText(job?.state === 'failed' ? 'retry' : 'action'), () => ask(file.id))}
    </>
  );
}
