# Release 4 gate checks (2026-12-26)

The roadmap's release gate for Release 4: guest removal takes effect, restores and imports preserve valid access, exports
expire, and retried imports or webhook deliveries can be handled without duplicates. It was checked on one machine with
the code of Phase 87, on SQLite and PostgreSQL 18, with automated tests and the restore drill. Other companies' services
were simulated ([open checks](#not-covered)).

## Gate checks

| Check | Result | What was verified |
| --- | --- | --- |
| Guest removal takes effect | Passed | A removed guest gets "not found" for the room at once and has no rooms left. Invited to one room again, they do not get the others back. When access to a room runs out, reading and writing are refused immediately, waiting email notifications are dropped, and other rooms stay (`BusinessTests`) |
| A restore preserves valid access | Passed | The restore drill, 12 checks on each database: accounts sign in, a member still has the organization, a member removed before the backup has not, and history, contacts and the attachment (SHA-256) are the same. `verify-restore` finds the copy complete, and notices a file taken away |
| Damage in a restored copy is found | Passed | A lost file, a changed one, workspace access without membership, secrets without their key, and on PostgreSQL a missing constraint and index are each reported. The check changes nothing (`RecoveryTests`) |
| An import preserves valid access | Passed | People matched by email address see the channels they were in. A private Slack channel stays private, an archived one archived, and direct messages stay out. Somebody with an account who does not belong to the organization is not let in (`ImportTests`) |
| Exports expire | Passed | A finished export can be downloaded only by the person who made it, and is erased with its file after its time (`ExportTests`) |
| Retried imports | Passed | An import that failed halfway goes on without duplicates. Uploading the same file again offers nothing to import (`ImportTests`) |
| Retried webhook deliveries | Passed | Every attempt of a delivery, also one sent again by hand, has the same `webhook-id` and content, so receivers can recognize it. Several workers do not send one twice (`ServiceIntegrationTests`) |

## Automated tests (same code)

- Unit tests: 472 passed. Architecture tests: 20 passed. Web type-check passed, and the web tests: 212 passed.
- Integration tests on SQLite and PostgreSQL 18: the full run was still going when this was recorded, with 209 passed
  and none failed. That includes the guest, import and export checks above. `RecoveryTests` passed in a run of their own.
  The webhook checks (`ServiceIntegrationTests`) last passed in the full run for Phase 86 on the same day (330 passed).
- Restore drill: 12 checks passed on each database.

## Worth knowing

- **Restoring an older backup brings back access that was withdrawn since.** Members and guests removed after the backup
  are members again. See [Members removed after the backup](../backup-restore.md#members-removed-after-the-backup).
- A receiver that ignores `webhook-id` can process a repeated delivery twice.

## Not covered

These need accounts or people that were not available, and stay open:

- Linking, storing and moving documents with a real Microsoft tenant and Google Workspace (Phases 81 to 84).
- Webhooks and service accounts with a real receiving system (Phase 85).
- Tickets in a real Zendesk account (Phase 86).
- Checking a restored copy whose files are in a real S3 bucket or Azure container (Phase 87).
