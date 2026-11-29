# Phase 51: Install, upgrade, and recovery gate

## Completed verification

- Built `Audorix.KnockTwice.slnx` in Release configuration with zero warnings and errors.
- Confirmed EF reports no pending model changes for either the SQLite or PostgreSQL migration snapshot.
- Ran `scripts/restore-drill.ps1 -Provider Sqlite` against a disposable installation. The drill
  migrated a clean database, created accounts and a conversation, backed up the database and
  attachment, restored both into a new location, and verified sign-in, contacts, message history,
  attachment reference, attachment download, matching SHA-256, and sending a new message. All seven
  checks passed.
- Improved restore-drill timeout diagnostics to report the last readiness response.

## Upgrade and failed-upgrade recovery (2026-11-28)

`scripts/upgrade-drill.ps1` runs the documented upgrade order (docs/database-migrations.md) in
Docker on PostgreSQL 18, on throwaway data. It was run from 1.0.0 (built from the `v1.0.0` tag) to
the published 1.1.0 image (`ikemyle/knocktwice-api:1.1.0`). All 29 checks passed:

- 1.0.0 installed and migrated (25 migrations); two accounts, a contact, an organization, a direct
  conversation and a message with an attachment were created and checked.
- Backup taken with `pg_dump --format=custom` plus the API data volume.
- 1.1.0 started before `migrate` reports `/health/ready` as not ready (503).
- `migrate` applied the 17 new migrations (25 -> 42); running it again changed nothing.
- After the upgrade, `/health/ready` is ready; both accounts sign in with their existing passwords;
  the organization, contact, message, attachment reference and attachment bytes (SHA-256) are
  unchanged; new messages can be sent and read.
- Failed-upgrade recovery: the upgraded database was dropped, the pre-upgrade dump restored with
  `pg_restore` and the data volume restored; 1.0.0 started on it with the same checks passing, the
  post-upgrade message absent, and new messages working. This also covers a PostgreSQL restore of
  the database together with its attachments.

The drill runs the API with `ASPNETCORE_ENVIRONMENT=Development` (the plain-HTTP test client needs
non-`Secure` cookies) and `Identity:AutoConfirmEmail`. Data Protection keys and the `Audorix.ChatX`
application name are unchanged across the `Audorix.KnockTwice` namespace rename, so existing
sign-ins and protected settings stay readable.

Finding: the `v1.0.0` tag no longer builds with the current `mcr.microsoft.com/dotnet/sdk:10.0`
image, because a newer analyzer reports CA1861 in its migration files and the build treats warnings
as errors. The drill built it with `-p:TreatWarningsAsErrors=false`; the published 1.1.0 image was
not affected. Pinning the SDK image version in `docker/api.Dockerfile` would keep release tags
rebuildable.

## Rich-text acceptance check (2026-11-28)

Run in a browser (desktop width) against the published 1.1.0 images (quick-start Compose file,
throwaway install). One message was built with the composer's own controls: multi-line text pasted
into the rich-text editor (through its paste handler), then bold, italic, bulleted list, quote and a
link applied with the editor toolbar; inline code typed in the composer; and a Python code block
inserted through the Code block dialog. The snippet had nested indentation, a tab-indented line, a
blank line, trailing spaces and a line containing three backticks.

| Step | Result |
| --- | --- |
| Paste into the rich-text editor | **Pass.** Plain text kept with its line breaks; pasted HTML and a script tag were ignored. |
| Send | **Pass.** The server stored exactly the composer's Markdown. All formats rendered; the code block shows "python", 20 highlighted tokens, and text identical to the snippet. |
| Edit (plain) | **Pass.** The edit box opened with the exact source; after adding words to the bold text and saving, every format and the code were unchanged and the message was marked edited. |
| Reopen | **Pass.** After a full page reload the message rendered with the same structure and identical code. |
| Edit through the rich-text editor | **Fail (language), fixed the same day.** Opening the sent message in the rich-text editor and applying it unchanged rewrote the fence as four backticks (correct, because the code contains three). The renderer only recognises three-backtick fences, so it read the language as `` `python ``, rejected it, and showed the block as "Plain text" without highlighting. The code text stayed identical. Cause: `parseBlocks` in `web/apps/chat-web/src/shared/richText.tsx`. |
| Copy a sent code block | **Pass.** Copy code passed text identical to the original snippet (indentation, tab, trailing spaces, blank line) to the clipboard and showed "Copied". |

Also noticed:

- Pasting several lines into an empty rich-text editor makes each line very tall: the browser copies
  the editor's wrapper element per line, and `.cx-rich-editor-surface .cx-rich` has a 22rem minimum
  height (`styles/theme.css`). The resulting Markdown is correct. Fixed: the height now applies to the
  editor surface only.
- When the browser refuses clipboard access, Copy code did nothing visible. Fixed: it falls back to
  the browser's copy command and otherwise shows "Copy failed".
- On phone widths the composer hides the Code block button on purpose (`styles/design.css`); the
  rich-text editor button stays available.

**Fix and recheck.** Messages, previews (`toPlainText`) and email/push text
(`MessageText.ToPlain`) now follow CommonMark fences: three or more backticks open a block, the
language follows them, and only a line of at least as many backticks closes it. The Code block
dialog now uses a longer fence when the snippet needs one, as the rich-text editor already did. New
web and .NET tests cover four-backtick fences with lines that start with three backticks; all 131
web tests and the `MessageTextTests` pass. In the browser (dev build against a throwaway API), the
message that failed renders as "python" with highlighting and identical code, keeps it after the
rich-text editor round trip, and a snippet containing a fenced bash example inserted through the Code
block dialog renders as one intact Markdown block. The rich-text acceptance check is closed.

Ten unit tests in `AdministrationRulesTests` and `MessageTranslationTests` fail with and without this
change; they are unrelated and pre-existing.

## Release environment checks still required

- Test Azure Blob connection and attachment read/write/delete against a real Azure test container.

This check is not represented as complete. The upgrade/recovery and rich-text gates are closed
(above); this phase stays open until the Azure connection check passes.

## Operational references

- [Database migrations](../database-migrations.md)
- [Backup and restore](../backup-restore.md)
- [Phase 19 rich text](phase-19-rich-text.md)
- [Phase 45 Azure Blob storage](phase-45-azure-blob-storage.md)
