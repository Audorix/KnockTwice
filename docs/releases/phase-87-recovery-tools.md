# Phase 87: Operator recovery tools

Knock Twice shows when the last good backup was made, warns administrators when backups fail or stop, and checks
whether a restored copy is complete. See [ADR-051](../ADR.md#adr-051-operator-recovery-tools) for the decisions and
[Backup and restore](../backup-restore.md) for the procedure. The release gate of these phases is recorded in
[Release 4 gate checks](release-4-gate-checks.md).

**Knock Twice makes no backups itself.** Your own tools do, and report the result.

## Commands

The commands run where the API is installed, with its configuration. They start no server and no background work.

| Command | What it does |
| --- | --- |
| `report-backup <ok\|failed> [all\|database\|files] ["note"]` | Records how a backup went. Without a part it stands for both |
| `verify-restore [result.json]` | Checks the database and files it is configured with, and writes the result to a file |
| `report-restore <result.json>` | Records that result in the live installation. A result of another installation is refused |

They end with 0 when all is well, 3 when something failed or the copy is not complete, and 64 when called wrongly.

## What is checked in a restored copy

| Part | Check |
| --- | --- |
| Database | Every table can be read and no migration is missing. SQLite: its own integrity and reference checks. PostgreSQL: every constraint and index exists and is valid |
| Access | There is an active installation administrator, every account has a profile, and nobody has access to a workspace without belonging to its organization. An organization without an owner is reported, but does not fail the check |
| Stored secrets | The key each one was protected with is in the backup |
| Files | Every attachment is read completely and compared by size and SHA-256 |

- **It changes nothing** in the copy and sends nothing. The result holds counts and identifiers, without names or
  content.
- **Not checked:** files on organizations' own drives (they are counted), conversation exports and uploaded Slack
  files (they expire within days), and the settings file.
- It shows the time of the newest message, so you can see how old the backup really is.
- An attachment deleted between the backup of the database and that of the files is reported as missing.

## In the administration

**Overview** shows the last good backup of the database and of the files, and the last restore check. Whoever may read
the installation's overview sees it.

A backup counts as overdue after `Backup:MaxAge`, 2 days by default. When one is overdue or failed:

- the overview shows a warning;
- every active installation administrator with a confirmed address gets **one** email, for the database and the files
  separately. The next one comes only after a good backup and a new problem.

Until the first report nothing is expected and no email is sent.

## API

`GET /api/v1/admin/recovery` (permission `installation.read`) returns the state of both parts, the last restore check and
the 20 newest reports. Reports can only be made with the commands.

## Upgrading

- The migration `AddRecoveryReports` adds the empty table `recovery_reports`. Reports older than 400 days are deleted
  when a good one arrives.
- Add `report-backup` to your backup script to use the warnings.
