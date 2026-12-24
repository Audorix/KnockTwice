/** @jest-environment node */
// JavaScript, because it tests build tooling with Node APIs the app's TypeScript setup leaves out.
const { execFileSync } = require('node:child_process');
const { createVerify, generateKeyPairSync } = require('node:crypto');
const { mkdtempSync, readFileSync, rmSync, writeFileSync } = require('node:fs');
const { tmpdir } = require('node:os');
const { dirname, join } = require('node:path');

const { addGradleSigning, addXcodeSigning } = require('../../plugins/withStoreSigning');
const { parseArguments, publish, readServiceAccount } = require('../../scripts/publish-play');
const xcode = require('xcode');

const root = join(__dirname, '..', '..');

/** A file of the native template that `expo prebuild` starts from. */
function template(path) {
  const folder = dirname(require.resolve('expo/package.json'));
  return execFileSync('tar', ['-xzOf', 'template.tgz', `package/${path}`], { cwd: folder, encoding: 'utf8' });
}

describe('Android signing', () => {
  const gradle = addGradleSigning(template('android/app/build.gradle'));

  it('signs release builds with the upload key, and others with the debug key', () => {
    expect(gradle).toContain("storeFile file(System.getenv('KNOCKTWICE_KEYSTORE_FILE'))");
    expect(gradle).toContain("signingConfig (signingConfigs.findByName('release') ?: signingConfigs.debug)");
    expect(gradle).toMatch(/debug \{\s+signingConfig signingConfigs\.debug\s+\}/);
    expect(gradle).toContain(':bundleRelease');
  });

  it('is applied once', () => {
    expect(addGradleSigning(gradle)).toBe(gradle);
  });

  it('stops when the template changed, instead of signing with the debug key', () => {
    expect(() => addGradleSigning('android {}')).toThrow('no longer has the expected signing blocks');
  });
});

describe('iOS signing', () => {
  it('signs only the app target, for Release', () => {
    const folder = mkdtempSync(join(tmpdir(), 'knocktwice-'));
    try {
      const file = join(folder, 'project.pbxproj');
      writeFileSync(file, template('ios/HelloWorld.xcodeproj/project.pbxproj'));
      const project = xcode.project(file).parseSync();
      const output = addXcodeSigning(project, { teamId: 'ABCDE12345', profile: 'Knock Twice App Store' }).writeSync();

      expect(output.match(/PROVISIONING_PROFILE_SPECIFIER = "Knock Twice App Store"/g)).toHaveLength(1);
      expect(output.match(/CODE_SIGN_STYLE = Manual/g)).toHaveLength(1);
      expect(output).toContain('CODE_SIGN_IDENTITY = "Apple Distribution"');
      expect(output).toContain('DEVELOPMENT_TEAM = "ABCDE12345"');
      // The result is still a project Xcode's format parser accepts.
      writeFileSync(file, output);
      expect(() => xcode.project(file).parseSync()).not.toThrow();
    } finally {
      rmSync(folder, { recursive: true, force: true });
    }
  });
});

describe('app.config', () => {
  const saved = { ...process.env };
  const names = ['KNOCKTWICE_ALLOW_HTTP', 'KNOCKTWICE_APNS_ENV', 'KNOCKTWICE_BUILD_NUMBER', 'KNOCKTWICE_STORE_BUILD'];

  function load(env) {
    for (const name of names) delete process.env[name];
    Object.assign(process.env, env);
    let config;
    jest.isolateModules(() => {
      config = require('../../app.config').default;
    });
    return config;
  }

  afterAll(() => {
    process.env = saved;
  });

  it('uses one build number for both stores', () => {
    const config = load({ KNOCKTWICE_BUILD_NUMBER: '42', KNOCKTWICE_STORE_BUILD: '1' });
    expect(config.android?.versionCode).toBe(42);
    expect(config.ios?.buildNumber).toBe('42');
  });

  it('has the same version as package.json', () => {
    expect(load({}).version).toBe(JSON.parse(readFileSync(join(root, 'package.json'), 'utf8')).version);
  });

  it.each(['0', '-1', '1.5', 'abc', '2100000001'])('refuses build number %s', (value) => {
    expect(() => load({ KNOCKTWICE_BUILD_NUMBER: value })).toThrow('whole number');
  });

  it('refuses development settings in a store build', () => {
    const store = { KNOCKTWICE_STORE_BUILD: '1', KNOCKTWICE_BUILD_NUMBER: '2' };
    expect(() => load({ ...store, KNOCKTWICE_ALLOW_HTTP: '1' })).toThrow('http://');
    expect(() => load({ ...store, KNOCKTWICE_APNS_ENV: 'development' })).toThrow('APNs');
    expect(() => load({ KNOCKTWICE_STORE_BUILD: '1' })).toThrow('KNOCKTWICE_BUILD_NUMBER');
  });
});

describe('Google Play upload', () => {
  const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
  const account = {
    client_email: 'publisher@example.test',
    private_key: privateKey.export({ type: 'pkcs8', format: 'pem' }),
    token_uri: 'https://oauth.test/token',
  };

  /** A stand-in for Google: records the requests and fails the one whose URL contains `failing`. */
  function google(failing) {
    const requests = [];
    const fetchImpl = async (url, init) => {
      requests.push({ method: init.method, url, init });
      if (failing && url.includes(failing)) return new Response(JSON.stringify({ error: { message: 'Version code 7 has already been used.' } }), { status: 403 });
      const body = url.includes('oauth') ? { access_token: 'token-1' } : url.includes('/bundles') ? { versionCode: 7 } : url.endsWith('/edits') ? { id: 'edit-1' } : {};
      return new Response(JSON.stringify(body));
    };
    return { requests, fetchImpl };
  }

  const options = { bundle: Buffer.from('aab'), track: 'internal', status: 'completed', notes: 'First build', account, api: 'https://play.test' };

  it('uploads, sets the track and commits, in one edit', async () => {
    const { requests, fetchImpl } = google();
    await expect(publish({ ...options, fetchImpl })).resolves.toBe(7);

    const app = '/androidpublisher/v3/applications/com.audorix.knocktwice/edits';
    expect(requests.map((r) => `${r.method} ${r.url}`)).toEqual([
      'POST https://oauth.test/token',
      `POST https://play.test${app}`,
      `POST https://play.test/upload${app}/edit-1/bundles?uploadType=media`,
      `PUT https://play.test${app}/edit-1/tracks/internal`,
      `POST https://play.test${app}/edit-1:commit`,
    ]);
    expect(JSON.parse(requests[3].init.body)).toEqual({
      track: 'internal',
      releases: [{ versionCodes: ['7'], status: 'completed', releaseNotes: [{ language: 'en-US', text: 'First build' }] }],
    });
    expect(requests.slice(1).every((r) => r.init.headers.Authorization === 'Bearer token-1')).toBe(true);

    const [header, claims, signature] = requests[0].init.body.get('assertion').split('.');
    expect(createVerify('RSA-SHA256').update(`${header}.${claims}`).verify(publicKey, signature, 'base64url')).toBe(true);
    expect(JSON.parse(Buffer.from(claims, 'base64url').toString())).toMatchObject({ iss: account.client_email, aud: account.token_uri });
  });

  it('commits nothing after a failed upload and says why', async () => {
    const { requests, fetchImpl } = google('/bundles');
    await expect(publish({ ...options, fetchImpl })).rejects.toThrow('Uploading the bundle failed (403): Version code 7 has already been used.');
    expect(requests.some((r) => r.url.endsWith(':commit'))).toBe(false);
  });

  it('never publishes to production', () => {
    expect(() => parseArguments(['a.aab', '--track', 'production'])).toThrow('internal, alpha, beta');
    expect(parseArguments(['a.aab'])).toMatchObject({ bundle: 'a.aab', track: 'internal', status: 'completed' });
    expect(() => parseArguments(['a.aab', '--notes', 'x'.repeat(501)])).toThrow('500');
  });

  it('does not repeat a broken key in the error', () => {
    expect(() => readServiceAccount('{"private_key": secret}')).toThrow(/^PLAY_SERVICE_ACCOUNT_JSON is missing or is not valid JSON\.$/);
    expect(() => readServiceAccount('{}')).toThrow('not a service account key');
  });
});
