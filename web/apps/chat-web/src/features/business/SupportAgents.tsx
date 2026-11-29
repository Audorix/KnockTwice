import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Avatar } from '../../shared/components/Avatar';
import { errorMessage } from '../auth/errors';
import * as api from './businessApi';

/**
 * Phase 54: your own availability for new support conversations, and the agents of the
 * organization with their availability, connection and load. People who manage support also
 * set each agent's capacity here.
 */
export function SupportAgents({ organizationId, userId }: { organizationId: string; userId: string | undefined }) {
  const { t } = useTranslation();
  const [view, setView] = useState<api.SupportAgentsResponse | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [capacities, setCapacities] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    try {
      const next = await api.getSupportAgents(organizationId);
      setView(next);
      setCapacities(Object.fromEntries(next.agents.map((a) => [a.user.id, String(a.capacity)])));
      setError(null);
    } catch {
      setView(null); // Not support staff: nothing to show.
    }
  }, [organizationId]);

  useEffect(() => {
    void load();
    const timer = window.setInterval(() => void load(), 30_000);
    return () => window.clearInterval(timer);
  }, [load]);

  if (!view) return null;
  const me = view.agents.find((a) => a.user.id === userId);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    try {
      await action();
      await load();
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="cx-support-agents">
      {me && (
        <label className="cx-support-availability">
          <span className={`cx-availability-dot is-${me.availability}`} aria-hidden="true" />
          <span className="visually-hidden">{t('support.agents.yourStatus')}</span>
          <select className="form-select" value={me.availability} disabled={busy}
            onChange={(e) => void run(() => api.setSupportAvailability(organizationId, e.target.value as api.SupportAvailability))}>
            {(['available', 'away', 'offline'] as const).map((value) => <option key={value} value={value}>{t(`support.agents.availability.${value}`)}</option>)}
          </select>
        </label>
      )}
      <details className="cx-support-agents-panel">
        <summary>{t('support.agents.title', { available: view.agents.filter((a) => a.availability === 'available').length, total: view.agents.length })}</summary>
        <div className="cx-support-agents-list" role="region" aria-label={t('support.agents.listLabel')}>
          <p className="cx-muted small mb-2">{t('support.agents.routingHint')}</p>
          {error !== null && <p className="text-danger small mb-2">{errorMessage(error, t)}</p>}
          {view.agents.length === 0 ? <p className="cx-muted mb-0">{t('support.agents.none')}</p> : (
            <ul className="list-unstyled mb-0">
              {view.agents.map((agent) => (
                <li key={agent.user.id} className="cx-support-agent">
                  <Avatar user={agent.user} size="sm" />
                  <div className="cx-support-agent-text">
                    <strong>{agent.user.id === userId ? t('support.you', { name: agent.user.displayName }) : agent.user.displayName}</strong>
                    <span className="cx-meta">
                      <span className={`cx-availability-dot is-${agent.availability}`} aria-hidden="true" />
                      {t(`support.agents.availability.${agent.availability}`)}
                      {agent.availability !== 'offline' && !agent.online && ` · ${t('support.agents.notConnected')}`}
                    </span>
                    <span className={`cx-meta${agent.openCases >= agent.capacity ? ' cx-support-agent-full' : ''}`}>
                      {t('support.agents.load', { open: agent.openCases, capacity: agent.capacity, pending: agent.pendingCases })}
                    </span>
                  </div>
                  {view.canManage && (
                    <form className="cx-support-capacity" onSubmit={(e) => {
                      e.preventDefault();
                      void run(() => api.setSupportCapacity(organizationId, agent.user.id, Number(capacities[agent.user.id])));
                    }}>
                      <label className="visually-hidden" htmlFor={`capacity-${agent.user.id}`}>{t('support.agents.capacityFor', { name: agent.user.displayName })}</label>
                      <input id={`capacity-${agent.user.id}`} className="form-control form-control-sm" type="number" min={1} max={50}
                        value={capacities[agent.user.id] ?? ''} onChange={(e) => setCapacities((c) => ({ ...c, [agent.user.id]: e.target.value }))} />
                      <button type="submit" className="btn btn-outline-secondary btn-sm" disabled={busy || capacities[agent.user.id] === String(agent.capacity)}>
                        {t('support.agents.saveCapacity')}
                      </button>
                    </form>
                  )}
                </li>
              ))}
            </ul>
          )}
        </div>
      </details>
    </div>
  );
}
