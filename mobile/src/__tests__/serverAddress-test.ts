import { normalizeServerAddress } from '../api/serverAddress';

describe('normalizeServerAddress', () => {
  it('adds https and drops trailing slashes', () => {
    expect(normalizeServerAddress(' chat.example.com/ ')).toBe('https://chat.example.com');
    expect(normalizeServerAddress('https://chat.example.com/knock/')).toBe('https://chat.example.com/knock');
    expect(normalizeServerAddress('http://10.0.2.2:5088')).toBe('http://10.0.2.2:5088');
  });

  it('refuses what is not a server address', () => {
    expect(normalizeServerAddress('')).toBeNull();
    expect(normalizeServerAddress('ftp://chat.example.com')).toBeNull();
    expect(normalizeServerAddress('https://user:pw@chat.example.com')).toBeNull();
    expect(normalizeServerAddress('https://chat.example.com/?x=1')).toBeNull();
    expect(normalizeServerAddress('not a url at all')).toBeNull();
  });
});
