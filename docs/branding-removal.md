# Branding removal

The [license](../LICENSE) requires every deployment to keep the notice
"Copyright 2026 KnockTwice by audorix.com", linked to audorix.com, visible on every page. A
**branding removal key** from Audorix lifts that condition for the domains it names. The web app
then hides the notice everywhere it appears: the signed-out footer, the strip under signed-in
pages, and the open website chat. The setup wizard always shows it, because no key is checked before setup.

## For administrators

1. Get a key from Audorix for the domain where people open Knock Twice, for example
   `chat.example.com`. A key can name several domains, and `*.example.com` covers every subdomain
   of example.com.
2. Make sure the public address (`App:PublicBaseUrl`) is set to that domain.
3. In **Administration > Branding**, paste the key and select **Save key**. Spaces and line breaks
   are ignored. A key is saved only if it is genuine, has not expired and covers the public
   address; otherwise the page says why and the notice stays.
4. To put the notice back, select **Remove key**.

The key can also be set outside the application as `Branding:RemovalKey` (settings file or
environment variable `Branding__RemovalKey`). A key set by the environment or the command line
cannot be changed or removed from the administration page.

- **Testing:** `localhost`, `127.0.0.1` and addresses ending in `.localhost` or `.test` accept any
  genuine key, so a staging or development copy can be tried before go-live.
- **Expiry:** if a key has an expiry date, the notice comes back after that date. Nothing else in
  the application changes.
- **Audit:** adding and removing a key are recorded in the audit log (`admin.branding.key_added`,
  `admin.branding.key_removed`) with the licensee, domains and key ID.
- **No phone-home:** the key is checked inside the application. Nothing is sent to Audorix or
  anywhere else.

The copyright line in the LICENSE file and in the source code is required by the MIT terms and is
not affected by a key.

## How a key works

A key is `KT1.<payload>.<signature>`, both parts base64url. The payload is JSON:

```json
{ "version": 1, "id": "3f9c0a1b2d4e", "licensee": "Example Ltd", "domains": ["chat.example.com"],
  "issuedOn": "2026-12-07", "expiresOn": null }
```

The signature is ECDSA P-256 with SHA-256 (IEEE P1363 format) over `KT1.<payload>`. The API
accepts keys signed by the public keys in `BrandingSigningKeys.AudorixPublicKeys`
(`src/Api/Audorix.KnockTwice.Api/Administration/Branding.cs`). The key check proves permission. It
does not stop anyone who changes the source code; the license is what protects the notice.

## For Audorix: issuing keys

The private signing key is never stored in this repository. Keep it in a password manager or
another secure store, with a backup.

```powershell
dotnet run --project tools/Audorix.KnockTwice.BrandingKeys -- issue <private-key.pem> --licensee "Example Ltd" --domain chat.example.com
```

Options: `--domain` can be repeated, `--expires yyyy-MM-dd` sets an expiry, and `--id` sets the key
ID (a random one is used otherwise). `inspect <key>` prints what a key contains.

To replace the signing key, run `new-signing-key <private-key.pem>`, add the printed public key to
`AudorixPublicKeys`, and release. Keys signed with the old key keep working until its public key
is removed from the list.
