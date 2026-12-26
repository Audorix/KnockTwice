# Phase 83: Documents on company drives

An organization can keep new documents from its conversations in its own **SharePoint library** or **Google
shared drive** instead of the installation's storage. People upload and open files in the chat as before. See
[ADR-047](../ADR.md#adr-047-documents-on-company-drives) for the decisions.

> **This is a pilot, not yet checked with a real tenant or Workspace.** It follows the providers'
> documentation and is tested against simulated services. Do the check at the end of this page first.

This is different from [linking documents](phase-82-google-drives.md): a linked document belongs to someone
else and keeps its own permissions. A document stored here was uploaded in the chat and belongs to the
conversation.

## What goes there

- New documents: PDF, Office, text, CSV and ZIP files, also when they are forwarded into the organization.
- **Not** pictures, voice messages, audio and video, exports, imports and profile pictures. They stay in the
  installation's storage.
- Files that already exist are not moved by this. Move them [afterwards](phase-84-company-drive-move.md) if you
  want to.
- Documents up to 250 MB, if the installation allows files that large.

## Setting it up (owners and administrators of the organization)

Use a library or shared drive **for this purpose only**. The app creates its own folder in it. Then open the
organization → **Settings** → **Where documents are stored**.

**SharePoint**

1. In Microsoft Entra, register an app of its own, not the one for linking documents. Give it the
   **application** permission `Sites.Selected` of Microsoft Graph, with administrator consent.
2. Give this app the role `write` on the one site, for example with
   `POST /sites/{siteId}/permissions` in Microsoft Graph.
3. Create a client secret and note its expiry date. **When it expires, documents cannot be opened or uploaded**
   until a new one is entered.
4. Open the library in the browser, copy its address, and enter it with the tenant, application ID and secret.

**Google**

1. In a Google Cloud project of your company, switch on the Google Drive API, create a service account and a
   JSON key for it.
2. Add the service account's email address to the shared drive as a **Manager**. As a **Content manager** it
   works too, but deleted files then stay in the drive's trash until Google empties it (30 days).
3. Open the shared drive in the browser, copy its address, and enter it with the contents of the JSON file.

Saving stores, reads and deletes a test file. Only if that works does the app start using the drive.

To renew a secret or key, enter the same address with the new one. The app signs in as itself, so nothing
changes when the person who set it up leaves.

## Who can open the files

- **In Knock Twice**, only people in the conversation, checked on every download, as for all files.
- **At Microsoft or Google**, everyone with access to the library or shared drive, whatever the conversation
  says. That includes its owners and your company's administrators. Give few people access.
- Files there have random names without an extension. The original names are only in Knock Twice.
- A document that was changed there is **not opened**: it would have skipped the file type check and the
  malware scan.

## Day to day

- **Drive unreachable, full or access withdrawn:** uploading a document is refused with the reason, and nothing
  is stored elsewhere. Stored documents cannot be opened until the drive answers. Messages, pictures, audio
  and video are not affected.
- **Deleting:** the file stays for the [restore window](phase-78-restore-window.md), then the app deletes it. If
  the provider does not allow deleting for good, it goes to the recycle bin or trash there. If the drive does
  not answer, the app keeps trying.
- **Message retention:** a message whose document cannot be deleted stays until the drive answers.
- **Choosing another drive or stopping:** new documents go to the new place. Earlier ones stay where they are,
  unless you [move them](phase-84-company-drive-move.md), and can still be opened, as long as the app keeps
  its access. A drive disappears from the list when you
  stop using it and no files are left.
- **Deleting the organization** deletes the app's folder in the drive. If the drive refuses, the
  organization is deleted anyway and the folder stays with the company.
- **Backups of the installation do not contain these files.** The company's own backup of the drive has to
  cover them.

## API

All under `/api/v1/organizations/{id}/file-stores`, for owners and administrators:

| Endpoint | What it does |
| --- | --- |
| `GET` | The drives with files, the active one first: `provider`, `name`, `address`, `active`, `files`, `bytes` |
| `PUT` with `{ provider, address, tenantId, clientId, credential }` | Checks the drive and uses it for new documents. An empty `credential` keeps the saved one of the same app |
| `DELETE /{storeId}` | Stops using it for new documents |

New error codes: `file_store_not_found` and `file_store_access_denied` (409), `file_store_unknown` (404),
`file_store_address_invalid` and `file_store_key_invalid` (in validation errors); for uploads and downloads
`company_storage_unavailable` and `company_storage_full` (503), `attachment_too_large_for_company_storage` (413)
and `attachment_changed` (409). The audit log records `organization.file_storage_chosen` and
`organization.file_storage_stopped`.

The server needs outgoing https access to `login.microsoftonline.com`, `graph.microsoft.com` and your
SharePoint host names, or to `oauth2.googleapis.com` and `www.googleapis.com`. National Microsoft clouds use the
[settings of Phase 81](phase-81-microsoft-drives.md#settings).

## Also corrected

After an installation had changed its storage provider without moving the files, message retention and
deleting an organization looked for older files in the new storage only and left them in the old one. Both now
use the storage each file is in, and so does removing demo data.

## Upgrading

The migration `AddOrganizationFileStores` adds the empty table `organization_file_stores`.

## Check with a real library and shared drive (open)

1. Set up the app with `Sites.Selected` only. Microsoft's pages do not say for every request that this
   permission is enough: note any request that is refused.
2. Upload, open and delete documents, one of them larger than 25 MB if the installation allows it. Compare an
   Office file before and after.
3. Look at what is left in the recycle bin or trash after deleting.
4. Delete a message, restore it within the window, and open the document.
5. Set it up with a Google service account from a project outside the Workspace too, and note whether the
   shared drive's settings for external members refuse it.
6. Upload many documents quickly, and note when the provider starts refusing.
7. Disable the account of the person who set it up. Documents must still work.
