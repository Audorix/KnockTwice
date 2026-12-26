# Backup and restore

An installation keeps its state in three places. Back them up **together**, from the same moment:

| What | Where (defaults) | Contains |
| --- | --- | --- |
| Database | SQLite file `App_Data/chatx.db`, or the PostgreSQL database | Accounts, organizations, conversations, messages, settings changed in the administration, audit log, **Data Protection keys** (they protect sign-in cookies, widget signing secrets, connections to Microsoft 365 and Google Drive, and the access to company drives with documents) |
| Attachment files | `App_Data/attachments` (`Storage:Local:Path`), or your S3 bucket | File contents; the database only holds their records |
| Settings file | `App_Data/chatx.settings.json` (`Setup:SettingsPath`) | What the setup wizard and **Admin → Providers** saved, including database and email passwords. Keep this backup private |

Files referenced by messages that are missing after a restore stay listed but cannot be
downloaded; records for files that are not in the database are ignored. Restoring both from the
same backup keeps them consistent.

The **search index** needs no backup of its own. With the default database provider it lives in
the database; with OpenSearch, rebuild it after a restore (**Admin → Providers → Search index →
Rebuild index**).

## SQLite (without Docker)

SQLite runs in WAL mode, so copy the files while the API is stopped (or use SQLite's own backup).

```sh
systemctl stop chatx
tar czf chatx-$(date +%F).tgz -C /opt/chatx/api App_Data   # chatx.db*, attachments, settings file
systemctl start chatx
```

Without stopping the API, take a consistent copy of the database with the `sqlite3` tool and copy
the rest of `App_Data` next to it:

```sh
sqlite3 /opt/chatx/api/App_Data/chatx.db ".backup '/backup/chatx.db'"
```

**Restore:** stop the API, put `App_Data` back (database file, `attachments`, settings file), run
`dotnet Audorix.ChatX.Api.dll migrate` (needed when the backup is older than the installed
version; safe otherwise) and start the API.

## PostgreSQL (without Docker)

```sh
pg_dump -h db.example.org -U chatx -d chatx --format=custom -f chatx-$(date +%F).dump
tar czf chatx-files-$(date +%F).tgz -C /opt/chatx/api App_Data
```

`pg_dump` gives a consistent snapshot while the API keeps running; files uploaded during the dump
may be in the archive without a record, which is harmless.

**Restore** into an empty database:

```sh
createdb -h db.example.org -U postgres -O chatx chatx
pg_restore -h db.example.org -U chatx -d chatx --no-owner chatx-2026-11-23.dump
tar xzf chatx-files-2026-11-23.tgz -C /opt/chatx/api
dotnet Audorix.ChatX.Api.dll migrate
```

To restore over an existing database instead, add `--clean --if-exists` to `pg_restore`.

## Docker

See [deployment-docker.md](deployment-docker.md#operating-it): `pg_dump` inside the
`postgres` container plus an archive of the `api-data` volume.

## S3-compatible storage

With `Storage:Provider=S3` the files live in the bucket. Use the provider's versioning or
replication, and restore the bucket to the same point in time as the database.

## Documents on company drives

If an organization keeps its documents in its own SharePoint library or Google shared drive
([Phase 83](releases/phase-83-company-storage.md)), those files are **not** in the installation's
backup. The organization has to cover them itself. After a restore from an older backup, documents
deleted since then stay listed but cannot be opened.

Moving documents to a drive or back ([Phase 84](releases/phase-84-company-drive-move.md)) deletes the originals.
A database backup from before the move refers to the old places. **Make a new backup when a move has ended**, and
if you have to restore an older one, restore the files of the same date too. Documents moved out of a
drive since then can only come back from the recycle bin or the company's own backup.

## Webhooks

After a restore, webhook deliveries that were waiting at the time of the backup are sent again, with the same
`webhook-id`, so receivers can ignore them ([Phase 85](releases/phase-85-integrations.md)). Service account keys
work as they did then: remove again those that were removed since.

## Tickets

Zendesk tickets created after the backup are not linked to their cases after a restore. Link them again by number
([Phase 86](releases/phase-86-ticketing.md)). Requests that were not confirmed then are checked at Zendesk first, so
they create no second ticket.

## Deleted data and backups

Deleting an account, an organization or old messages (retention), and the end of the restore window
for deleted messages (Phase 78, 30 days by default) and of conversation exports (Phase 79, 7 days
by default) and of uploaded Slack files (Phase 80, 7 days at most), removes them from the live
installation only. Older backups still contain them until they expire, so keep backups only as
long as you need them and include their lifetime in your privacy notice.

## Members removed after the backup

A restore brings back access as it was at the time of the backup. Members and guests removed since then are members again,
people signed out are signed in again, and service accounts and invitations revoked since then work again. When you go
back to an older backup, use the audit log of the old installation, if you still have it, to remove them again **before**
you let people in.

## Reporting backups

Let your backup script report how it went. Administrators then see the last good backup under **Admin → Overview** and
get one email when backups fail or stop ([Phase 87](releases/phase-87-recovery-tools.md)):

```sh
cd /opt/chatx/api
if /opt/chatx/backup.sh; then
  dotnet Audorix.ChatX.Api.dll report-backup ok
else
  dotnet Audorix.ChatX.Api.dll report-backup failed all "see /var/log/chatx-backup.log"
fi
```

Use `database` or `files` in place of `all` when they are backed up separately. `Backup:MaxAge` sets how old the last
good backup may be, 2 days by default. The command needs the same configuration as the API, including environment variables.

## Checking a restored copy

1. Restore the backup to a separate place, never over the live installation: another folder or machine, an **empty
   database** and, with S3 or Azure, a copy of the bucket or container.
2. Point the configuration there to the copy. **The settings file from the backup still names the live database and
   storage.** Change it, or set `Database__ConnectionString` and `Storage__…`, before you run anything.
3. Run `migrate` if the backup is from an older version, then the check. Do not start the API: it would send waiting
   emails and webhooks a second time.
4. Take the result to the live installation and record it there.

```sh
dotnet Audorix.ChatX.Api.dll verify-restore restore-check.json     # on the copy
dotnet Audorix.ChatX.Api.dll report-restore restore-check.json     # in the live installation
```

The check reads every file and changes nothing. [What it checks](releases/phase-87-recovery-tools.md#what-is-checked-in-a-restored-copy).

## Practising a restore

To practise an upgrade and the recovery from a failed one (restore the pre-upgrade backup and run
the previous version again), use `scripts/upgrade-drill.ps1`. It runs in Docker with PostgreSQL;
see the script header for how to build the previous version's image.

`scripts/restore-drill.ps1` runs the procedure above on throwaway data: it creates accounts, a
conversation, a message and an attachment, takes a backup, restores it into a new location, runs
`verify-restore` there and checks that members have the access they had, people sign in, the history and contacts are there and the attachment downloads
unchanged (SHA-256).

```powershell
dotnet build Audorix.KnockTwice.slnx -c Release
./scripts/restore-drill.ps1 -Provider Sqlite
```

```powershell
$env:CHATX_TEST_POSTGRES = "Host=localhost;Port=5432;Username=postgres;Password=...;Database=postgres"
./scripts/restore-drill.ps1 -Provider PostgreSql -PgBin "C:\Program Files\PostgreSQL\18\bin"
```

It never touches a real installation: everything is created in a temporary folder (and, for
PostgreSQL, in two new databases that are dropped at the end).
