import { beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import { resetCsrfToken } from '../../shared/api/httpClient';
import { json, mockFetch } from '../../test/fetchRoutes';
import { WidgetsSection } from './WidgetsSection';

const org = 'o-1';
const ana = { id: 'u-ana', displayName: 'Ana', avatar: { initials: 'A' } };
const ben = { id: 'u-ben', displayName: 'Ben', avatar: { initials: 'B' } };
const widget = {
  id: 'w-1', organizationId: org, name: 'Shop', title: 'Shop', welcomeMessage: null, accentColor: '#0b6e66', position: 'right', defaultLanguage: 'auto',
  allowAnonymous: true, enabled: false, allowedOrigins: [], responders: [ana], createdAtUtc: '2026-11-23T10:00:00Z', updatedAtUtc: '2026-11-23T10:00:00Z',
};

describe('WidgetsSection', () => {
  beforeAll(async () => {
    await initI18n();
  });

  beforeEach(async () => {
    resetCsrfToken();
    await i18n.changeLanguage('en');
  });

  it('creates a widget, shows its secret once and saves its settings', async () => {
    let saved: Record<string, unknown> | null = null;
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET /api/v1/organizations/${org}/widgets`]: () => json(200, []),
      [`POST /api/v1/organizations/${org}/widgets`]: () => json(201, { widget, signingSecret: 's3cr3t-value' }),
      [`PUT /api/v1/organizations/${org}/widgets/w-1`]: (init) => {
        saved = JSON.parse(String(init?.body)) as Record<string, unknown>;
        return json(200, { ...widget, ...saved, allowedOrigins: ['https://shop.example.org'], responders: [ana, ben] });
      },
    });
    const user = userEvent.setup();
    render(<WidgetsSection organizationId={org} members={[ana, ben]} />);

    expect(await screen.findByText('No website chats yet.')).toBeInTheDocument();
    await user.type(screen.getByLabelText('New website chat'), 'Shop');
    await user.click(screen.getByRole('button', { name: 'Create' }));

    expect(await screen.findByLabelText('Signing secret')).toHaveValue('s3cr3t-value');
    const editor = screen.getByRole('form', { name: 'Settings of Shop' });
    expect(within(editor).getByLabelText('Embed code')).toHaveValue(`<script src="${window.location.origin}/widget.js" data-widget-id="w-1" async></script>`);

    await user.type(within(editor).getByLabelText('Website addresses allowed to show the chat'), 'https://shop.example.org');
    await user.click(within(editor).getByLabelText('Ben'));
    await user.type(within(editor).getByLabelText('Support email address (optional)'), 'support@shop.example.org');
    await user.click(within(editor).getByLabelText('Chat is on'));
    await user.click(within(editor).getByRole('button', { name: 'Save' }));

    expect(await within(editor).findByText('Saved.')).toBeInTheDocument();
    expect(saved).toMatchObject({ allowedOrigins: ['https://shop.example.org'], responderIds: ['u-ana', 'u-ben'], enabled: true, allowAnonymous: true, inboundEmail: 'support@shop.example.org' });

    await user.click(screen.getByRole('button', { name: 'I have stored it' }));
    expect(screen.queryByLabelText('Signing secret')).not.toBeInTheDocument();
  });

  it('previews title, welcome, colour and corner as settings change without starting a visitor session', async () => {
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET /api/v1/organizations/${org}/widgets`]: () => json(200, [widget]),
    });
    const user = userEvent.setup();
    render(<WidgetsSection organizationId={org} members={[ana]} />);
    await user.click(await screen.findByRole('button', { name: 'Configure' }));

    const editor = screen.getByRole('form', { name: 'Settings of Shop' });
    const preview = within(editor).getByRole('region', { name: 'Live preview' });
    expect(within(preview).getByText('Shop')).toBeInTheDocument();
    expect(within(preview).getByText('Hi! How can we help?')).toBeInTheDocument();
    expect(within(editor).getByText(/does not create a visitor session/i)).toBeInTheDocument();

    await user.clear(within(editor).getByLabelText('Title visitors see'));
    await user.type(within(editor).getByLabelText('Title visitors see'), 'Customer care');
    await user.clear(within(editor).getByLabelText('Welcome message (optional)'));
    await user.type(within(editor).getByLabelText('Welcome message (optional)'), 'Tell us what you need.');
    await user.selectOptions(within(editor).getByLabelText('Corner'), 'left');
    fireEvent.change(within(editor).getByLabelText('Colour'), { target: { value: '#bb2211' } });

    expect(within(preview).getByText('Customer care')).toBeInTheDocument();
    expect(within(preview).getByText('Tell us what you need.')).toBeInTheDocument();
    const stage = within(preview).getByText('example.com').closest('.cx-widget-preview-stage');
    expect(stage).toHaveAttribute('data-position', 'left');
    expect(stage).toHaveStyle({ '--cx-widget-preview-accent': '#bb2211' });
  });
  it('edits business hours in the widget time zone (Phase 56)', async () => {
    let saved: Record<string, unknown> | null = null;
    const withHours = { ...widget, businessHours: { enabled: true, timeZone: 'Europe/Madrid', days: [{ day: 'monday', opens: '09:00', closes: '17:00' }] } };
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET /api/v1/organizations/${org}/widgets`]: () => json(200, [withHours]),
      [`PUT /api/v1/organizations/${org}/widgets/w-1`]: (init) => {
        saved = JSON.parse(String(init?.body)) as Record<string, unknown>;
        return json(200, { ...withHours, businessHours: saved.businessHours });
      },
    });
    const user = userEvent.setup();
    render(<WidgetsSection organizationId={org} members={[ana]} />);
    await user.click(await screen.findByRole('button', { name: 'Configure' }));
    const editor = screen.getByRole('form', { name: 'Settings of Shop' });

    expect(within(editor).getByLabelText('Answer only during business hours')).toBeChecked();
    expect(within(editor).getByLabelText('Time zone')).toHaveValue('Europe/Madrid');
    expect(within(editor).getByLabelText('Monday')).toBeChecked();
    expect(within(editor).getByLabelText('Tuesday')).not.toBeChecked();

    await user.click(within(editor).getByLabelText('Saturday'));
    fireEvent.change(within(editor).getByLabelText('Saturday opens'), { target: { value: '10:00' } });
    fireEvent.change(within(editor).getByLabelText('Saturday closes'), { target: { value: '00:00' } });
    await user.click(within(editor).getByRole('button', { name: 'Save' }));

    expect(await within(editor).findByText('Saved.')).toBeInTheDocument();
    expect(saved).toMatchObject({
      businessHours: {
        enabled: true,
        timeZone: 'Europe/Madrid',
        days: [{ day: 'monday', opens: '09:00', closes: '17:00' }, { day: 'saturday', opens: '10:00', closes: '24:00' }],
      },
    });
  });

  it('shows where the chat was seen and lets the owner start a test conversation (Phase 57)', async () => {
    const live = {
      ...widget, enabled: true, allowedOrigins: ['https://shop.example.org', 'https://www.shop.example.org'],
      installations: [{ origin: 'https://shop.example.org', firstSeenAtUtc: '2026-11-20T10:00:00Z', lastSeenAtUtc: new Date(Date.now() - 3 * 60000).toISOString() }],
    };
    let refreshed = 0;
    let testBody: unknown = null;
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET /api/v1/organizations/${org}/widgets`]: () => json(200, [live]),
      [`GET /api/v1/organizations/${org}/widgets/w-1`]: () => {
        refreshed++;
        const now = new Date().toISOString();
        return json(200, { ...live, installations: [...live.installations, { origin: 'https://www.shop.example.org', firstSeenAtUtc: now, lastSeenAtUtc: now }] });
      },
      [`POST /api/v1/organizations/${org}/widgets/w-1/test-session`]: (init) => {
        testBody = JSON.parse(String(init?.body));
        return json(200, { token: 'test-tok', expiresAtUtc: '2099-01-01T00:00:00Z', visitorId: 'v-1', displayName: 'Test visitor', identified: false });
      },
      'DELETE /api/v1/widget/visitor/session': () => new Response(null, { status: 204 }),
    });
    const user = userEvent.setup();
    render(<WidgetsSection organizationId={org} members={[ana]} />);
    await user.click(await screen.findByRole('button', { name: 'Configure' }));
    const editor = screen.getByRole('form', { name: 'Settings of Shop' });

    const check = within(editor).getByRole('region', { name: 'Install check' });
    expect(within(check).getByText('Chat loaded 3 minutes ago')).toBeInTheDocument();
    expect(within(check).getByText('Not seen yet')).toBeInTheDocument();
    await user.click(within(check).getByRole('button', { name: 'Check again' }));
    expect(await within(check).findByText('Chat loaded now')).toBeInTheDocument();
    expect(within(check).queryByText('Not seen yet')).not.toBeInTheDocument();
    expect(refreshed).toBe(1);

    const test = within(editor).getByRole('region', { name: 'Try it yourself' });
    await user.click(within(test).getByRole('button', { name: 'Start a test conversation' }));
    const frame = await within(test).findByTitle('Test conversation with Shop');
    expect(frame.getAttribute('src')).toBe(`${window.location.origin}/embed.html?widget=w-1&parent=${encodeURIComponent(window.location.origin)}&lang=en&test=1`);
    expect(testBody).toEqual({ language: 'en' });
    await user.click(within(test).getByRole('button', { name: 'End the test' }));
    expect(within(test).queryByTitle('Test conversation with Shop')).not.toBeInTheDocument();
  });

  it('asks to switch the widget on before testing (Phase 57)', async () => {
    mockFetch({
      'GET /api/v1/auth/csrf': () => json(200, { token: 't', headerName: 'X-CSRF-TOKEN' }),
      [`GET /api/v1/organizations/${org}/widgets`]: () => json(200, [{ ...widget, allowedOrigins: ['https://shop.example.org'] }]),
    });
    const user = userEvent.setup();
    render(<WidgetsSection organizationId={org} members={[ana]} />);
    await user.click(await screen.findByRole('button', { name: 'Configure' }));
    const editor = screen.getByRole('form', { name: 'Settings of Shop' });
    expect(within(editor).getByRole('button', { name: 'Start a test conversation' })).toBeDisabled();
    expect(within(editor).getByText('Switch the widget on and save to try it.')).toBeInTheDocument();
    expect(within(editor).getByText(/The widget is off/)).toBeInTheDocument();
  });
});
