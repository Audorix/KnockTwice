# Phase 79: Exporting conversations

People who manage a conversation can export it as a ZIP: a readable web page, a JSON file and, if they
want, the attached files. The export can be downloaded for 7 days, then it is erased. See
[ADR-043](../ADR.md#adr-043-conversation-exports-that-expire) for the decisions.

## Using it (web)

Open the conversation → **More actions** → **Export**. Choose a period (or leave it empty for
everything), choose whether to include the files, and select **Create export**. The export is prepared
on the server; the dialog shows when it is ready to download. The same dialog lists your exports of
this conversation and lets you delete them early.

The mobile app shows that a conversation was exported, but cannot create exports.

## Who can export

| Conversation | Who |
| --- | --- |
| Direct chat | Either person |
| Group or channel | Owners and administrators |
| Website conversation | People who take part in it and may manage it |

Guests and website visitors never can. Everyone in the conversation sees "Ana exported this
conversation" in the history (website visitors do not), and the audit log records
`conversation.exported` with the period and whether files were included.

Only the person who created an export can see or download it, and only while they still have access to
the conversation. The export of someone who deletes their account is erased within a few minutes.

## What is in it

| File | Content |
| --- | --- |
| `conversation.html` | A page to read, in English or Spanish, with times in your time zone. No scripts, nothing loaded from outside |
| `conversation.json` | Everything below in a fixed format (`knocktwice.conversation-export`, version 1), times in UTC |
| `files/` | The attached files, numbered, if included |

- Messages with author, time, replies, threads, mentions and reactions, and the history entries (who
  joined, was added, and so on), up to the moment of the request.
- Only what the person can read: for someone who joined later, from their join.
- Deleted messages appear as deleted, without text or files.
- Not included: email addresses, internal support notes, private chats, bookmarks and read receipts.
- Files beyond the size limit, or no longer available, are listed with the reason.

An export is a copy. A message deleted or edited after the export was made stays in it until the
export expires, and in every copy someone downloaded.

## Settings

Under **Administration → Settings**:

| Setting | Default | Meaning |
| --- | --- | --- |
| `Exports:AvailableDays` | `7` | Days an export can be downloaded (1–90). A shorter time also applies to exports that exist |
| `Exports:MaxFileBytes` | 1 GB | Total size of the attached files in one export (at most 4 GB; 0 leaves all files out) |

Each person can have 10 exports at a time, one of them in preparation per conversation. Exports do not
count towards anyone's storage quota. They use the attachment storage, under `exports/`, and while one
is being prepared the server needs the same space in its temporary folder.

If preparing fails, it is tried three times, then shown as "Could not be created". After a restart or
a crash, another server continues within two minutes. While a storage migration is switching over, new
exports wait. A migration does not move existing exports: they stay in the old storage until they
expire, so keep it configured until then.

## API

| Endpoint | What it does |
| --- | --- |
| `GET /api/v1/conversations/{id}/exports` | The caller's exports, with `canExport`, `availableDays` and `maxFileBytes` |
| `POST /api/v1/conversations/{id}/exports` | Requests one: `{ from, to, includeFiles, timeZone, language }`; answers 202 |
| `GET /api/v1/conversations/{id}/exports/{exportId}/content` | Downloads the ZIP |
| `DELETE /api/v1/conversations/{id}/exports/{exportId}` | Erases it now |

New history entry kind: `exported`. New error codes: `export_in_progress`, `too_many_exports`,
`export_not_ready` (409), `export_not_found` (404), `export_range_invalid` and `time_zone_invalid`
(400).

## Upgrading

The migration `AddConversationExports` adds the empty table `conversation_exports`. Nothing else
changes.
