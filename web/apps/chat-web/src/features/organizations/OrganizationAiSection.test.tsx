import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationAiSection } from './OrganizationAiSection';

const url = '/api/v1/organizations/o1/ai/translation';
const csrf = { 'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }) };
const nothing = { month: '2026-12', inputTokens: 0, outputTokens: 0, requests: 0 };
const off = { capability: 'translation', source: 'off', canChange: true, provider: null, endpoint: null, model: null, hasKey: false, monthlyTokenLimit: null, receiver: null, offered: null, error: null, usage: [nothing] };
const claude = {
  ...off, source: 'own', provider: 'Anthropic', endpoint: 'https://api.anthropic.com/', model: 'claude-opus-5-6', hasKey: true, monthlyTokenLimit: 50000,
  receiver: { provider: 'Anthropic', host: 'api.anthropic.com', local: false, shared: false },
};

describe('AI translation of an organization (Phase 88)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('is switched on with a provider of its own, keeps the key and is switched off', async () => {
    const sent: unknown[] = [];
    let current: unknown = off;
    mockFetch({
      ...csrf,
      [`GET ${url}`]: () => json(200, current),
      [`PUT ${url}`]: (init) => {
        sent.push(JSON.parse(String(init?.body)));
        current = claude;
        return json(200, current);
      },
      [`DELETE ${url}`]: () => {
        current = off;
        return new Response(null, { status: 204 });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationAiSection organizationId="o1" />);
    expect(await screen.findByText('Off: no messages are sent to an AI provider.')).toBeInTheDocument();
    expect(screen.queryByRole('radio')).not.toBeInTheDocument(); // Nothing is offered by the installation.
    await user.type(screen.getByLabelText('API key'), 'secret');
    await user.clear(screen.getByLabelText('Tokens per month'));
    await user.type(screen.getByLabelText('Tokens per month'), '50000');
    await user.click(screen.getByRole('button', { name: 'Switch on' }));
    expect(await screen.findByText('On: the text of translated messages is sent to Claude by Anthropic (api.anthropic.com).')).toBeInTheDocument();
    expect(sent).toEqual([{ source: 'own', provider: 'Anthropic', endpoint: '', model: 'claude-opus-5-6', monthlyTokenLimit: 50000, key: 'secret' }]);

    // The key is kept for the same address, and needed for another one.
    expect(screen.getByLabelText('New API key (leave empty to keep the saved one)')).toHaveValue('');
    await user.clear(screen.getByLabelText(/^Address/));
    expect(screen.getByLabelText('New API key (leave empty to keep the saved one)')).not.toBeRequired();
    await user.type(screen.getByLabelText(/^Address/), 'https://gateway.example.org');
    expect(screen.getByLabelText('API key')).toBeRequired();
    await user.selectOptions(screen.getByLabelText('Service'), 'OpenAICompatible');
    expect(screen.getByLabelText('Address (API base URL)')).toHaveValue('');
    expect(screen.getByLabelText('API key')).not.toBeRequired(); // Self-hosted servers often have none.

    await user.click(screen.getByRole('button', { name: 'Switch off' }));
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Switch off' }));
    expect(await screen.findByText('Off: no messages are sent to an AI provider.')).toBeInTheDocument();
  });

  it('offers the provider of the installation', async () => {
    let sent: unknown;
    const offered = { provider: 'Ollama', host: null, local: true, shared: true };
    mockFetch({
      ...csrf,
      [`GET ${url}`]: () => json(200, { ...off, offered }),
      [`PUT ${url}`]: (init) => {
        sent = JSON.parse(String(init?.body));
        return json(200, { ...off, source: 'shared', offered, receiver: offered, monthlyTokenLimit: 1000000 });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationAiSection organizationId="o1" />);
    expect(await screen.findByLabelText('Use the provider of this installation (an AI server in this installation’s own network)')).toBeChecked();
    expect(screen.queryByLabelText('API key')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Switch on' }));
    expect(await screen.findByText(/^On: .* own network\.$/)).toBeInTheDocument();
    expect(sent).toEqual({ source: 'shared', monthlyTokenLimit: 1000000 });
  });

  it('translates support cases only after the owner has confirmed it (Phase 90)', async () => {
    const sent: unknown[] = [];
    mockFetch({
      ...csrf,
      [`GET ${url}`]: () => json(200, { ...claude, supportCases: false }),
      [`PUT ${url}/support`]: (init) => {
        const body = JSON.parse(String(init?.body)) as { enabled: boolean };
        sent.push(body);
        return json(200, { ...claude, supportCases: body.enabled });
      },
    });
    const user = userEvent.setup();
    render(<OrganizationAiSection organizationId="o1" />);
    expect(await screen.findByText('Off: support cases are not translated automatically.')).toBeInTheDocument();
    expect(screen.getByText(/^Check the quality first/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Translate support cases' }));
    expect(sent).toHaveLength(0);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Translate support cases' }));
    expect(await screen.findByText('On: support cases are translated both ways.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Stop translating support cases' }));
    expect(await screen.findByText('Off: support cases are not translated automatically.')).toBeInTheDocument();
    expect(sent).toEqual([{ enabled: true }, { enabled: false }]);
  });

  it('shows administrators usage, the limit and failures without letting them change anything', async () => {
    mockFetch({
      [`GET ${url}`]: () =>
        json(200, { ...claude, canChange: false, error: 'ai_key_rejected', usage: [{ month: '2026-12', inputTokens: 40000, outputTokens: 12000, requests: 310 }, { month: '2026-11', inputTokens: 5, outputTokens: 6, requests: 1 }] }),
    });
    render(<OrganizationAiSection organizationId="o1" />);
    expect(await screen.findByText('Paused: this month’s limit is reached.')).toBeInTheDocument();
    expect(screen.getByRole('table', { name: 'This month: 52,000 of 50,000 tokens' })).toBeInTheDocument();
    expect(screen.getByText('The last request failed: The AI provider did not accept the API key.')).toBeInTheDocument();
    expect(screen.getByText('Only owners of the organization can change this.')).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});
