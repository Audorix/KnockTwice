import type { TranscriptionAvailability, VoiceTranscript } from '@contracts';
import { ApiError } from '../api/client';
import { Transcriber } from '../chat/transcriber';
import { transcriptText } from '../i18n';

const on: TranscriptionAvailability = { available: true, reason: null, receiver: null };
const job = (state: VoiceTranscript['state'], more: Partial<VoiceTranscript> = {}): VoiceTranscript => ({ state, text: null, error: null, nextAttemptAt: null, canCancel: state === 'running', ...more });
const settle = (ms = 40) => new Promise((resolve) => setTimeout(resolve, ms));

function start(answers: (VoiceTranscript | Error)[], check: () => TranscriptionAvailability | null = () => on) {
  const calls: string[] = [];
  const answer = (name: string) => async (id: string) => {
    calls.push(`${name} ${id}`);
    const next = answers.shift()!;
    if (next instanceof Error) throw next;
    return next;
  };
  const transcriber = new Transcriber({ check: async () => check(), find: answer('find'), ask: answer('ask'), cancel: answer('cancel') }, () => undefined, 5);
  return { transcriber, calls };
}

describe('Transcriber', () => {
  it('asks once and looks until the text is there', async () => {
    const { transcriber, calls } = start([job('waiting'), new Error('offline'), job('running'), job('done', { text: 'Hello' })]);
    await transcriber.check();
    expect(transcriber.available).toBe(true);
    await transcriber.ask('v1');
    for (let i = 0; i < 100 && transcriber.find('v1')?.job?.state !== 'done'; i++) await settle(20);
    await settle(); // It does not look again.
    expect(calls).toEqual(['ask v1', 'find v1', 'find v1', 'find v1']);
    expect(transcriber.find('v1')?.job?.text).toBe('Hello');
    expect(transcriber.find('v2')).toBeUndefined();
  });

  it('stops looking when it is cancelled or the screen is closed', async () => {
    const { transcriber, calls } = start([job('running'), job('cancelled'), job('running')]);
    await transcriber.ask('v1');
    await transcriber.cancel('v1');
    await settle();
    expect(calls).toEqual(['ask v1', 'cancel v1']);
    await transcriber.ask('v1');
    transcriber.stop();
    await settle();
    expect(calls).toEqual(['ask v1', 'cancel v1', 'ask v1']);
  });

  it('is no longer offered once it is switched off', async () => {
    let state = on;
    const { transcriber } = start([new ApiError('http', { status: 409, code: 'ai_off' })], () => state);
    await transcriber.check();
    state = { ...on, available: false, reason: 'ai_off' };
    await transcriber.ask('v1');
    expect(transcriber.available).toBe(false);
    expect(transcriber.find('v1')?.error).toBeInstanceOf(ApiError);
  });

  it('uses the web app’s texts', () => {
    expect(transcriptText('action', {}, 'es')).toBe('Convertir en texto');
    expect(transcriptText('again', { time: '10:15' }, 'en')).toBe('Trying again at 10:15');
  });
});
