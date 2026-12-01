# Release 1 release checks: storage migration and support layout (2026-12-01)

The roadmap's four Release 1 release checks. The editor check passed on 2026-11-28 and the
multi-node check on 2026-11-29 (see [Phase 51](phase-51-install-upgrade-recovery.md#rich-text-acceptance-check-2026-11-28)
and [Phase 52](phase-52-multi-node-signalr.md)). This run closes the other two: the **migration
release check** and the **support layout release check**. The migration check found four defects;
they are fixed (below), and the check passed on the fixed code.

## Migration release check

### Setup

- A Release build of the API on a local installation (SQLite), with all three providers configured
  through the settings file, as the admin provider page saves them:
  - **Local**, a folder next to the database;
  - **S3**: a SeaweedFS S3 server in Docker (`chrislusf/seaweedfs`, a real S3 API with access keys
    and a private bucket);
  - **Azure Blob**: the Azurite emulator in Docker (`mcr.microsoft.com/azure-storage/azurite`).
- 30 text files of about 4 MB (115 MB) sent in a direct conversation, plus small files uploaded at
  the steps below. Each file's SHA-256 was recorded at upload. **Verify** below means: the other
  participant downloads every file through the API and each matches its recorded SHA-256, and the
  database shows which provider each attachment uses.
- The rollback window was set to 2 minutes (`Attachments:MigrationRollbackWindow=00:02:00`) so the
  source cleanup could be checked in the same run.
- Restarts were real process restarts; interruptions were the API process being killed
  (`taskkill /F`) while a copy job was running.

### Results

| Step | Result | What was verified |
| --- | --- | --- |
| Local → S3: copy with pause and resume | Passed | Dry run: 30 files, 115 MB, no blockers. Paused at 4 files copied: no progress over 16 seconds while paused; resumed and finished, 30 of 30 copied and verified. |
| Local → S3: cutover | Passed | The switch verified every copied file, moved 30 references and waited for the restart; uploads were refused meanwhile (`storage_migration_cutover_in_progress`). After the restart: `CutoverComplete`, verify 30 of 30 on S3. New uploads went to S3. |
| Rollback after a new upload (S3 → Local) | Passed | A copy back to Local finished; one more file was uploaded after it, and the rollback was refused (`storage_migration_reconciliation_required`). A second copy back covered it, the rollback switched 33 references and waited for the restart (uploads refused). After the restart: `RolledBack`, verify 33 of 33 on Local, including the 3 files uploaded after the cutover. **Local → cloud → Local is complete.** |
| Local → Azure Blob, interrupted | Passed | The API was killed in the middle of the copy. After the restart the job was taken over and finished, 34 of 34 copied. Cutover and restart: `CutoverComplete`, verify 34 of 34 on Azure Blob, new uploads on Azure Blob. |
| Provider to provider: Azure Blob → S3, interrupted | Passed | Killed in the middle of the copy and restarted: the job finished, 36 of 36. Cutover and restart: verify 36 of 36 on S3. |
| Source cleanup after the rollback window | Passed | Refused while the window was open (`storage_migration_rollback_window_open`). After it: `SourceCleaned`, 36 Azure copies removed, 0 kept, 0 failed; verify 36 of 36 still on S3. |
| Cloud → Local: S3 → Local | Passed | Copy, cutover and restart: `CutoverComplete`, verify 36 of 36 on Local. |
| Interruption in the middle of a file | Passed | The S3 server was paused so an upload hung, and the API was killed with 1 file copying and 35 pending (13:00:20 UTC). After the restart the job was taken over at the end of its 2-minute lease and finished, 36 of 36 (13:02:24). |
| Failed items stay readable at the source and appear in the report | Passed | Azurite was stopped during a Local → Azure Blob copy. The file failed after 5 attempts; the job report names it (`failedItems`: file name, size, attempts, error), the switch is refused (`storage_migration_not_ready_for_cutover`), and verify 36 of 36 from Local. A first, broken run (below) also ended with 9 failed files that were all still served from Local. |
| Audit | Passed | The audit log holds 4 `admin.storage_migration.cutover` entries, 1 `rollback`, and `source_cleanup_started` and `source_cleanup_completed`. |

### Defects found and fixed

1. **Copying to S3 always failed.** The S3 upload sends the file as HTTP content, which disposes
   the stream; the copy worker's hashing stream disposed its SHA-256 with it, and reading the hash
   afterwards failed (`ObjectDisposedException`). Every Local → S3 and Azure → S3 copy failed
   after 5 attempts. The existing tests only copied *to* Local. The hash now lives outside the
   stream. Test: `Storage_migration_copy_job_copies_local_files_to_s3`.
2. **A switch could be undone while it was running.** Cutover and rollback mark the job
   `CuttingOver` and then verify every copied file, which takes seconds. The worker's recovery for
   a switch left behind by a process exit ran every 2 seconds, took the running switch for an
   interrupted one and reset the job to `Completed`. The request still moved the references and
   saved the new provider, so the job lost track of the switch: uploads were not paused before the
   restart, and the switch could no longer be rolled back from the job. Recovery now only touches a
   switch that began before the process started, and the request fails if the job is no longer
   `CuttingOver` before it changes the provider setting. Test:
   `Storage_migration_switches_left_by_an_exit_are_released_but_a_switch_in_progress_is_not`.
3. **An interrupted copy waited up to 30 minutes.** A job and the file being copied held a
   30-minute lease, so after a process exit the restarted API did not continue the job until it
   ran out (measured: no progress for over 4 minutes). Leases are now 2 minutes, renewed every
   30 seconds while a file is copied or cleaned up, so a long file keeps its lease; a file another
   worker is still copying is left to it; and a job waiting only for such a file looks again when
   that file's lease runs out. Test:
   `Storage_migration_copy_job_left_by_an_exit_resumes_leaves_a_busy_file_and_reports_failed_ones`.
4. **Failed files were only counted.** The job report and the admin page showed "n failed" but not
   which files. The report now lists up to 20 failed files with their error, and the admin page
   shows them and says they stay on the source.

## Support layout release check

Run in the browser on the Release 2 gate installation: the owner (a support agent) with five open
assigned cases, Release build of the API and the web app in development mode.

| Check | Result | What was verified |
| --- | --- | --- |
| Two and four assigned chats | Passed | Four chats side by side; two chats side by side. |
| Maximize each chat in turn and restore | Passed | Each of the four chats in turn filled the workspace while the other three were parked; restore brought back the same four chats in the same order every time. |
| Other pane assignments stay available after restore | Passed | After each restore all four assignments were unchanged. |
| Layout remembered per user and organization | Passed | After a reload: the maximized chat was still maximized and restore brought back the four chats; the two-chat choice was still selected. The layout is stored per user and organization (`chatx.support.desktop.{user}.{organization}`) in the browser. |
| Inbox expanded | Passed | With the inbox expanded, maximize and restore worked and the inbox stayed open. |
| Stacked layout | Passed | At 1100 pixels wide the workspace showed two chats stacked ("Showing 2 stacked") with four selected; maximize and restore worked, and widening again showed all four chats in their places. |

Observations, not defects of the check: the layout is remembered in that browser only, not across
devices; and after a reload with a maximized chat, keyboard focus starts on the chat named in the
address, which may be one of the parked chats.

## Other Release 1 gaps closed in this run

An audit of Release 1 against the roadmap on 2026-12-01 found two smaller gaps outside the release
checks:

- **Auditable permission changes:** role and group changes were recorded without saying where they
  apply, so organization and workspace changes could not be told apart. Each entry now records the
  scope and the organization and workspace (test:
  `Effective_access_review_supports_organization_and_workspace_contexts`).
- **Role-gated translation:** no API test proved that a user without `messages.translate` is
  refused. Test `Only_users_granted_messages_translate_can_translate_and_deny_takes_it_away`
  covers an unassigned user, a granted one, the sender without the permission, and Deny through a
  second group.

## Not covered

- The live Azure Blob check against a real Azure storage account (deferred until an account is
  available; see [Phase 51](phase-51-install-upgrade-recovery.md#deferred-live-azure-blob-check-2026-11-29)).
  This run used the Azurite emulator, which covers the provider through the same SDK but not a real
  account, its permissions or network.
- S3 was SeaweedFS; AWS S3 and Cloudflare R2 were not used.
