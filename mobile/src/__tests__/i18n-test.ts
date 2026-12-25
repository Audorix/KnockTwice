import { ApiError } from '../api/client';
import { describeEntry, deviceLanguage, errorText } from '../i18n';

describe('i18n', () => {
  it('picks Spanish for Spanish devices and English otherwise', () => {
    expect(deviceLanguage('es-MX')).toBe('es');
    expect(deviceLanguage('en-GB')).toBe('en');
    expect(deviceLanguage('de-DE')).toBe('en');
  });

  it("uses the web app's error messages", () => {
    expect(errorText(new ApiError('http', { status: 400, code: 'invalid_credentials' }), 'en')).toBe('The email address or password is incorrect.');
    expect(errorText(new ApiError('network'), 'en')).toMatch(/could not be reached/);
    expect(errorText(new Error('boom'), 'es')).toBe('Algo salió mal. Vuelva a intentarlo.');
  });
});

describe('describeEntry', () => {
  it('describes events with the web app texts', () => {
    const ana = { id: 'u1', displayName: 'Ana' } as never;
    expect(describeEntry({ kind: 'pinned', actor: ana, subject: null, text: null, replyTo: { excerpt: 'Hi there' } as never }, 'direct', 'en')).toBe('Ana pinned a message: Hi there');
    expect(describeEntry({ kind: 'created', actor: ana, subject: null, text: null, replyTo: null }, 'direct', 'en')).toBe('Ana started the conversation');
    expect(describeEntry({ kind: 'member_left', actor: null, subject: null, text: null, replyTo: null }, 'group', 'es')).toMatch(/^Alguien /);
    expect(describeEntry({ kind: 'member_left', actor: ana, subject: null, text: 'access_expired', replyTo: null }, 'channel', 'en')).toBe('Ana’s access as a guest ended');
    expect(describeEntry({ kind: 'host_changed', actor: ana, subject: { id: 'u2', displayName: 'Ben' } as never, text: null, replyTo: null }, 'channel', 'en')).toBe('Ana made Ben the host of this room');
    expect(describeEntry({ kind: 'exported', actor: ana, subject: null, text: null, replyTo: null }, 'group', 'es')).toBe('Ana exportó esta conversación');
    expect(describeEntry({ kind: 'imported', actor: ana, subject: null, text: 'slack', replyTo: null }, 'channel', 'en')).toBe('Ana imported this channel from Slack');
  });
});
