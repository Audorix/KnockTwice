# Phase 84: Moving documents to a company drive and back

Existing documents of an organization can follow to where its new ones go: from the installation's storage to
its [company drive](phase-83-company-storage.md), from one drive to another, or back. Also new: whoever linked a
document from OneDrive, SharePoint or Google Drive can save a copy of it in the chat. See
[ADR-048](../ADR.md#adr-048-moving-documents-between-storages) for the decisions.

> **Not yet checked with a real tenant or Workspace.** It is tested against simulated services. Do the check at
> the end of this page first, with documents you can afford to lose.

## Moving existing documents

Owners and administrators of the organization open **Settings** → **Where documents are stored**. The page says
how many documents are stored elsewhere, how large they are, and where they would go. **Move documents** starts
the move after a question.

- **Which documents:** those of this organization, including unsent ones and those of deleted messages that
  can still be restored. Pictures, audio and video stay in the installation's storage. Linked documents stay at
  their source.
- **Direction:** always to where new documents go. To move back, choose **Stop using** for the drive first, then
  move.
- **Chatting goes on.** Documents can be opened, sent and deleted during the move.
- **One by one:** copy, compare the copy with the checksum of the upload, use the copy, delete the original. A
  copy that differs is never used.
- **The original is deleted at once.** SharePoint and Google may keep it in their recycle bin or trash.
- **Stopping** leaves moved documents where they are now. Starting again continues with the rest.
- While a move runs, another drive cannot be chosen. Renewing the secret or key of the current one works.

### Limits shown before the start

| Limit | What happens |
| --- | --- |
| Documents over 250 MB | Stay where they are; the number is shown |
| Google: 750 GB uploaded a day | Shown if the documents are larger together. The move waits and continues by itself |
| Google: 500,000 files in one folder | Shown if it would be exceeded. The move ends when it is reached |
| Free space in the drive | **Not known beforehand.** The page asks to check it. When the drive is full, the move ends and says so |

### When something goes wrong

- **Drive unreachable or busy:** the move waits, 30 seconds at first and up to 10 minutes, and shows why. It ends
  after 12 refusals in a row.
- **A document that is missing, was changed in the drive, or is refused 4 times** is left where it is and counted.
  The page shows the number only: owners may not be in the conversation it belongs to.
- **The server stops:** the move continues after the start; after a crash, within 15 minutes. A half-finished copy
  is deleted within a day.
- **An original cannot be deleted:** the server tries again, less and less often, for about two months. Until
  then the drive stays in the list, because deleting needs its credential.

## Saving a copy of a linked document

Whoever linked a document sees **Save a copy in the chat** next to it. After a question, the server fetches the
document **with that person's own access** and stores it like an upload, in the same message.

- Everyone in the conversation can open the copy, also without access to the original.
- The original and the link stay. Later changes to the original do not reach the copy.
- The rules for uploads apply: allowed file types, size, storage quota, files per message and malware scan.
- Google Docs, Sheets and Slides become Word, Excel and PowerPoint files, drawings become PDF. Google exports
  about 10 MB at most.
- If the owner does not allow downloads at Google, no copy can be made.
- The mobile app shows the copy, but has no button to make one.

## API

Under `/api/v1/organizations/{id}/file-stores/move`, for owners and administrators:

| Endpoint | What it does |
| --- | --- |
| `GET` | `target` (null = the installation's storage), `files`, `bytes`, `tooLarge`, `limits`, and `latest`: the running or last move |
| `POST` | Starts the move |
| `DELETE` | Stops it |

`POST /api/v1/conversations/{id}/messages/{messageId}/documents/{index}/copy` saves a copy and returns the message.
Repeating it changes nothing. `documents[].copied` says whether there is one.

New error codes: `file_move_running`, `file_move_nothing` and `document_not_downloadable` (409),
`document_not_found` (404). The audit log records `organization.documents_move_started`,
`organization.documents_move_stopped` and `organization.documents_moved`.

## Upgrading

- The migration `MoveDocumentsBetweenStorages` adds the empty tables `organization_file_moves` and
  `stored_file_removals`.
- **Own reverse proxy:** saving a copy of a large document can take longer than usual. The supplied nginx
  configuration allows 10 minutes for that address; do the same in yours.
- **Backups:** a database backup from before a move refers to the old places, where the originals are deleted. See
  [Documents on company drives](../backup-restore.md#documents-on-company-drives).

## Check with a real library and shared drive (open)

1. Move some documents there, open them, and compare an Office file before and after.
2. Move them back. Look at what is left in the recycle bin or trash.
3. Move many documents and note when the provider starts refusing, and whether the move continues.
4. Withdraw the app's access during a move, give it back, and see the move continue.
5. Save a copy of a SharePoint document, a Google Doc and a file whose owner forbids downloads.
