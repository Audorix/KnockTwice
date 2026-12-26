import { useCallback, useEffect, useId, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { ServiceAccountResponse, WebhookDeliveryResponse, WebhookEvent, WebhookResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { Field, FormAlert } from '../../shared/components/Field';
import { formatDateTime } from '../../shared/format';
import { errorMessage } from '../auth/errors';
import * as api from './integrationsApi';

const pollMs = 5000;
const events: WebhookEvent[] = ['case.created', 'case.assigned', 'case.status_changed', 'case.priority_changed', 'case.tags_changed', 'case.message_added'];
const label = (event: WebhookDeliveryResponse['type']) => `integrations.webhooks.event.${event.replace('.', '_')}`;

/** Runs one action at a time and keeps its error. */
function useAction() {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
      return true;
    } catch (reason) {
      setError(reason);
      return false;
    } finally {
      setBusy(false);
    }
  };
  return { busy, error, setError, run };
}

/** Phase 85: other systems read support cases (service accounts) and hear about changes (webhooks). */
export function OrganizationIntegrationsSection({ organizationId }: { organizationId: string }) {
  const { t } = useTranslation();
  return (
    <section className="cx-card" aria-labelledby="org-integrations-title">
      <h2 id="org-integrations-title" className="cx-card-title">{t('integrations.title')}</h2>
      <p className="cx-muted">{t('integrations.hint')}</p>
      <ServiceAccounts organizationId={organizationId} />
      <Webhooks organizationId={organizationId} />
    </section>
  );
}

/** A key or secret, visible until the person says it is saved. */
function ShownOnce({ text, value, onDone }: { text: string; value: string; onDone: () => void }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  return (
    <div className="alert alert-info" role="status">
      <p className="mb-2">{text}</p>
      <code className="d-block text-break mb-2">{value}</code>
      <div className="d-flex flex-wrap align-items-center gap-2">
        <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => void navigator.clipboard.writeText(value).then(() => setCopied(true), () => undefined)}>
          {t('integrations.copy')}
        </button>
        <button type="button" className="btn btn-sm btn-primary" onClick={onDone}>{t('integrations.done')}</button>
        {copied && <span>{t('integrations.copied')}</span>}
      </div>
    </div>
  );
}

function ServiceAccounts({ organizationId }: { organizationId: string }) {
  const { t, i18n } = useTranslation();
  const id = useId();
  const [confirm, dialog] = useConfirm();
  const { busy, error, setError, run } = useAction();
  const [accounts, setAccounts] = useState<ServiceAccountResponse[] | null>(null);
  const [name, setName] = useState('');
  const [messages, setMessages] = useState(false);
  const [days, setDays] = useState('90');
  const [shown, setShown] = useState<{ name: string; key: string } | null>(null);

  const load = useCallback(() => api.listAccounts(organizationId).then(setAccounts), [organizationId]);
  useEffect(() => {
    load().catch(setError);
  }, [load, setError]);

  const validFor = days ? Number(days) : null;
  const date = (value: string) => formatDateTime(value, i18n.language);
  const create = (event: FormEvent) => {
    event.preventDefault();
    const chosen = name.trim();
    void run(async () => {
      setShown({ name: chosen, key: await api.createAccount(organizationId, chosen, messages, validFor) });
      setName('');
      await load();
    });
  };
  const renew = async (account: ServiceAccountResponse) => {
    const period = t(`integrations.accounts.${days ? `days${days}` : 'never'}`);
    if (!(await confirm({ title: t('integrations.accounts.newKeyTitle', { name: account.name }), text: t('integrations.accounts.newKeyText', { period }), confirmLabel: t('integrations.accounts.newKey') }))) return;
    await run(async () => {
      setShown({ name: account.name, key: await api.replaceKey(organizationId, account.id, validFor) });
      await load();
    });
  };
  const remove = async (account: ServiceAccountResponse) => {
    if (!(await confirm({ title: t('integrations.accounts.removeTitle', { name: account.name }), text: t('integrations.accounts.removeText'), confirmLabel: t('integrations.accounts.remove') }))) return;
    await run(async () => {
      await api.removeAccount(organizationId, account.id);
      await load();
    });
  };
  const validity = (account: ServiceAccountResponse) =>
    !account.expiresAtUtc ? t('integrations.accounts.noEnd')
      : t(new Date(account.expiresAtUtc) <= new Date() ? 'integrations.accounts.expired' : 'integrations.accounts.until', { date: date(account.expiresAtUtc) });

  return (
    <div role="group" aria-labelledby={`${id}-title`}>
      {dialog}
      <h3 id={`${id}-title`} className="h6">{t('integrations.accounts.title')}</h3>
      <p className="cx-muted">{t('integrations.accounts.hint')} {t('integrations.accounts.casesNote')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {shown && <ShownOnce key={shown.key} text={t('integrations.keyOnce', { name: shown.name })} value={shown.key} onDone={() => setShown(null)} />}
      {accounts?.length === 0 && <p>{t('integrations.none')}</p>}
      {accounts && accounts.length > 0 && (
        <ul className="list-unstyled">
          {accounts.map((account) => (
            <li key={account.id} className="cx-deleted-item d-flex flex-wrap align-items-center gap-2">
              <div className="flex-grow-1 text-break">
                <strong>{account.name}</strong>
                <div className="cx-muted small">
                  {t(account.readMessages ? 'integrations.accounts.casesAndMessages' : 'integrations.accounts.cases')} · {t('integrations.accounts.keyEnding', { ending: account.keyEnding })} · {validity(account)}
                </div>
                <div className="cx-muted small">{account.lastUsedAtUtc ? t('integrations.accounts.lastUsed', { date: date(account.lastUsedAtUtc) }) : t('integrations.accounts.neverUsed')}</div>
              </div>
              <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-label={t('integrations.accounts.newKeyNamed', { name: account.name })} onClick={() => void renew(account)}>
                {t('integrations.accounts.newKey')}
              </button>
              <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} aria-label={t('integrations.accounts.removeNamed', { name: account.name })} onClick={() => void remove(account)}>
                {t('integrations.accounts.remove')}
              </button>
            </li>
          ))}
        </ul>
      )}
      <form onSubmit={create}>
        <Field label={t('integrations.name')} placeholder={t('integrations.namePlaceholder')} value={name} maxLength={80} onChange={(e) => setName(e.target.value)} />
        <div className="row g-3 mb-3">
          <div className="col-sm-6">
            <label className="form-label" htmlFor={`${id}-rights`}>{t('integrations.accounts.rights')}</label>
            <select id={`${id}-rights`} className="form-select" value={messages ? 'messages' : 'cases'} onChange={(e) => setMessages(e.target.value === 'messages')}>
              <option value="cases">{t('integrations.accounts.cases')}</option>
              <option value="messages">{t('integrations.accounts.casesAndMessages')}</option>
            </select>
          </div>
          <div className="col-sm-6">
            <label className="form-label" htmlFor={`${id}-days`}>{t('integrations.accounts.expires')}</label>
            <select id={`${id}-days`} className="form-select" value={days} onChange={(e) => setDays(e.target.value)}>
              <option value="90">{t('integrations.accounts.days90')}</option>
              <option value="365">{t('integrations.accounts.days365')}</option>
              <option value="">{t('integrations.accounts.never')}</option>
            </select>
          </div>
        </div>
        <button type="submit" className="btn btn-primary" disabled={busy || !name.trim()}>{t('integrations.accounts.add')}</button>
      </form>
    </div>
  );
}

function Webhooks({ organizationId }: { organizationId: string }) {
  const { t, i18n } = useTranslation();
  const id = useId();
  const [confirm, dialog] = useConfirm();
  const { busy, error, setError, run } = useAction();
  const [webhooks, setWebhooks] = useState<WebhookResponse[] | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [created, setCreated] = useState(0);
  const [open, setOpen] = useState<string | null>(null);
  const [shown, setShown] = useState<{ name: string; secret: string } | null>(null);

  const load = useCallback(() => api.listWebhooks(organizationId).then(setWebhooks), [organizationId]);
  useEffect(() => {
    load().catch(setError);
  }, [load, setError]);
  // While something waits or a history is open, the numbers change without us.
  const watching = open !== null || (webhooks?.some((w) => w.active && w.pending > 0) ?? false);
  useEffect(() => {
    if (!watching) return;
    const timer = setInterval(() => void load().catch(() => undefined), pollMs);
    return () => clearInterval(timer);
  }, [watching, load]);

  const act = (action: () => Promise<unknown>) => run(async () => {
    await action();
    await load();
  });
  const setActive = async (webhook: WebhookResponse) => {
    if (webhook.active && !(await confirm({
      title: t('integrations.webhooks.switchOffTitle', { name: webhook.name }), text: t('integrations.webhooks.switchOffText'), confirmLabel: t('integrations.webhooks.switchOff'),
    }))) return;
    const { name, url, events: chosen, active } = webhook;
    await act(() => api.changeWebhook(organizationId, webhook.id, { name, url, events: chosen, active: !active }));
  };
  const renew = async (webhook: WebhookResponse) => {
    if (!(await confirm({
      title: t('integrations.webhooks.secretTitle', { name: webhook.name }), text: t('integrations.webhooks.secretText'), confirmLabel: t('integrations.webhooks.secret'), tone: 'primary',
    }))) return;
    await act(async () => setShown({ name: webhook.name, secret: await api.replaceSecret(organizationId, webhook.id) }));
  };
  const remove = async (webhook: WebhookResponse) => {
    if (!(await confirm({ title: t('integrations.webhooks.removeTitle', { name: webhook.name }), text: t('integrations.webhooks.removeText'), confirmLabel: t('integrations.webhooks.remove') }))) return;
    await act(() => api.removeWebhook(organizationId, webhook.id));
  };

  return (
    <div role="group" aria-labelledby={`${id}-title`} className="mt-4">
      {dialog}
      <h3 id={`${id}-title`} className="h6">{t('integrations.webhooks.title')}</h3>
      <p className="cx-muted">{t('integrations.webhooks.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {shown && <ShownOnce key={shown.secret} text={t('integrations.secretOnce', { name: shown.name })} value={shown.secret} onDone={() => setShown(null)} />}
      {webhooks?.length === 0 && <p>{t('integrations.none')}</p>}
      {webhooks && webhooks.length > 0 && (
        <ul className="list-unstyled">
          {webhooks.map((webhook) => (
            <li key={webhook.id} className="cx-deleted-item">
              <div className="text-break">
                <strong>{webhook.name}</strong> <span className="cx-muted">({t(webhook.active ? 'integrations.webhooks.on' : 'integrations.webhooks.off')})</span>
                <div className="cx-muted small">{webhook.url}</div>
                <div className="cx-muted small">{webhook.events.map((e) => t(label(e))).join(', ')}</div>
                <div className="cx-muted small">
                  {webhook.lastDeliveredAtUtc
                    ? t('integrations.webhooks.lastDelivered', { date: formatDateTime(webhook.lastDeliveredAtUtc, i18n.language) }) : t('integrations.webhooks.neverDelivered')}
                  {webhook.pending > 0 && <> · {t('integrations.webhooks.waiting', { count: webhook.pending })}</>}
                  {webhook.failed > 0 && <> · {t('integrations.webhooks.failed', { count: webhook.failed })}</>}
                </div>
                {webhook.active && webhook.failures > 0 && <p className="text-danger-emphasis small mb-0">{t('integrations.webhooks.failing')}</p>}
              </div>
              <div className="d-flex flex-wrap gap-2 mt-2">
                <button type="button" className="btn btn-sm btn-outline-primary" aria-expanded={open === webhook.id} aria-label={t('integrations.webhooks.historyNamed', { name: webhook.name })}
                  onClick={() => setOpen(open === webhook.id ? null : webhook.id)}>{t('integrations.webhooks.history')}</button>
                {webhook.active && (
                  <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-label={t('integrations.webhooks.testNamed', { name: webhook.name })}
                    onClick={() => { setOpen(webhook.id); void act(() => api.testWebhook(organizationId, webhook.id)); }}>{t('integrations.webhooks.test')}</button>
                )}
                <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-expanded={editing === webhook.id} aria-label={t('integrations.webhooks.editNamed', { name: webhook.name })}
                  onClick={() => setEditing(editing === webhook.id ? null : webhook.id)}>{t('integrations.webhooks.edit')}</button>
                <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} aria-label={t('integrations.webhooks.secretNamed', { name: webhook.name })}
                  onClick={() => void renew(webhook)}>{t('integrations.webhooks.secret')}</button>
                <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy}
                  aria-label={t(webhook.active ? 'integrations.webhooks.switchOffNamed' : 'integrations.webhooks.switchOnNamed', { name: webhook.name })} onClick={() => void setActive(webhook)}>
                  {t(webhook.active ? 'integrations.webhooks.switchOff' : 'integrations.webhooks.switchOn')}
                </button>
                <button type="button" className="btn btn-sm btn-outline-danger" disabled={busy} aria-label={t('integrations.webhooks.removeNamed', { name: webhook.name })}
                  onClick={() => void remove(webhook)}>{t('integrations.webhooks.remove')}</button>
              </div>
              {editing === webhook.id && (
                <WebhookForm webhook={webhook} busy={busy} onCancel={() => setEditing(null)}
                  onSave={(input) => void act(() => api.changeWebhook(organizationId, webhook.id, { ...input, active: webhook.active })).then((ok) => { if (ok) setEditing(null); })} />
              )}
              {open === webhook.id && <Deliveries organizationId={organizationId} webhook={webhook} onChange={() => void load().catch(() => undefined)} />}
            </li>
          ))}
        </ul>
      )}
      {editing === null && (
        <WebhookForm key={created} busy={busy} onSave={(input) => void act(async () => {
          setShown({ name: input.name, secret: await api.createWebhook(organizationId, input) });
          setCreated((n) => n + 1);
        })} />
      )}
    </div>
  );
}

/** For a new webhook, or for changing one. */
function WebhookForm({ webhook, busy, onSave, onCancel }: { webhook?: WebhookResponse; busy: boolean; onSave: (input: api.WebhookInput) => void; onCancel?: () => void }) {
  const { t } = useTranslation();
  const id = useId();
  const [name, setName] = useState(webhook?.name ?? '');
  const [url, setUrl] = useState(webhook?.url ?? '');
  const [chosen, setChosen] = useState<WebhookEvent[]>(webhook?.events ?? events);
  const submit = (event: FormEvent) => {
    event.preventDefault();
    onSave({ name: name.trim(), url: url.trim(), events: chosen });
  };
  return (
    <form className="mt-3" onSubmit={submit}>
      <Field label={t('integrations.name')} placeholder={t('integrations.namePlaceholder')} value={name} maxLength={80} onChange={(e) => setName(e.target.value)} />
      <Field label={t('integrations.webhooks.url')} type="url" placeholder="https://" value={url} maxLength={1000} onChange={(e) => setUrl(e.target.value)} />
      <fieldset className="mb-3">
        <legend className="form-label fs-6">{t('integrations.webhooks.events')}</legend>
        {events.map((event) => (
          <div key={event} className="form-check">
            <input id={`${id}-${event}`} type="checkbox" className="form-check-input" checked={chosen.includes(event)}
              onChange={(e) => setChosen(e.target.checked ? [...chosen, event] : chosen.filter((c) => c !== event))} />
            <label className="form-check-label" htmlFor={`${id}-${event}`}>{t(label(event))}</label>
          </div>
        ))}
      </fieldset>
      <div className="d-flex flex-wrap gap-2">
        <button type="submit" className="btn btn-primary" disabled={busy || !name.trim() || !url.trim() || chosen.length === 0}>{t(webhook ? 'integrations.webhooks.save' : 'integrations.webhooks.add')}</button>
        {onCancel && <button type="button" className="btn btn-outline-secondary" onClick={onCancel}>{t('integrations.webhooks.cancel')}</button>}
      </div>
    </form>
  );
}

const pageSize = 10;
const maxShown = 50;

/** What was sent in the last 30 days, how it went, and sending it again. */
function Deliveries({ organizationId, webhook, onChange }: { organizationId: string; webhook: WebhookResponse; onChange: () => void }) {
  const { t, i18n } = useTranslation();
  const id = useId();
  const { busy, error, setError, run } = useAction();
  const [state, setState] = useState('all');
  const [take, setTake] = useState(pageSize);
  const [page, setPage] = useState<{ items: WebhookDeliveryResponse[]; total: number } | null>(null);
  const [resent, setResent] = useState(0);

  // Reloaded whenever the webhook's numbers were (every few seconds while this is open).
  useEffect(() => {
    let current = true;
    api.listDeliveries(organizationId, webhook.id, state, take).then((next) => current && setPage(next), (reason) => current && setError(reason));
    return () => {
      current = false;
    };
  }, [organizationId, webhook, state, take, setError]);

  const again = (delivery?: WebhookDeliveryResponse) => run(async () => {
    setResent(0);
    setResent(await api.resend(organizationId, webhook.id, delivery?.id));
    onChange();
  });
  const date = (value: string) => formatDateTime(value, i18n.language);
  return (
    <div className="border rounded p-3 mt-3" role="group" aria-label={t('integrations.webhooks.historyNamed', { name: webhook.name })}>
      <p className="cx-muted">{t('integrations.webhooks.historyHint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      <div className="d-flex flex-wrap align-items-end gap-2 mb-2">
        <div>
          <label className="form-label" htmlFor={`${id}-state`}>{t('integrations.webhooks.state')}</label>
          <select id={`${id}-state`} className="form-select form-select-sm" value={state} onChange={(e) => { setState(e.target.value); setTake(pageSize); }}>
            <option value="all">{t('integrations.webhooks.all')}</option>
            <option value="pending">{t('integrations.webhooks.pending')}</option>
            <option value="delivered">{t('integrations.webhooks.delivered')}</option>
            <option value="failed">{t('integrations.webhooks.failedState')}</option>
          </select>
        </div>
        {webhook.active && webhook.failed > 0 && (
          <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy} onClick={() => void again()}>{t('integrations.webhooks.resendAll')}</button>
        )}
      </div>
      <p className="cx-meta mb-0" role="status">{resent > 0 ? t('integrations.webhooks.resent', { count: resent }) : ''}</p>
      {page?.items.length === 0 && <p className="mb-0">{t('integrations.webhooks.historyEmpty')}</p>}
      <ul className="list-unstyled mb-0">
        {page?.items.map((delivery) => (
          <li key={delivery.id} className="cx-deleted-item">
            <div className="d-flex flex-wrap align-items-center gap-2">
              <div className="flex-grow-1">
                <strong>{t(label(delivery.type))}</strong> <span className="cx-muted small">{date(delivery.createdAtUtc)}</span>
                <div className="small">
                  {t(`integrations.webhooks.${delivery.state === 'failed' ? 'failedState' : delivery.state}`)}
                  {delivery.attempts > 0 && <> · {t('integrations.webhooks.attempts', { count: delivery.attempts })}</>}
                  {delivery.status !== null && <> · {t('integrations.webhooks.answer', { status: delivery.status })}</>}
                  {delivery.attempts > 0 && delivery.nextAttemptAtUtc && <> · {t('integrations.webhooks.next', { date: date(delivery.nextAttemptAtUtc) })}</>}
                </div>
                {delivery.error && delivery.state !== 'delivered' && <div className="cx-muted small">{t(`errors.${delivery.error}`)}</div>}
              </div>
              {webhook.active && delivery.attempts > 0 && (
                <button type="button" className="btn btn-sm btn-outline-primary" disabled={busy}
                  aria-label={t('integrations.webhooks.resendNamed', { event: t(label(delivery.type)), date: date(delivery.createdAtUtc) })} onClick={() => void again(delivery)}>
                  {t('integrations.webhooks.resend')}
                </button>
              )}
            </div>
            <details className="small">
              <summary>{t('integrations.webhooks.content')}</summary>
              <code className="d-block text-break">{delivery.payload}</code>
            </details>
          </li>
        ))}
      </ul>
      {page && page.total > page.items.length && take < maxShown && (
        <button type="button" className="btn btn-sm btn-outline-secondary mt-2" onClick={() => setTake(Math.min(maxShown, take + pageSize))}>{t('integrations.webhooks.more')}</button>
      )}
    </div>
  );
}
