import { useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { AiCapabilityResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from './aiApi';

type Kind = 'OpenAICompatible' | 'Anthropic';
const defaultModel = 'claude-opus-5-6';
const claudeAddress = 'https://api.anthropic.com';

/** Phase 88: whether messages may be translated with AI, by whose provider, and how much. Owners decide. */
export function OrganizationAiSection({ organizationId }: { organizationId: string }) {
  const { t, i18n } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [ai, setAi] = useState<AiCapabilityResponse | null>(null);
  const [source, setSource] = useState<'own' | 'shared'>('own');
  const [kind, setKind] = useState<Kind>('Anthropic');
  const [endpoint, setEndpoint] = useState('');
  const [model, setModel] = useState(defaultModel);
  const [key, setKey] = useState('');
  const [limit, setLimit] = useState('1000000');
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
    setLimit(String(value.monthlyTokenLimit));
    if (value.source === 'own') {
      setKind(value.provider ?? 'Anthropic');
      setEndpoint(value.endpoint ?? '');
      setModel(value.model ?? '');
    }
  };
  useEffect(() => {
    let current = true;
    api.getAi(organizationId).then((value) => current && show(value), (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [organizationId]);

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
      const monthlyTokenLimit = Number(limit);
      show(await api.saveAi(organizationId, source === 'shared' ? { source, monthlyTokenLimit }
        : { source, provider: kind, endpoint: endpoint.trim(), model: model.trim(), monthlyTokenLimit, ...(key.trim() ? { key: key.trim() } : {}) }));
      setSaved(true);
    });
  };
  const switchOff = async () => {
    if (!(await confirm({ title: t('ai.offTitle'), text: t('ai.offText'), confirmLabel: t('ai.off') }))) return;
    await run(async () => {
      await api.switchOffAi(organizationId);
      show(await api.getAi(organizationId));
    });
  };
  const switchSupport = async (enabled: boolean) => {
    if (enabled && !(await confirm({ title: t('ai.support.confirmTitle'), text: t('ai.support.confirmText'), confirmLabel: t('ai.support.on'), tone: 'primary' }))) return;
    await run(async () => setAi(await api.setSupportCases(organizationId, enabled)));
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
  const used = now ? now.inputTokens + now.outputTokens : 0;
  const stopped = on && ai.monthlyTokenLimit !== null && used >= ai.monthlyTokenLimit;
  return (
    <section className="cx-card" aria-labelledby="org-ai-title">
      <h2 id="org-ai-title" className="cx-card-title">{t('ai.title')}</h2>
      <p className="cx-muted">{t('ai.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {saved && <FormAlert tone="success">{t('ai.saved')}</FormAlert>}
      {ai && (
        <>
          <p className="cx-admin-state">
            <span className={`cx-dot ${!on ? 'cx-dot-off' : ai.error || stopped ? 'cx-dot-warn' : 'cx-dot-ok'}`} aria-hidden />
            {!on ? t('ai.isOff') : stopped ? t('ai.isStopped') : ai.receiver ? t('ai.isOn', { receiver: api.receiverName(ai.receiver, t) }) : t('ai.cannot')}
          </p>
          {on && ai.error && !saved && <FormAlert tone="danger">{t('ai.problem', { reason: t(`errors.${ai.error}`) })}</FormAlert>}
          {(on || used > 0) && (
            <table className="table table-sm cx-ai-usage">
              <caption className="caption-top">{on && ai.monthlyTokenLimit !== null ? t('ai.usedOf', { used: number(used), limit: number(ai.monthlyTokenLimit) }) : t('ai.used', { used: number(used) })}</caption>
              <thead><tr><th scope="col">{t('ai.month')}</th><th scope="col" className="text-end">{t('ai.sent')}</th><th scope="col" className="text-end">{t('ai.received')}</th><th scope="col" className="text-end">{t('ai.requests')}</th></tr></thead>
              <tbody>
                {ai.usage.map((row) => (
                  <tr key={row.month}><td>{row.month}</td><td className="text-end">{number(row.inputTokens)}</td><td className="text-end">{number(row.outputTokens)}</td><td className="text-end">{number(row.requests)}</td></tr>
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
                    <input id="org-ai-shared" type="radio" name="org-ai-source" className="form-check-input" checked={source === 'shared'} disabled={!ai.offered} onChange={() => setSource('shared')} />
                    <label className="form-check-label" htmlFor="org-ai-shared">{ai.offered ? t('ai.shared', { receiver: api.receiverName(ai.offered, t) }) : t('ai.sharedGone')}</label>
                  </div>
                  <div className="form-check">
                    <input id="org-ai-own" type="radio" name="org-ai-source" className="form-check-input" checked={source === 'own'} onChange={() => setSource('own')} />
                    <label className="form-check-label" htmlFor="org-ai-own">{t('ai.own')}</label>
                  </div>
                </fieldset>
              )}
              {source === 'own' && (
                <>
                  <div className="mb-3">
                    <label className="form-label" htmlFor="org-ai-kind">{t('ai.provider')}</label>
                    <select id="org-ai-kind" className="form-select" value={kind} onChange={(e) => choose(e.target.value as Kind)}>
                      <option value="Anthropic">{t('ai.kinds.claude')}</option>
                      <option value="OpenAICompatible">{t('ai.kinds.compatible')}</option>
                    </select>
                  </div>
                  <div className="mb-3">
                    <label className="form-label" htmlFor="org-ai-endpoint">{t(kind === 'Anthropic' ? 'ai.endpointOptional' : 'ai.endpoint')}</label>
                    <input id="org-ai-endpoint" className="form-control" type="url" required={kind !== 'Anthropic'} maxLength={500} spellCheck={false}
                      placeholder={kind === 'Anthropic' ? claudeAddress : 'https://ai.example.com/v1'} value={endpoint} onChange={(e) => setEndpoint(e.target.value)} />
                  </div>
                  <div className="mb-3">
                    <label className="form-label" htmlFor="org-ai-model">{t('ai.model')}</label>
                    <input id="org-ai-model" className="form-control" required maxLength={200} autoCapitalize="off" spellCheck={false} value={model} onChange={(e) => setModel(e.target.value)} />
                  </div>
                  <div className="mb-3">
                    <label className="form-label" htmlFor="org-ai-key">{t(keyKept ? 'ai.replaceKey' : 'ai.key')}</label>
                    <input id="org-ai-key" className="form-control" type="password" autoComplete="new-password" maxLength={1024} required={kind === 'Anthropic' && !keyKept} value={key} onChange={(e) => setKey(e.target.value)} />
                    <div className="form-text">{t('ai.keyHint')}</div>
                  </div>
                </>
              )}
              <div className="mb-3">
                <label className="form-label" htmlFor="org-ai-limit">{t('ai.limit')}</label>
                <input id="org-ai-limit" className="form-control" type="number" required min={1000} max={1000000000000} step={1} value={limit} onChange={(e) => setLimit(e.target.value)} />
                <div className="form-text">{t('ai.limitHint')}</div>
              </div>
              <div className="d-flex flex-wrap gap-2">
                <button type="submit" className="btn btn-primary" disabled={busy || (source === 'shared' && !ai.offered)}>{busy ? t('auth.working') : t(on ? 'ai.save' : 'ai.on')}</button>
                {on && <button type="button" className="btn btn-outline-danger" disabled={busy} onClick={() => void switchOff()}>{t('ai.off')}</button>}
              </div>
              {source === 'own' && <p className="form-text mb-0">{t('ai.testHint')}</p>}
            </form>
          )}
          {on && (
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
          )}
        </>
      )}
      {dialog}
    </section>
  );
}
