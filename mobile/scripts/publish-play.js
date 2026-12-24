/**
 * Uploads an Android app bundle to a Google Play testing track (Phase 75), through the Google Play
 * Developer API and with no dependencies:
 *
 *   node scripts/publish-play.js <app-release.aab> [--track internal] [--status completed|draft] [--notes "text"]
 *
 * PLAY_SERVICE_ACCOUNT_JSON holds the service account key (the JSON itself). Everything happens in
 * one Play "edit", which has no effect until it is committed, so a failure publishes nothing.
 * Only testing tracks are accepted: promoting a build to production is done by a person in the
 * Play Console.
 */
const { createSign } = require('node:crypto');
const { readFileSync } = require('node:fs');

const PACKAGE = 'com.audorix.knocktwice';
const API = 'https://androidpublisher.googleapis.com';
const TRACKS = ['internal', 'alpha', 'beta'];
const STATUSES = ['completed', 'draft'];
/** Google Play's limit for release notes, per language. */
const MAX_NOTES = 500;

function parseArguments(args) {
  const options = { bundle: undefined, track: 'internal', status: 'completed', notes: '' };
  for (let i = 0; i < args.length; i++) {
    if (args[i].startsWith('--')) {
      const name = args[i].slice(2);
      if (!['track', 'status', 'notes'].includes(name) || args[i + 1] === undefined) throw new Error(`Unknown or incomplete option: ${args[i]}`);
      options[name] = args[++i];
    } else if (options.bundle === undefined) options.bundle = args[i];
    else throw new Error(`Unexpected argument: ${args[i]}`);
  }
  if (!options.bundle) throw new Error('Give the path of the .aab file.');
  if (!TRACKS.includes(options.track)) throw new Error(`The track must be one of: ${TRACKS.join(', ')}.`);
  if (!STATUSES.includes(options.status)) throw new Error(`The status must be one of: ${STATUSES.join(', ')}.`);
  options.notes = options.notes.trim();
  if (options.notes.length > MAX_NOTES) throw new Error(`Release notes can have at most ${MAX_NOTES} characters.`);
  return options;
}

function readServiceAccount(json) {
  let account;
  try {
    account = JSON.parse(json ?? '');
  } catch {
    // The parser's message can quote the key, so it is not repeated.
    throw new Error('PLAY_SERVICE_ACCOUNT_JSON is missing or is not valid JSON.');
  }
  if (!account?.client_email || !account.private_key || !account.token_uri) {
    throw new Error('PLAY_SERVICE_ACCOUNT_JSON is not a service account key (client_email, private_key, token_uri).');
  }
  return account;
}

function signedAssertion(account, now = Date.now()) {
  const encode = (value) => Buffer.from(JSON.stringify(value)).toString('base64url');
  const issuedAt = Math.floor(now / 1000);
  const claims = { iss: account.client_email, scope: 'https://www.googleapis.com/auth/androidpublisher', aud: account.token_uri, iat: issuedAt, exp: issuedAt + 3600 };
  const unsigned = `${encode({ alg: 'RS256', typ: 'JWT' })}.${encode(claims)}`;
  return `${unsigned}.${createSign('RSA-SHA256').update(unsigned).sign(account.private_key, 'base64url')}`;
}

async function call(fetchImpl, what, url, init) {
  const response = await fetchImpl(url, init);
  const text = await response.text();
  if (!response.ok) {
    let reason = text;
    try {
      const { error, error_description: description } = JSON.parse(text);
      reason = description ?? error?.message ?? text;
    } catch {
      // Not JSON: show the start of the answer as it is.
    }
    throw new Error(`${what} failed (${response.status}): ${String(reason).slice(0, 500)}`);
  }
  return text ? JSON.parse(text) : {};
}

async function publish({ bundle, track, status, notes, account, fetchImpl = fetch, api = API }) {
  const { access_token: token } = await call(fetchImpl, 'Signing in to Google', account.token_uri, {
    method: 'POST',
    body: new URLSearchParams({ grant_type: 'urn:ietf:params:oauth:grant-type:jwt-bearer', assertion: signedAssertion(account) }),
  });
  const authorization = { Authorization: `Bearer ${token}` };
  const json = { ...authorization, 'Content-Type': 'application/json' };
  const edits = `${api}/androidpublisher/v3/applications/${PACKAGE}/edits`;

  const { id } = await call(fetchImpl, 'Starting the edit', edits, { method: 'POST', headers: json, body: '{}' });
  const { versionCode } = await call(
    fetchImpl,
    'Uploading the bundle',
    `${api}/upload/androidpublisher/v3/applications/${PACKAGE}/edits/${id}/bundles?uploadType=media`,
    { method: 'POST', headers: { ...authorization, 'Content-Type': 'application/octet-stream' }, body: bundle },
  );
  const release = {
    versionCodes: [String(versionCode)],
    status,
    ...(notes ? { releaseNotes: [{ language: 'en-US', text: notes }] } : {}),
  };
  await call(fetchImpl, `Updating the ${track} track`, `${edits}/${id}/tracks/${track}`, {
    method: 'PUT',
    headers: json,
    body: JSON.stringify({ track, releases: [release] }),
  });
  await call(fetchImpl, 'Committing the edit', `${edits}/${id}:commit`, { method: 'POST', headers: authorization });
  return versionCode;
}

async function main() {
  const options = parseArguments(process.argv.slice(2));
  const account = readServiceAccount(process.env.PLAY_SERVICE_ACCOUNT_JSON);
  const versionCode = await publish({ ...options, bundle: readFileSync(options.bundle), account });
  console.log(`Build ${versionCode} is on the ${options.track} track (${options.status}).`);
}

if (require.main === module) {
  main().catch((error) => {
    console.error(error.message);
    process.exitCode = 1;
  });
}

module.exports = { parseArguments, readServiceAccount, signedAssertion, publish, MAX_NOTES };
