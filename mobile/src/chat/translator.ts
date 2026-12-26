import type { ConversationEntryResponse, TranslationAvailability } from '@contracts';
import { ApiError } from '../api/client';

/** One message's translation; without a text or an error it is under way. */
export interface Translated {
  source: string;
  language: string;
  automatic: boolean;
  text?: string;
  error?: unknown;
}

type Message = Pick<ConversationEntryResponse, 'id' | 'body' | 'deletedAtUtc' | 'actor' | 'kind'>;

export interface TranslatorCalls {
  /** Null where the server does not offer it (older servers, or no permission). */
  check: () => Promise<TranslationAvailability | null>;
  translate: (messageId: string, language: string) => Promise<string>;
  setAutomatic: (automatic: boolean) => Promise<TranslationAvailability>;
}

/** These concern every message, so automatic translation waits instead of failing again and again. */
const general = new Set(['ai_provider_unavailable', 'ai_key_rejected', 'ai_rate_limited', 'ai_request_rejected']);
const unavailable = new Set(['ai_off', 'ai_not_configured', 'ai_not_offered', 'ai_not_allowed', 'ai_limit_reached']);
const atOnce = 2;

/**
 * Translations of one conversation for its reader (Phase 89), as in the web app: on request, or
 * automatically for the messages on the screen.
 */
export class Translator {
  state: TranslationAvailability | null = null;
  /** Automatic translation waits because the provider failed. */
  problem: unknown = null;
  private readonly results = new Map<string, Translated>();
  private readonly asked = new Set<string>();
  private waiting: Message[] = [];
  private active = 0;

  constructor(
    private readonly calls: TranslatorCalls,
    readonly language: string,
    private readonly userId: string | undefined,
    private readonly changed: () => void,
  ) {}

  get available() {
    return this.state?.available === true;
  }

  get automatic() {
    return this.state?.automatic === true;
  }

  async check() {
    this.state = await this.calls.check().catch(() => null);
    this.changed();
  }

  canTranslate(entry: Message) {
    return this.available && entry.kind === 'message' && !entry.deletedAtUtc && !!entry.body && entry.actor?.id !== this.userId;
  }

  /** The translation of the text as it is now: an edited message needs a new one. */
  find(entry: Message): Translated | undefined {
    const result = this.results.get(entry.id);
    return result?.source === (entry.body ?? '') ? result : undefined;
  }

  /** The messages on the screen; each text is asked for once. */
  seen(entries: readonly Message[]) {
    if (!this.automatic || this.problem !== null) return;
    for (const entry of entries) {
      const key = `${entry.id}:${entry.body}`;
      if (!this.canTranslate(entry) || this.asked.has(key) || this.find(entry)) continue;
      this.asked.add(key);
      this.waiting.push(entry);
    }
    this.next();
  }

  translate(entry: Message) {
    return this.run(entry, false);
  }

  async setAutomatic(on: boolean) {
    if (!on) this.waiting = [];
    this.state = await this.calls.setAutomatic(on);
    if (!on) {
      // Translations made on request stay.
      for (const [id, result] of this.results) if (result.automatic) this.results.delete(id);
    }
    this.resume();
  }

  /** Tries again after a problem. */
  resume() {
    this.asked.clear();
    this.problem = null;
    this.changed();
  }

  private next() {
    while (this.active < atOnce && this.waiting.length > 0) {
      const entry = this.waiting.shift()!;
      this.active++;
      void this.run(entry, true).finally(() => {
        this.active--;
        this.next();
      });
    }
  }

  private async run(entry: Message, automatic: boolean) {
    const base = { source: entry.body ?? '', language: this.language, automatic };
    this.results.set(entry.id, base);
    this.changed();
    try {
      const text = await this.calls.translate(entry.id, this.language);
      // Switched off in the meantime: the original stays.
      if (automatic && !this.automatic) this.results.delete(entry.id);
      else this.results.set(entry.id, { ...base, text });
    } catch (error) {
      const code = error instanceof ApiError ? (error.code ?? (error.kind === 'http' ? '' : 'ai_provider_unavailable')) : '';
      if (unavailable.has(code)) await this.check();
      if (automatic && (general.has(code) || unavailable.has(code))) {
        this.waiting = [];
        this.asked.clear();
        this.results.delete(entry.id);
        if (general.has(code)) this.problem = error;
      } else {
        this.results.set(entry.id, { ...base, error });
      }
    }
    this.changed();
  }
}
