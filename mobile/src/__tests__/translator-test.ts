import type { TranslationAvailability } from '@contracts';
import { ApiError } from '../api/client';
import { Translator } from '../chat/translator';
import { languageName, receiverText, webText } from '../i18n';

const on: TranslationAvailability = { available: true, reason: null, receiver: null, automatic: true };
const message = (id: string, body = `text ${id}`, actor = 'ana') =>
  ({ id, body, kind: 'message', deletedAtUtc: null, actor: { id: actor } }) as Parameters<Translator['translate']>[0];
const settle = () => new Promise((resolve) => setTimeout(resolve, 5));

function start(state: TranslationAvailability | null, translate: (id: string) => Promise<string>) {
  const asked: string[] = [];
  const translator = new Translator(
    {
      check: async () => state,
      translate: (id, language) => {
        asked.push(`${id} ${language}`);
        return translate(id);
      },
      setAutomatic: async (automatic) => ({ ...on, automatic }),
    },
    'es', 'ben', () => undefined,
  );
  return { translator, asked };
}

describe('Translator', () => {
  it('translates messages on the screen once, but not one’s own', async () => {
    const { translator, asked } = start(on, async (id) => `[es] ${id}`);
    await translator.check();
    const list = [message('m1'), message('m2'), message('m3'), message('mine', 'hi', 'ben')];
    translator.seen(list);
    expect(asked).toEqual(['m1 es', 'm2 es']); // Two at a time.
    await settle();
    translator.seen(list);
    await settle();
    expect(asked).toEqual(['m1 es', 'm2 es', 'm3 es']);
    expect(translator.find(list[0]!)?.text).toBe('[es] m1');

    // An edited message is translated again.
    const edited = message('m1', 'other');
    expect(translator.find(edited)).toBeUndefined();
    translator.seen([edited]);
    expect(asked).toHaveLength(4);
  });

  it('keeps what was asked for when automatic translation stops', async () => {
    const { translator } = start(on, async (id) => `[es] ${id}`);
    await translator.check();
    translator.seen([message('m1')]);
    await translator.translate(message('m2'));
    await settle();
    await translator.setAutomatic(false);
    expect(translator.find(message('m1'))).toBeUndefined();
    expect(translator.find(message('m2'))?.text).toBe('[es] m2');
  });

  it('waits after a general failure until it is resumed', async () => {
    let fail = true;
    const { translator, asked } = start(on, async (id) => {
      if (fail) throw new ApiError('http', { status: 503, code: 'ai_provider_unavailable' });
      return id;
    });
    await translator.check();
    const list = ['a', 'b', 'c', 'd'].map((id) => message(id));
    translator.seen(list);
    await settle();
    translator.seen(list);
    expect(asked).toHaveLength(2);
    expect(translator.problem).not.toBeNull();
    fail = false;
    translator.resume();
    translator.seen(list);
    await settle();
    expect(translator.find(list[3]!)?.text).toBe('d');
  });

  it('shows why one message failed, and offers nothing on servers without translation', async () => {
    const { translator } = start({ ...on, automatic: false }, async () => {
      throw new ApiError('http', { status: 503, code: 'ai_declined' });
    });
    await translator.check();
    await translator.translate(message('m1'));
    expect(translator.find(message('m1'))?.error).toBeInstanceOf(ApiError);

    const old = start(null, async () => '');
    await old.translator.check();
    expect(old.translator.canTranslate(message('m1'))).toBe(false);
  });

  it('uses the web app’s texts and languages', () => {
    expect(webText('action', { language: languageName('fr') }, 'en')).toBe('Translate to Français');
    expect(receiverText({ provider: 'Anthropic', host: 'api.anthropic.com', local: false, shared: false }, 'en')).toBe('Claude by Anthropic (api.anthropic.com)');
  });
});
