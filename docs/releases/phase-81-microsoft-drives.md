# Phase 81: Linking OneDrive and SharePoint documents

Members of an organization can choose a document from OneDrive for Business or a SharePoint library and
link it in a conversation. The document stays at Microsoft with its permissions. See
[ADR-045](../ADR.md#adr-045-linking-microsoft-365-documents) for the decisions.

> **Not yet checked with a real Microsoft tenant.** The connector follows Microsoft's documentation and is
> tested against a simulated Microsoft service. Do the check at the end of this page before you announce
> the feature.

## Setting it up (owners and administrators of the organization)

1. Open the organization → **Settings** → **OneDrive and SharePoint** and copy the **Redirect URI**.
2. In the [Microsoft Entra admin center](https://entra.microsoft.com), register an app for accounts in your
   own directory only. Add the copied address as a redirect URI of type **Web**. Microsoft accepts only
   https addresses there, except for localhost.
3. Under **API permissions**, add these **delegated** permissions of Microsoft Graph: `Files.Read.All`,
   `Sites.Read.All` and `offline_access`. Depending on your tenant's consent settings, an administrator has to
   approve them.
4. Create a client secret. Note its expiry date: linking stops when it expires.
5. Back in the settings, enter the tenant (its ID or domain), the application ID and the secret, and save.

Changing the tenant or the application needs a new secret and disconnects everyone. Removing the settings
does too. Links in messages stay.

## Using it (web)

- The folder button below the message box opens the dialog. It appears only in conversations of an
  organization that is set up, and not in website conversations.
- Everyone connects their own Microsoft account once. The sign-in opens in a new window, so a message being
  written is kept.
- Browse **My OneDrive**, or search for a **SharePoint site** and open its libraries. Search looks in the
  folder or library that is open. Choose up to 10 documents per message.
- The message shows the name and type of each document and a button that opens it at Microsoft.
- **Disconnect** in the dialog removes the connection here. To withdraw the consent as well, remove the app
  in the Microsoft account.

The mobile app shows linked documents and opens them, but cannot link new ones.

## Who sees what

- **Linking gives nobody access.** Whoever opens a document needs access to it at Microsoft.
- Everyone in the conversation sees the document's name, including guests and people from other
  organizations in a partner room. The dialog says so.
- Name and type are as they were when the document was linked. They do not follow later changes.
- A message with documents can be forwarded only to conversations of the same organization.
- Deleting a message removes its documents from it, and restoring it brings them back. Conversation exports
  contain names and links. The documents themselves are never in an export.

## Limits

- Threads show linked documents, but new ones are linked from the main message box only.
- Scheduled messages and saved drafts cannot contain documents.
- Linked documents are not in **Shared files**, and message search does not find their names.
- Folders cannot be linked, and pasted SharePoint addresses stay ordinary links.

## How it is protected

- All requests to Microsoft are made as the person who asks, with read-only permissions.
- The server reads the name and address of a document at Microsoft when the message is sent. A changed app
  cannot send an invented name or address.
- The client secret and the connections are encrypted in the database with the installation's keys, like
  other secrets. Access tokens are only in memory.
- A sign-in counts only for the person and the browser that started it, within 15 minutes.
- Connections are deleted when someone leaves or is removed from the organization, and with the account or
  the organization.

## Settings

| Setting | Default | Meaning |
| --- | --- | --- |
| `Drives:Microsoft:LoginUrl` | `https://login.microsoftonline.com` | Sign-in address. Change it only for a national cloud |
| `Drives:Microsoft:GraphUrl` | `https://graph.microsoft.com` | Microsoft Graph address. Change it together with the one above |

The server needs outgoing https access to both. `App:PublicBaseUrl` must be the address people use,
because the redirect URI is built from it.

## API

Phase 82 put the drive into the addresses. All under `/api/v1/organizations/{id}/drives/microsoft`:

| Endpoint | What it does |
| --- | --- |
| `GET`, `PUT`, `DELETE /settings` | The app registration (owners and administrators); the secret is never returned |
| `GET /connect` | Opens the sign-in; for a browser window, not for a script |
| `DELETE /connection` | Forgets the caller's connection |
| `GET /items?driveId=&itemId=&query=&cursor=` | A folder or search results; without `driveId` the caller's OneDrive |
| `GET /sites?query=&cursor=` | Sites by name |
| `GET /libraries?siteId=&cursor=` | The libraries of a site |

`GET /api/v1/organizations/{id}/drives` has `available`, `connected` and `account` for the caller.
`GET /api/v1/drives/microsoft/callback` receives the browser from Microsoft. Sending a message takes
`documents: [{ provider, driveId, itemId }]`; messages have a new field `documents` with `provider`, `name`,
`contentType`, `size` and `url`.

A failed sign-in ends on the page `/drive-connected` with `error` in its address, for example
`drive_connect_failed` or `drive_connect_declined`.

New error codes: `drive_not_configured`, `drive_not_connected` and `drive_setup_invalid` (409),
`drive_item_not_found` (404), `drive_busy` and `drive_unavailable` (503), `drive_tenant_invalid`, `drive_client_invalid` and `drive_secret_required` (400).
In validation errors: `documents_unavailable`, `too_many_documents`, `document_not_linkable`,
`forward_documents_unavailable`, `drive_query_required` and `drive_query_invalid`. The audit log records
`organization.drive_configured` and `organization.drive_removed`.

## Upgrading

The migration `AddDriveDocuments` adds the empty tables `organization_drives` and `drive_connections`, and
the empty column `documents` on `conversation_events` and `deleted_messages`.

## Check with a real tenant (open)

1. Set up the app as above and connect an account.
2. Browse OneDrive, search a file, find a SharePoint site and open a library.
3. Link a document. Open it as someone with access and as someone without: the second person must be refused
   by Microsoft.
4. After more than an hour, open the dialog again: it must work without a new sign-in.
5. Remove the app's consent at Microsoft. The dialog must ask to connect again, at the latest after an hour.
