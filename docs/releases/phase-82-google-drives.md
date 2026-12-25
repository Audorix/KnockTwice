# Phase 82: Linking Google Drive documents

Members of an organization can link documents from their company's Google Workspace: files in **shared
drives** and in their own **My Drive**. It works like
[OneDrive and SharePoint](phase-81-microsoft-drives.md), and an organization can set up both. See
[ADR-046](../ADR.md#adr-046-google-drive-next-to-microsoft-365) for the decisions.

> **Not yet checked with a real Google Workspace.** The connector follows Google's documentation and is
> tested against a simulated Google service. Do the check at the end of this page before you announce the
> feature.

## Setting it up (owners and administrators of the organization)

1. Open the organization → **Settings** → **Google Drive** and copy the **Redirect URI**.
2. In the [Google Cloud console](https://console.cloud.google.com), choose or create a project that belongs
   to your company's Google Workspace, and switch on the **Google Drive API**.
3. Set up the OAuth consent screen with the audience **Internal**. With an external app that is still in
   testing, everyone would have to connect again every 7 days.
4. Add the scope `https://www.googleapis.com/auth/drive.readonly`. Google counts it as restricted, so your
   Workspace administrator may have to allow the app first.
5. Create an **OAuth client** of type **Web application** with the copied address as an authorized redirect
   URI.
6. Back in the settings, enter your Workspace domain, the client ID and the client secret, and save.

Enter the **primary domain** of the Workspace. How accounts on a secondary domain behave is not confirmed yet
and is part of the check below. Accounts of other Workspaces and private Google accounts are refused.

Changing the domain or the client needs a new secret and disconnects everyone's Google account. Microsoft
accounts are not affected. Links in messages stay.

## Using it (web)

- The folder button below the message box opens the dialog. If the organization has set up both drives,
  choose **OneDrive / SharePoint** or **Google Drive** at the top. One message can link documents from both,
  up to 10 in total.
- Everyone connects their own Google account once, and must allow reading Google Drive on Google's page.
- Browse **My Drive** or **Shared drives**. Search looks for names in the whole drive that is open, not only
  in the open folder.
- A shortcut links the document it points to.

The mobile app shows linked documents with the name of the drive and opens them, but cannot link new ones.

## Who sees what

As with Microsoft: **linking gives nobody access**, and everyone in the conversation sees the document's
name. Forwarding, deletion, exports and the limits are described in the
[Phase 81 record](phase-81-microsoft-drives.md).

## How it is protected

- Requests to Google are read-only and made as the person who asks. Access tokens stay on the server, in
  memory; the client secret and the connections are encrypted in the database.
- `drive.readonly` would also allow reading the contents of files. Knock Twice asks only for names, types,
  sizes, dates and addresses. Google does not accept the narrower metadata permission for listing shared
  drives.
- The company is checked after the sign-in with the domain Google confirms for the account.

The server needs outgoing https access to `oauth2.googleapis.com` and `www.googleapis.com`. There are no new
settings.

## API

The addresses of Phase 81 now contain the drive. **This replaces `/organizations/{id}/drive`**, which has not
been in a release:

| Endpoint | What it does |
| --- | --- |
| `GET /api/v1/organizations/{id}/drives` | For each drive: `provider`, `available`, `connected` and `account` |
| `/api/v1/organizations/{id}/drives/{provider}/…` | `settings`, `connect`, `connection`, `items`, `sites` and `libraries` as in Phase 81, with `microsoft` or `google` |
| `GET /api/v1/drives/{provider}/callback` | Receives the browser after the sign-in |

- With `google`, `GET /items` without `driveId` is My Drive, `GET /libraries` without `siteId` lists the shared
  drives, and there are no sites.
- Documents sent with a message need their drive: `documents: [{ provider, driveId, itemId }]`.
- New error code: `drive_account_not_allowed` (409), for an account from outside the company.

The redirect URI for Microsoft is unchanged.

## Upgrading

The migration `WidenDriveClientId` makes the column `client_id` of `organization_drives` longer, because
Google's client IDs are longer than Microsoft's. On SQLite it changes nothing.

## Check with a real Workspace (open)

1. Set up the client as above and connect an account.
2. Browse My Drive and the top folder of a shared drive, open a folder through a shortcut, and search a name
   with an apostrophe.
3. Link a document. Open it as someone with access and as someone without: Google must refuse the second
   person.
4. Try to connect a private Google account, and one without allowing access to Drive. Both must be refused.
5. If your Workspace has a secondary domain, connect an account from it and note whether it is accepted.
6. After more than an hour, open the dialog again: it must work without a new sign-in.
7. Remove the app's access in the Google account. The dialog must ask to connect again, at the latest after
   an hour.
