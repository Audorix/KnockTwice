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

## Release environment checks still required

- Complete the rich-text paste, send, edit, and reopen acceptance check.
- Test Azure Blob connection and attachment read/write/delete against a real Azure test container.

These environment-dependent checks are not represented as complete. Release 1 remains open until
the rich-text acceptance and Azure connection gates are closed and the upgrade/recovery path is
validated in the release environment.

## Operational references

- [Database migrations](../database-migrations.md)
- [Backup and restore](../backup-restore.md)
- [Phase 19 rich text](phase-19-rich-text.md)
- [Phase 45 Azure Blob storage](phase-45-azure-blob-storage.md)
