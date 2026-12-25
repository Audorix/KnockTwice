# Phase 77: Your own archive

Each person can take a conversation off their list without leaving it. See
[ADR-041](../ADR.md#adr-041-a-personal-reversible-archive) for the decisions.

## Using it

- **Archive on the web:** open the conversation → **More actions** → **Archive conversation**, or
  **Archive for me only** in a channel. **Undo** appears above the list.
- **Archive in the mobile app:** **Archive** at the top of the conversation.
- **Find it again:** **Archive (n)** at the end of the list, or search. The conversation can be opened,
  read and written in as before.
- **Take it out:** **Move out of archive** on the web, **Unarchive** in the mobile app.

It works for direct chats, groups and channels. Only you see your archive; for other people nothing
changes. Website conversations are closed in the support inbox instead.

## When a conversation comes back by itself

| Notification level | Comes back with |
| --- | --- |
| All messages | Any new message |
| Only mentions | A message that mentions you |
| Nothing | Nothing |

A reply that stays in a thread counts only if you follow the thread or it mentions you. Writing in
the conversation yourself always brings it back. Joins, renames and similar entries do not.

While a conversation is archived, its unread messages are left out of the unread counts, and it is not
listed under **Unread** or **Needs my reply** in Activity. Mentions stay listed. Archiving removes your pin.

## Difference from archiving a channel

Archiving a channel on its page makes it read-only for everyone (`archivedAtUtc`). Your own archive
only changes your list (`personallyArchived`).

## API

| Endpoint | What it does |
| --- | --- |
| `PUT /api/v1/conversations/{id}/archived` with `archived` | Archives for the caller, or takes out |
| `GET /api/v1/conversations/page?archived=true` | The caller's archive |

`GET /api/v1/conversations/page` now leaves archived conversations out and returns `archivedCount`.
`GET /api/v1/conversations` still returns all of them, with `personallyArchived`. New error code:
`archive_unavailable` (409, website conversations). The caller's other devices get
`ConversationUpdated` with the change `archived` or `restored`.

## Upgrading

The migration `AddPersonalArchive` adds one empty column. Nothing is archived by the upgrade.
