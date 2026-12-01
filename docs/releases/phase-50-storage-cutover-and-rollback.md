# Phase 50: Verified storage cutover and rollback

Phase 48 copies attachment content while each attachment continues to reference its source. Phase
50 adds an explicit cutover and a rollback procedure.

## Cutover

1. Run the storage preflight and start a copy job as in Phase 48.
2. Wait for the job to reach `Completed`. Failed or skipped files prevent cutover.
3. In the job card, select **Switch to destination**. The API compares every current ready or
   quarantined attachment with the copied manifest and reads the destination object again to verify
   its size and SHA-256. New, pending, changed, missing, or unreadable content blocks the switch.
4. When verification passes, the API closes the upload gate, updates attachment provider references,
   saves the new default provider, and marks the job `AwaitingRestart`.
5. Restart the application. Its worker confirms the destination is active and changes the job to
   `CutoverComplete`; uploads then resume. The previous provider configuration and bytes remain
   available during the rollback window.

The upload and attachment-forwarding paths check the cutover gate before creating new attachment
records. The inventory check also blocks on unfinished uploads. Existing conversations and
attachment IDs remain unchanged.

## Rollback

1. From a `CutoverComplete` job, select **Copy files back for rollback**. This creates a normal
   verified copy job from the active destination back to the original source, including attachments
   uploaded since cutover.
2. Wait for that reverse job to reach `Completed`. Select **Roll back to source** on the original
   job.
3. The API verifies that the reverse job covers the current destination inventory and verifies the
   restored source bytes by size and SHA-256. If new or changed files are missing from the reverse
   job, the rollback is blocked; start another reverse copy and retry.
4. The API closes uploads, restores the attachment references and default provider, and marks the
   original job `RollbackAwaitingRestart`. Restart the application; the worker confirms the source
   provider is active, marks the job `RolledBack`, and resumes uploads.

The old provider's objects are never deleted automatically; see [Source cleanup](#source-cleanup).

A switch that is still running (its request is verifying the files) is never reset by the worker;
the request checks that the job is still switching before it changes the provider setting.

If the process exits during the provider-setting change, the background worker reconciles the
durable transition state with the configured provider on restart and either completes or releases
the cutover gate.

## Source cleanup

After a cutover, the previous provider still holds a copy of every migrated file, so the switch can
be rolled back. Those copies are kept for the rollback window, `Attachments:MigrationRollbackWindow`
(default 7 days), counted from the moment the job reached `CutoverComplete`. The job card shows the
date. After it, an administrator can select **Remove copies from {source}**:

1. The API refuses while the window is open (`storage_migration_rollback_window_open`), while a
   rollback copy is queued, running or paused (`storage_migration_rollback_copy_in_progress`), and
   unless the job is `CutoverComplete` with its destination as the active provider
   (`storage_migration_not_ready_for_source_cleanup`). It then records an audited
   `admin.storage_migration.source_cleanup_started` entry and marks the job `SourceCleanupQueued`.
2. The background worker checks every source copy of the job, and of any finished rollback copy
   (destination back to source) started after it:
   - kept (`in_use_at_source`) when an attachment still uses the previous provider;
   - kept (`active_copy_missing` / `active_copy_mismatch`) when the attachment's active copy cannot be
     read back with the recorded size and SHA-256;
   - otherwise removed from the previous provider, including copies of attachments deleted since the
     cutover.
   Failed deletions are retried with backoff and reported after five attempts.
3. The job ends as `SourceCleaned`, or `SourceCleanedWithWarnings` when copies were kept or could not
   be removed, with the counts on the card. A rollback copy whose files were removed becomes
   `Superseded`. An `admin.storage_migration.source_cleanup_completed` audit entry records the counts.

After source cleanup the switch can no longer be rolled back from this job. Attachment references,
the active provider and the active copies are never changed by the cleanup.

## API

- `POST /api/v1/admin/storage-migrations/{jobId}/cutover`
- `POST /api/v1/admin/storage-migrations/{jobId}/rollback` with `{ "reverseCopyJobId": "..." }`
- `POST /api/v1/admin/storage-migrations/{jobId}/clean-up-source`

All three endpoints require `providers.manage`. The copy and cutover records are durable in the existing
SQLite and PostgreSQL migration-job tables; no schema change is needed for this stage.
Cutover and rollback each add a separate audit entry containing the job IDs, provider direction,
and number of attachment references changed; source cleanup adds one when it is requested and one
when it finishes. Job responses include `sourceCleanupAvailableAtUtc` (while the cutover is
complete) and the `sourceDeletedFiles`, `sourceKeptFiles` and `sourceCleanupFailedFiles` counts. No
schema change: the cleanup outcome is kept in the existing migration-file state.
