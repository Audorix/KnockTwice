import type { TranscriptionAvailability, VoiceTranscript } from '@contracts';
import { ApiError } from '../api/client';

export interface TranscriberCalls {
  /** Null where the server does not offer it. */
  check: () => Promise<TranscriptionAvailability | null>;
  find: (attachmentId: string) => Promise<VoiceTranscript>;
  ask: (attachmentId: string) => Promise<VoiceTranscript>;
  cancel: (attachmentId: string) => Promise<VoiceTranscript>;
}

/** What this person has asked for: how far it is, or why it failed. */
export interface Asked {
  job: VoiceTranscript | null;
  error?: unknown;
}

const unavailable = new Set(['ai_off', 'ai_not_configured', 'ai_not_offered', 'ai_not_allowed', 'ai_limit_reached']);
const unfinished = (job: VoiceTranscript | null | undefined) => job?.state === 'waiting' || job?.state === 'running';

/** Phase 92: voice notes of one conversation as text, as in the web app. The message brings the text to everybody. */
export class Transcriber {
  state: TranscriptionAvailability | null = null;
  private readonly asked = new Map<string, Asked>();
  private readonly timers = new Map<string, ReturnType<typeof setTimeout>>();
  private stopped = false;

  constructor(
    private readonly calls: TranscriberCalls,
    private readonly changed: () => void,
    private readonly pollMs = 2000,
  ) {}

  get available() {
    return this.state?.available === true;
  }

  find(attachmentId: string) {
    return this.asked.get(attachmentId);
  }

  async check() {
    this.stopped = false;
    this.state = await this.calls.check().catch(() => null);
    this.changed();
  }

  ask(attachmentId: string) {
    return this.run(attachmentId, () => this.calls.ask(attachmentId));
  }

  cancel(attachmentId: string) {
    return this.run(attachmentId, () => this.calls.cancel(attachmentId));
  }

  /** The screen is closed: nobody waits here any more. The server goes on. */
  stop() {
    this.stopped = true;
    for (const timer of this.timers.values()) clearTimeout(timer);
    this.timers.clear();
  }

  private async run(attachmentId: string, call: () => Promise<VoiceTranscript>) {
    try {
      this.set(attachmentId, { job: await call() });
    } catch (error) {
      this.set(attachmentId, { job: null, error });
      if (error instanceof ApiError && unavailable.has(error.code ?? '')) await this.check();
    }
  }

  private set(attachmentId: string, value: Asked) {
    this.asked.set(attachmentId, value);
    clearTimeout(this.timers.get(attachmentId));
    this.timers.delete(attachmentId);
    if (unfinished(value.job) && !this.stopped) this.timers.set(attachmentId, setTimeout(() => void this.look(attachmentId), this.pollMs));
    this.changed();
  }

  private async look(attachmentId: string) {
    const before = this.asked.get(attachmentId);
    // Without a connection it looks again later.
    const job = await this.calls.find(attachmentId).catch(() => before?.job ?? null);
    if (!this.stopped && this.asked.get(attachmentId) === before) this.set(attachmentId, { job });
  }
}
