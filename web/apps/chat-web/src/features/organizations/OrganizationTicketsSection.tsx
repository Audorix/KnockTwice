import { useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { TicketField, TicketSystemResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { errorMessage } from '../auth/errors';
import * as api from '../business/ticketsApi';

const allFields: TicketField[] = ['priority', 'tags', 'customerName', 'customerEmail'];

/** Phase 86: the connection to the organization's Zendesk, and what may be sent there. */
export function OrganizationTicketsSection({ organizationId }: { organizationId: string }) {
  const { t } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [system, setSystem] = useState<TicketSystemResponse | null>(null);
  const [account, setAccount] = useState('');
  const [clientId, setClientId] = useState('');
  const [clientSecret, setClientSecret] = useState('');
  const [fields, setFields] = useState<TicketField[]>([]);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);

  const show = (value: TicketSystemResponse) => {
    setSystem(value);
    setAccount(value.account ?? '');
    setClientId(value.clientId ?? '');
    setClientSecret('');
    setFields(value.fields);
  };
  useEffect(() => {
    let current = true;
    api.getSystem(organizationId).then((value) => current && show(value), (reason) => current && setError(reason));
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
      show(await api.saveSystem(organizationId, { account: account.trim(), clientId: clientId.trim(), ...(clientSecret ? { clientSecret } : {}), fields }));
      setSaved(true);
    });
  };
  const remove = async () => {
    if (!(await confirm({ title: t('tickets.settings.removeTitle'), text: t('tickets.settings.removeText'), confirmLabel: t('tickets.settings.remove') }))) return;
    await run(async () => {
      await api.removeSystem(organizationId);
      show(await api.getSystem(organizationId));
    });
  };

  // The saved secret belongs to one client of one account.
  const secretNeeded = !system?.account || account.trim() !== system.account || clientId.trim() !== system.clientId;
  return (
    <section className="cx-card" aria-labelledby="org-tickets-title">
      <h2 id="org-tickets-title" className="cx-card-title">{t('tickets.settings.title')}</h2>
      <p className="cx-muted">{t('tickets.settings.hint')}</p>
      {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
      {saved && <FormAlert tone="success">{t('tickets.settings.saved')}</FormAlert>}
      {system?.error && !saved && <FormAlert tone="danger">{t('tickets.settings.problem', { reason: t(`errors.${system.error}`) })}</FormAlert>}
      {system && (
        <form onSubmit={save}>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-tickets-account">{t('tickets.settings.account')}</label>
            <input id="org-tickets-account" className="form-control" required maxLength={200} placeholder="example.zendesk.com" autoCapitalize="off" spellCheck={false} value={account} onChange={(e) => setAccount(e.target.value)} />
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-tickets-client">{t('tickets.settings.client')}</label>
            <input id="org-tickets-client" className="form-control" required maxLength={200} autoComplete="off" autoCapitalize="off" spellCheck={false} value={clientId} onChange={(e) => setClientId(e.target.value)} />
            <div className="form-text">{t('tickets.settings.clientHint')}</div>
          </div>
          <div className="mb-3">
            <label className="form-label" htmlFor="org-tickets-secret">{t(secretNeeded ? 'tickets.settings.secret' : 'tickets.settings.replaceSecret')}</label>
            <input id="org-tickets-secret" className="form-control" type="password" autoComplete="new-password" maxLength={1024} required={secretNeeded} value={clientSecret} onChange={(e) => setClientSecret(e.target.value)} />
          </div>
          <fieldset className="mb-3">
            <legend className="form-label fs-6">{t('tickets.settings.fields')}</legend>
            <p className="form-text mt-0">{t('tickets.settings.fieldsHint')}</p>
            {allFields.map((field) => (
              <div className="form-check" key={field}>
                <input id={`org-tickets-${field}`} type="checkbox" className="form-check-input" checked={fields.includes(field)}
                  onChange={(e) => setFields(e.target.checked ? [...fields, field] : fields.filter((f) => f !== field))} />
                <label className="form-check-label" htmlFor={`org-tickets-${field}`}>{t(`tickets.fields.${field}`)}</label>
              </div>
            ))}
            {fields.includes('customerEmail') && <p className="form-text">{t('tickets.emailHint')}</p>}
          </fieldset>
          <div className="d-flex flex-wrap gap-2">
            <button type="submit" className="btn btn-primary" disabled={busy || !account.trim() || !clientId.trim() || (secretNeeded && !clientSecret)}>
              {busy ? t('auth.working') : t('tickets.settings.save')}
            </button>
            {system.account && <button type="button" className="btn btn-outline-danger" disabled={busy} onClick={() => void remove()}>{t('tickets.settings.remove')}</button>}
          </div>
        </form>
      )}
      {dialog}
    </section>
  );
}
