# Phase 78: Restoring deleted messages

A deleted message can be restored for 30 days, with its files, by the person who deleted it. See
[ADR-042](../ADR.md#adr-042-a-restore-window-for-deleted-messages) for the decisions.

## Using it (web)

- **Right after deleting:** the deleted message shows **Restore**, only to you.
- **Later:** open the conversation → **More actions** → **Recently deleted (n)**. The list shows the
  text, the file names and the last day to restore. It holds your 100 latest deletions, including
  replies in threads.
- **Erase now:** **Delete for good** in that list erases the text and the files at once.

The mobile app cannot delete or restore messages. It shows a restored message as soon as it is back.

## Who can restore what

| Deleted by | Can be restored by |
| --- | --- |
| The author | The author |
| An owner or administrator of a group or channel | That person, while they still have the role |

You need access to the conversation, it must not be a read-only channel, and in a direct chat neither
person may have blocked the other.

## What comes back

The text, files and mentions, at the old position, for everyone. The thread's reply count and search
follow. Reactions, pins and bookmarks do not come back, and nobody is notified again. People who left
in the meantime are not mentioned again.

## Retention and purge

| Event | Text and files |
| --- | --- |
| Message deleted | Hidden from everyone at once; kept for the window |
| Window over | Restoring is refused; erased within a few minutes |
| **Delete for good** | Erased at once |
| Account of the person who deleted it is deleted | Erased within a few minutes |
| Message older than `Retention:MessageDays`, or organization deleted | Erased with the message |

Administrators set the window under **Administration → Settings → Data
retention** (`Retention:DeletedMessageDays`, 0–365, default 30). `0` erases at once, as before this
version. A shorter window also applies to messages that are already deleted. Kept files count towards
their owner's storage quota. If storage cannot be reached, removing the files is tried again every
minute. Backups keep their own copies until they expire.

## API

| Endpoint | What it does |
| --- | --- |
| `GET /api/v1/conversations/{id}/deleted-messages` | What the caller deleted and can restore, with `windowDays` |
| `POST /api/v1/conversations/{id}/messages/{messageId}/restore` | Restores; returns the message |
| `DELETE /api/v1/conversations/{id}/deleted-messages/{messageId}` | Erases for good |

New error code: `message_not_restorable` (404), the same answer whether the message was deleted by
someone else, is too old or was never deleted. Clients get a restored message as `MessageUpdated`
with a higher `version` and `deletedAtUtc` null, so a deleted message is no longer always the last
state.

## Upgrading

The migration `AddRestoreWindow` adds the empty table `deleted_messages`. Messages deleted before the
upgrade were already erased and cannot be restored. The window starts at 30 days: set it to 0 first
if your privacy notice promises immediate erasure.
