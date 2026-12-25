import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { OrganizationFileStoreSection } from './OrganizationFileStoreSection';

const path = '/api/v1/organizations/o1/file-stores';
const library = { id: 's1', provider: 'microsoft', name: 'Chat files', address: 'https://contoso.sharepoint.com/sites/Team/Chat', tenantId: 'contoso.com', clientId: 'app-1', active: true, files: 1, bytes: 2048 };

describe('Document storage of an organization (Phase 83)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('starts with the normal storage, sets up a shared drive with its key and never shows the key again', async () => {
    let sent: unknown;
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, []),
      [`PUT ${path}`]: (init) => {
        sent = JSON.parse(String(init?.body));
        return json(200, [{ ...library, provider: 'google', name: 'Chat documents', tenantId: '', clientId: 'app@demo.iam.gserviceaccount.com', files: 0, bytes: 0 }]);
      },
    });
    const user = userEvent.setup();
    render(<OrganizationFileStoreSection organizationId="o1" />);
    expect(await screen.findByText("New documents are kept in the installation's storage.")).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('Kind of storage'), 'google');
    expect(screen.queryByLabelText('Tenant ID or domain')).not.toBeInTheDocument();
    await user.type(screen.getByLabelText('Address of the shared drive'), 'https://drive.google.com/drive/folders/0A');
    const save = screen.getByRole('button', { name: 'Check and use for new documents' });
    expect(save).toBeDisabled();
    await user.click(screen.getByLabelText(/Service account key/));
    await user.paste('{"type":"service_account"}');
    await user.click(save);
    expect(await screen.findByText('Chat documents')).toBeInTheDocument();
    expect(sent).toEqual({ provider: 'google', address: 'https://drive.google.com/drive/folders/0A', credential: '{"type":"service_account"}' });
    expect(screen.getByLabelText(/Service account key/)).toHaveValue('');
  });

  it('shows what the drive keeps, explains a refusal and stops only after asking', async () => {
    let active = true;
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET ${path}`]: () => json(200, [{ ...library, active }]),
      [`PUT ${path}`]: () => json(409, { code: 'file_store_access_denied' }),
      [`DELETE ${path}/s1`]: () => { active = false; return new Response(null, { status: 204 }); },
    });
    const user = userEvent.setup();
    render(<OrganizationFileStoreSection organizationId="o1" />);
    expect(await screen.findByText(/New documents are stored here · 1 document, 2/)).toBeInTheDocument();
    // The saved secret is enough for the same app.
    await user.click(screen.getByRole('button', { name: 'Check and use for new documents' }));
    expect(await screen.findByText(/may not store files there/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Stop using Chat files' }));
    await user.click(screen.getAllByRole('button', { name: 'Stop using' }).at(-1)!);
    expect(await screen.findByText(/Only keeps earlier documents/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Stop using Chat files' })).not.toBeInTheDocument();
  });
});
