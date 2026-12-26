import { useEffect, useState, type FormEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { AiCapabilityResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from './aiApi';
import { SpeechTrial } from './SpeechTrial';

type Kind = 'OpenAICompatible' | 'Anthropic';
const defaultModel = 'claude-opus-5-6';
const claudeAddress = 'https://api.anthropic.com';

/** Phase 88: whether messages may be translated with AI, by whose provider, and how much. Owners decide. */
export function OrganizationAiSection({ organizationId }: { organizationId: string }) {
  return (
    <CapabilitySection organizationId={organizationId} capability="translation">
      {({ ai, busy, run, setAi, confirm }) => <SupportCases organizationId={organizationId} ai={ai} busy={busy} run={run} setAi={setAi} confirm={confirm} />}
    </CapabilitySection>
  );
}

/** Phase 91: speech-to-text has a provider and a limit of its own, in minutes of audio. */
export function OrganizationSpeechSection({ organizationId }: { organizationId: string }) {
  return (
    <CapabilitySection organizationId={organizationId} capability="speech">
      {({ refresh, ...parts }) => (
        <>
          <VoiceNotes organizationId={organizationId} {...parts} />
          {parts.ai.canChange && <SpeechTrial organizationId={organizationId} onFinished={refresh} />}
        </>
      )}
    </CapabilitySection>
  );
}

interface Parts {
  ai: AiCapabilityResponse;
  busy: boolean;
  run: (action: () => Promise<void>) => Promise<void>;
  setAi: (value: AiCapabilityResponse) => void;
  /** Reads usage and errors again, without touching what is typed. */
  refresh: () => void;
  confirm: ReturnType<typeof useConfirm>[0];
}

/** Provider, limit and usage of one capability. What only it has comes below, while it is on. */
function CapabilitySection({ organizationId, capability, children }: { organizationId: string; capability: api.AiCapability; children: (parts: Parts) => ReactNode }) {
  const speech = capability === 'speech';
  const id = speech ? 'org-speech' : 'org-ai';
  const text = (key: string) => (speech ? `ai.speech.${key}` : `ai.${key}`);
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [ai, setAi] = useState<AiCapabilityResponse | null>(null);
  const [source, setSource] = useState<'own' | 'shared'>('own');
  const [kind, setKind] = useState<Kind>(speech ? 'OpenAICompatible' : 'Anthropic');
  const [endpoint, setEndpoint] = useState('');
  const [model, setModel] = useState(speech ? '' : defaultModel);
  const [key, setKey] = useState('');
  const [limit, setLimit] = useState(speech ? '600' : '1000000');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);

  const show = (value: AiCapabilityResponse) => {
    setAi(value);
    setKey('');
    if (value.source === 'off') {
      if (value.offered) setSource('shared');
      return;
    }
    setSource(value.source);
    setLimit(String(speech ? value.monthlyMinuteLimit : value.monthlyTokenLimit));
    if (value.source === 'own') {
      setKind(value.provider ?? 'Anthropic');
      setEndpoint(value.endpoint ?? '');
      setModel(value.model ?? '');
    }
  };
  useEffect(() => {
    let current = true;
    api.getAi(organizationId, capability).then((value) => current && show(value), (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [organizationId, capability]);

  const run = async (action: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    setSaved(false);
    try {
      await action();
    } catch (reason) {
      setError(reason);
    } finally {
      setBusy(false);
    }
  };
  const save = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      const amount = speech ? { monthlyMinuteLimit: Number(limit) } : { monthlyTokenLimit: Number(limit) };
      show(await api.saveAi(organizationId, capability, source === 'shared' ? { source, ...amount }
        : { source, provider: kind, endpoint: endpoint.trim(), model: model.trim(), ...amount, ...(key.trim() ? { key: key.trim() } : {}) }));
      setSaved(true);
    });
  };
  const switchOff = async () => {
    if (!(await confirm({ title: t(text('offTitle')), text: t(text('offText')), confirmLabel: t('ai.off') }))) return;
    await run(async () => {
      await api.switchOffAi(organizationId, capability);
      show(await api.getAi(organizationId, capability));
    });
  };
  const choose = (value: Kind) => {
    setKind(value);
    setEndpoint(value === ai?.provider ? ai.endpoint ?? '' : '');
    setModel(value === ai?.provider ? ai.model ?? '' : value === 'Anthropic' ? defaultModel : '');
  };

  const number = (value: number) => value.toLocaleString(i18n.language);
  const on = ai !== null && ai.source !== 'off';
  const sameAddress = (value: string) => (value.trim() || (kind === 'Anthropic' ? claudeAddress : '')).replace(/\/+$/, '');
  const keyKept = ai?.hasKey === true && kind === ai.provider && sameAddress(endpoint) === (ai.endpoint ?? '').replace(/\/+$/, '');
  const now = ai?.usage[0];
  // Speech is counted in seconds and told in minutes.
  const amountOf = (row: AiCapabilityResponse['usage'][number]) => (speech ? (row.audioSeconds ?? 0) / 60 : row.inputTokens + row.outputTokens);
  const used = now ? amountOf(now) : 0;
  const most = ai === null ? null : speech ? ai.monthlyMinuteLimit ?? null : ai.monthlyTokenLimit;
  const stopped = on && most !== null && used >= most;
  const amount = (value: number) => (speech ? value.toLocaleString(i18n.language, { maximumFractionDigits: 1 }) : number(value));
  return (
    <section className="cx-card" aria-labelledby={`${id}-title`}>
      <h2 id={`${id}-title`} className="cx-card-title">{t(text('title'))}</h2>
      <p className="cx-muted">{t(text('hint'))}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {saved && <FormAlert tone="success">{t(text('saved'))}</FormAlert>}
      {ai && (
        <>
          <p className="cx-admin-state">
            <span className={`cx-dot ${!on ? 'cx-dot-off' : ai.error || stopped ? 'cx-dot-warn' : 'cx-dot-ok'}`} aria-hidden />
            {!on ? t(text('isOff')) : stopped ? t('ai.isStopped') : ai.receiver ? t(text('isOn'), { receiver: api.receiverName(ai.receiver, t) }) : t('ai.cannot')}
          </p>
          {on && ai.error && !saved && <FormAlert tone="danger">{t('ai.problem', { reason: t(`errors.${ai.error}`) })}</FormAlert>}
          {(on || used > 0) && (
            <table className="table table-sm cx-ai-usage">
              <caption className="caption-top">{on && most !== null ? t(text('usedOf'), { used: amount(used), limit: number(most) }) : t(text('used'), { used: amount(used) })}</caption>
              <thead><tr><th scope="col">{t('ai.month')}</th>{speech ? <th scope="col" className="text-end">{t('ai.speech.minutes')}</th> : <><th scope="col" className="text-end">{t('ai.sent')}</th><th scope="col" className="text-end">{t('ai.received')}</th></>}<th scope="col" className="text-end">{t('ai.requests')}</th></tr></thead>
              <tbody>
                {ai.usage.map((row) => (
                  <tr key={row.month}><td>{row.month}</td>{speech ? <td className="text-end">{amount(amountOf(row))}</td> : <><td className="text-end">{number(row.inputTokens)}</td><td className="text-end">{number(row.outputTokens)}</td></>}<td className="text-end">{number(row.requests)}</td></tr>
                ))}
              </tbody>
            </table>
          )}
          {!ai.canChange && <p className="cx-muted">{t('ai.ownersOnly')}</p>}
          {ai.canChange && (
            <form onSubmit={save}>
              {(ai.offered || ai.source === 'shared') && (
                <fieldset className="mb-3">
                  <legend className="form-label fs-6">{t('ai.source')}</legend>
                  <div className="form-check">
                    <input id={`${id}-shared`} type="radio" name={`${id}-source`} className="form-check-input" checked={source === 'shared'} disabled={!ai.offered} onChange={() => setSource('shared')} />
                    <label className="form-check-label" htmlFor={`${id}-shared`}>{ai.offered ? t('ai.shared', { receiver: api.receiverName(ai.offered, t) }) : t('ai.sharedGone')}</label>
                  </div>
                  <div className="form-check">
                    <input id={`${id}-own`} type="radio" name={`${id}-source`} className="form-check-input" checked={source === 'own'} onChange={() => setSource('own')} />
                    <label className="form-check-label" htmlFor={`${id}-own`}>{t('ai.own')}</label>
                  </div>
                </fieldset>
              )}
              {source === 'own' && (
                <>
                  {!speech && <div className="mb-3">
                    <label className="form-label" htmlFor={`${id}-kind`}>{t('ai.provider')}</label>
                    <select id={`${id}-kind`} className="form-select" value={kind} onChange={(e) => choose(e.target.value as Kind)}>
                      <option value="Anthropic">{t('ai.kinds.claude')}</option>
                      <option value="OpenAICompatible">{t('ai.kinds.compatible')}</option>
                    </select>
                  </div>}
                  <div className="mb-3">
                    <label className="form-label" htmlFor={`${id}-endpoint`}>{t(kind === 'Anthropic' ? 'ai.endpointOptional' : 'ai.endpoint')}</label>
                    <input id={`${id}-endpoint`} className="form-control" type="url" required={kind !== 'Anthropic'} maxLength={500} spellCheck={false}
                      placeholder={kind === 'Anthropic' ? claudeAddress : 'https://ai.example.com/v1'} value={endpoint} onChange={(e) => setEndpoint(e.target.value)} />
                    {speech && <div className="form-text">{t('ai.speech.endpointHint')}</div>}
                  </div>
                  <div className="mb-3">
                    <label className="form-label" htmlFor={`${id}-model`}>{t('ai.model')}</label>
                    <input id={`${id}-model`} className="form-control" required maxLength={200} autoCapitalize="off" spellCheck={false} value={model} onChange={(e) => setModel(e.target.value)} />
                  </div>
                  <div className="mb-3">
                    <label className="form-label" htmlFor={`${id}-key`}>{t(keyKept ? 'ai.replaceKey' : 'ai.key')}</label>
                    <input id={`${id}-key`} className="form-control" type="password" autoComplete="new-password" maxLength={1024} required={kind === 'Anthropic' && !keyKept} value={key} onChange={(e) => setKey(e.target.value)} />
                    <div className="form-text">{t('ai.keyHint')}</div>
                  </div>
                </>
              )}
              <div className="mb-3">
                <label className="form-label" htmlFor={`${id}-limit`}>{t(text('limit'))}</label>
                <input id={`${id}-limit`} className="form-control" type="number" required min={speech ? 1 : 1000} max={speech ? 10000000 : 1000000000000} step={1} value={limit} onChange={(e) => setLimit(e.target.value)} />
                <div className="form-text">{t(text('limitHint'))}</div>
              </div>
              <div className="d-flex flex-wrap gap-2">
                <button type="submit" className="btn btn-primary" disabled={busy || (source === 'shared' && !ai.offered)}>{busy ? t('auth.working') : t(on ? 'ai.save' : 'ai.on')}</button>
                {on && <button type="button" className="btn btn-outline-danger" disabled={busy} onClick={() => void switchOff()}>{t('ai.off')}</button>}
              </div>
              {source === 'own' && <p className="form-text mb-0">{t(text('testHint'))}</p>}
            </form>
          )}
          {on && children({ ai, busy, run, setAi, confirm, refresh: () => void api.getAi(organizationId, capability).then(setAi, () => undefined) })}
        </>
      )}
      {dialog}
    </section>
  );
}

/** Phase 90: cases translated both ways, after the owner has checked the quality. */
/** Phase 92: a switch of its own. Whoever allowed the provider has not decided that members send it their voice notes. */
function VoiceNotes({ organizationId, ai, busy, run, setAi, confirm }: { organizationId: string } & Omit<Parts, 'refresh'>) {
  const { t } = useTranslation();
  const change = async (allowed: boolean) => {
    if (allowed && !(await confirm({ title: t('ai.voiceNotes.confirmTitle'), text: t('ai.voiceNotes.confirmText'), confirmLabel: t('ai.voiceNotes.on'), tone: 'primary' }))) return;
    await run(async () => setAi(await api.setVoiceNotes(organizationId, allowed)));
  };
  return (
    <div className="mt-4">
      <h3 className="fs-6">{t('ai.voiceNotes.title')}</h3>
      <p className="cx-muted mb-2">{t('ai.voiceNotes.hint')}</p>
      <p className="cx-admin-state">
        <span className={`cx-dot ${ai.voiceNotes ? 'cx-dot-ok' : 'cx-dot-off'}`} aria-hidden /> {t(ai.voiceNotes ? 'ai.voiceNotes.isOn' : 'ai.voiceNotes.isOff')}
      </p>
      {ai.canChange && (
        <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => void change(!ai.voiceNotes)}>
          {t(ai.voiceNotes ? 'ai.voiceNotes.off' : 'ai.voiceNotes.on')}
        </button>
      )}
    </div>
  );
}

function SupportCases({ organizationId, ai, busy, run, setAi, confirm }: { organizationId: string } & Omit<Parts, 'refresh'>) {
  const { t } = useTranslation();
  const switchSupport = async (enabled: boolean) => {
    if (enabled && !(await confirm({ title: t('ai.support.confirmTitle'), text: t('ai.support.confirmText'), confirmLabel: t('ai.support.on'), tone: 'primary' }))) return;
    await run(async () => setAi(await api.setSupportCases(organizationId, enabled)));
  };
  return (
    <div className="mt-4">
      <h3 className="fs-6">{t('ai.support.title')}</h3>
      <p className="cx-muted mb-2">{t('ai.support.hint')}</p>
      <p className="cx-admin-state">
        <span className={`cx-dot ${ai.supportCases ? 'cx-dot-ok' : 'cx-dot-off'}`} aria-hidden /> {t(ai.supportCases ? 'ai.support.isOn' : 'ai.support.isOff')}
      </p>
      {!ai.supportCases && <FormAlert tone="info">{t('ai.support.check')}</FormAlert>}
      {ai.canChange && (
        <button type="button" className="btn btn-outline-secondary" disabled={busy} onClick={() => void switchSupport(!ai.supportCases)}>
          {t(ai.supportCases ? 'ai.support.off' : 'ai.support.on')}
        </button>
      )}
    </div>
  );
}
