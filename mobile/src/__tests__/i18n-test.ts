import { ApiError } from '../api/client';
import { deviceLanguage, errorText } from '../i18n';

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
