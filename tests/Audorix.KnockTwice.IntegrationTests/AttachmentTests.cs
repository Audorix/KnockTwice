using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Audorix.KnockTwice.Infrastructure.Storage;
using Audorix.KnockTwice.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Audorix.KnockTwice.IntegrationTests.Support.ApiSession;
using static Audorix.KnockTwice.IntegrationTests.Support.TestUsers;

namespace Audorix.KnockTwice.IntegrationTests;

/// <summary>
/// Phase 7 acceptance: both storage providers work, metadata persists, unauthorized people cannot
/// read attachments, invalid types are rejected, configured limits are enforced, quarantine holds
/// files back, and cleanup removes what is no longer needed — on real SQLite and PostgreSQL.
/// </summary>
public sealed class AttachmentTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Storage_migration_dry_run_reports_inventory_without_changing_live_attachments()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var (admin, adminId) = await SignedInAsync(api, "migration-admin@example.org", "Migration Admin");
        var (ana, anaId) = await SignedInAsync(api, "migration-ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "migration-ben@example.org", "Ben");
        using var _1 = admin;
        using var _2 = ana;
        using var _3 = ben;
        await using (var scope = api.Services.CreateAsyncScope())
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(adminId, Roles.InstallationAdministrator, Ct)).Succeeded);
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var conversationId = await DirectAsync(ana, benId);
        var bytes = TestFiles.Png(2048);
        var upload = await ana.UploadAsync($"/api/v1/conversations/{conversationId}/attachments", "migration.png", bytes, "image/png");
        AssertStatus(HttpStatusCode.Created, upload);
        var attachmentId = (await JsonAsync(upload)).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{conversationId}/messages", new
        {
            clientMessageId = "migration-preflight-message", body = "Keep this file readable.", attachmentIds = new[] { attachmentId },
        }));

        var sameProvider = await admin.PostAsync("/api/v1/admin/storage-migrations/dry-run", new { sourceProvider = "Local", destinationProvider = "Local" });
        AssertStatus(HttpStatusCode.BadRequest, sameProvider);
        var dryRunResponse = await admin.PostAsync("/api/v1/admin/storage-migrations/dry-run", new { sourceProvider = "Local", destinationProvider = "S3" });
        AssertStatus(HttpStatusCode.OK, dryRunResponse);
        var report = await JsonAsync(dryRunResponse);
        Assert.Equal(1, report.GetProperty("totalFiles").GetInt64());
        Assert.Equal(bytes.Length, report.GetProperty("totalBytes").GetInt64());
        Assert.Contains(report.GetProperty("files").EnumerateArray(), file => file.GetProperty("id").GetGuid() == attachmentId);
        Assert.Contains("destination_unavailable", report.GetProperty("blockers").EnumerateArray().Select(item => item.GetString()));
        var liveDownload = await ben.GetAsync($"/api/v1/attachments/{attachmentId}/content");
        AssertStatus(HttpStatusCode.OK, liveDownload);
        Assert.Equal(bytes, await liveDownload.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task Storage_migration_copy_job_copies_local_files_to_s3()
    {
        // S3 uploads dispose the stream they send; the copy must still verify the hash it read.
        await using var s3 = await FakeS3.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var settings = new Dictionary<string, string?>(FakeS3.Settings("chatx")) { ["Storage:Provider"] = "Local" };
        await using var api = await StartAsync(db, settings, services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(s3.CreateHandler));
        var (admin, adminId) = await SignedInAsync(api, "migration-to-s3-admin@example.org", "Migration Admin");
        var (ana, anaId) = await SignedInAsync(api, "migration-to-s3-ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "migration-to-s3-ben@example.org", "Ben");
        using var _1 = admin; using var _2 = ana; using var _3 = ben;
        await using (var scope = api.Services.CreateAsyncScope())
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(adminId, Roles.InstallationAdministrator, Ct)).Succeeded);
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var conversationId = await DirectAsync(ana, benId);
        var content = TestFiles.Png(64 * 1024);
        var attachmentId = await UploadReadyAsync(ana, conversationId, "to-s3.png", content);
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{conversationId}/messages", new
        {
            clientMessageId = "migration-to-s3-message", body = "File for S3.", attachmentIds = new[] { attachmentId },
        }));
        Assert.Empty(s3.Objects);

        var started = await admin.PostAsync("/api/v1/admin/storage-migrations", new { sourceProvider = "Local", destinationProvider = "S3" });
        AssertStatus(HttpStatusCode.Accepted, started);
        var jobId = (await JsonAsync(started)).GetProperty("id").GetGuid();
        JsonElement job = default;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(25);
        do
        {
            await Task.Delay(250, Ct);
            job = await JsonAsync(await admin.GetAsync($"/api/v1/admin/storage-migrations/{jobId}"));
        } while ((job.GetProperty("state").GetString() is "Queued" or "Running") && DateTimeOffset.UtcNow < deadline);

        Assert.Equal(("Completed", 1L, 0L), (job.GetProperty("state").GetString(), job.GetProperty("copiedFiles").GetInt64(), job.GetProperty("failedFiles").GetInt64()));
        Assert.Equal(content, Assert.Single(s3.Objects).Value.Data);
    }

    [Fact]
    public async Task Storage_migration_copy_job_left_by_an_exit_resumes_leaves_a_busy_file_and_reports_failed_ones()
    {
        // A job whose worker exited (expired lease) is taken over. A file with a live lease belongs to a
        // worker that is still copying it and is not copied a second time.
        await using var s3 = await FakeS3.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var settings = new Dictionary<string, string?>(FakeS3.Settings("chatx")) { ["Storage:Provider"] = "Local" };
        await using var api = await StartAsync(db, settings, services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(s3.CreateHandler));
        var (admin, adminId) = await SignedInAsync(api, "migration-resume-admin@example.org", "Migration Admin");
        var (ana, anaId) = await SignedInAsync(api, "migration-resume-ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "migration-resume-ben@example.org", "Ben");
        using var _0 = admin; using var _1 = ana; using var _2 = ben;
        await using (var scope = api.Services.CreateAsyncScope())
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(adminId, Roles.InstallationAdministrator, Ct)).Succeeded);
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var conversationId = await DirectAsync(ana, benId);
        var ids = new List<Guid>();
        foreach (var name in new[] { "busy", "left", "failed" })
        {
            ids.Add(await UploadReadyAsync(ana, conversationId, $"{name}.png", TestFiles.Png(4096)));
            AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{conversationId}/messages", new
            {
                clientMessageId = $"migration-resume-{name}", body = name, attachmentIds = new[] { ids[^1] },
            }));
        }

        var jobId = Guid.CreateVersion7();
        var busyFile = Guid.CreateVersion7();
        var leftFile = Guid.CreateVersion7();
        var failedFile = Guid.CreateVersion7();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            var now = DateTimeOffset.UtcNow;
            var rows = await data.Attachments.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(Ct);
            AttachmentStorageMigrationFile FileFor(Guid id, Guid attachmentId, string state, Guid? lease, long? until)
            {
                var row = rows.Single(x => x.Id == attachmentId);
                return new AttachmentStorageMigrationFile
                {
                    Id = id, JobId = jobId, AttachmentId = row.Id, StorageKey = row.StorageKey, FileName = row.FileName, ContentType = row.ContentType,
                    Size = row.Size, Sha256 = row.Sha256, State = state, Attempts = state == "Copying" ? 1 : 0, LeaseToken = lease, LeaseExpiresAtTicks = until,
                };
            }
            data.AttachmentStorageMigrationJobs.Add(new AttachmentStorageMigrationJob
            {
                Id = jobId, SourceProvider = "Local", DestinationProvider = "S3", State = "Running", CreatedAtUtc = now.AddMinutes(-5), UpdatedAtUtc = now.AddMinutes(-5),
                LeaseToken = Guid.NewGuid(), LeaseExpiresAtTicks = now.AddSeconds(-1).UtcTicks,
            });
            data.AttachmentStorageMigrationFiles.Add(FileFor(busyFile, ids[0], "Copying", Guid.NewGuid(), now.AddMinutes(10).UtcTicks));
            data.AttachmentStorageMigrationFiles.Add(FileFor(leftFile, ids[1], "Pending", null, null));
            var failed = FileFor(failedFile, ids[2], "Failed", null, null);
            failed.Attempts = 5;
            failed.LastError = "IOException: destination_verification_failed";
            data.AttachmentStorageMigrationFiles.Add(failed);
            await data.SaveChangesAsync(Ct);
        }

        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        string leftState;
        do
        {
            await Task.Delay(500, Ct);
            await using var scope = api.Services.CreateAsyncScope();
            leftState = (await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().AttachmentStorageMigrationFiles.AsNoTracking().SingleAsync(x => x.Id == leftFile, Ct)).State;
        } while (leftState != "Copied" && DateTimeOffset.UtcNow < deadline);
        await Task.Delay(TimeSpan.FromSeconds(4), Ct); // more worker passes
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            var files = await data.AttachmentStorageMigrationFiles.AsNoTracking().Where(x => x.JobId == jobId).ToListAsync(Ct);
            var job = await data.AttachmentStorageMigrationJobs.AsNoTracking().SingleAsync(x => x.Id == jobId, Ct);
            Assert.Equal(("Copied", "Copying", "Running"), (files.Single(x => x.Id == leftFile).State, files.Single(x => x.Id == busyFile).State, job.State));
            // The job looks again when the other worker's file lease runs out, not later.
            Assert.Equal(files.Single(x => x.Id == busyFile).LeaseExpiresAtTicks, job.LeaseExpiresAtTicks);
        }
        Assert.Single(s3.Objects);

        // The report names the file that could not be copied; it is still served from the source.
        var report = await JsonAsync(await admin.GetAsync($"/api/v1/admin/storage-migrations/{jobId}"));
        var item = Assert.Single(report.GetProperty("failedItems").EnumerateArray());
        Assert.Equal((ids[2], "failed.png", 5, "IOException: destination_verification_failed"),
            (item.GetProperty("attachmentId").GetGuid(), item.GetProperty("fileName").GetString(), item.GetProperty("attempts").GetInt32(), item.GetProperty("error").GetString()));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync($"/api/v1/attachments/{ids[2]}/content"));
    }

    [Fact]
    public async Task Storage_migration_switches_left_by_an_exit_are_released_but_a_switch_in_progress_is_not()
    {
        // The worker releases a switch a process exit left behind. A switch begun after the worker
        // started belongs to a running admin request (its verification can take a while) and must not
        // be reset under it.
        await using var s3 = await FakeS3.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var settings = new Dictionary<string, string?>(FakeS3.Settings("chatx")) { ["Storage:Provider"] = "Local" };
        await using var api = await StartAsync(db, settings, services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(s3.CreateHandler));
        var leftBehind = Guid.CreateVersion7();
        var inProgress = Guid.CreateVersion7();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            var now = DateTimeOffset.UtcNow;
            data.AttachmentStorageMigrationJobs.Add(new AttachmentStorageMigrationJob
            {
                Id = leftBehind, SourceProvider = "Local", DestinationProvider = "S3", State = "CuttingOver", CreatedAtUtc = now.AddHours(-2), UpdatedAtUtc = now.AddHours(-1),
            });
            data.AttachmentStorageMigrationJobs.Add(new AttachmentStorageMigrationJob
            {
                Id = inProgress, SourceProvider = "Local", DestinationProvider = "S3", State = "CuttingOver", CreatedAtUtc = now, UpdatedAtUtc = now.AddSeconds(1),
            });
            await data.SaveChangesAsync(Ct);
        }

        string StateOf(ChatXDbContext data, Guid id) => data.AttachmentStorageMigrationJobs.AsNoTracking().Single(x => x.Id == id).State;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        string released;
        do
        {
            await Task.Delay(500, Ct);
            await using var scope = api.Services.CreateAsyncScope();
            released = StateOf(scope.ServiceProvider.GetRequiredService<ChatXDbContext>(), leftBehind);
        } while (released == "CuttingOver" && DateTimeOffset.UtcNow < deadline);
        await Task.Delay(TimeSpan.FromSeconds(5), Ct); // more worker passes
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            Assert.Equal(("Completed", "CuttingOver"), (StateOf(data, leftBehind), StateOf(data, inProgress)));
        }
    }

    [Fact]
    public async Task Storage_migration_copy_job_verifies_destination_and_keeps_live_reference_unchanged()
    {
        await using var s3 = await FakeS3.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new(FakeS3.Settings("chatx")), services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(s3.CreateHandler));
        var (admin, adminId) = await SignedInAsync(api, "migration-copy-admin@example.org", "Migration Admin");
        var (ana, anaId) = await SignedInAsync(api, "migration-copy-ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "migration-copy-ben@example.org", "Ben");
        using var _1 = admin; using var _2 = ana; using var _3 = ben;
        await using (var scope = api.Services.CreateAsyncScope())
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(adminId, Roles.InstallationAdministrator, Ct)).Succeeded);
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var conversationId = await DirectAsync(ana, benId);
        var content = TestFiles.Png(8192);
        var attachmentId = await UploadReadyAsync(ana, conversationId, "copy-job.png", content);
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{conversationId}/messages", new
        {
            clientMessageId = "migration-copy-message", body = "File for migration.", attachmentIds = new[] { attachmentId },
        }));
        Assert.Single(s3.Objects);

        var started = await admin.PostAsync("/api/v1/admin/storage-migrations", new { sourceProvider = "S3", destinationProvider = "Local" });
        AssertStatus(HttpStatusCode.Accepted, started);
        var jobId = (await JsonAsync(started)).GetProperty("id").GetGuid();
        JsonElement job = default;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(25);
        do
        {
            await Task.Delay(250, Ct);
            job = await JsonAsync(await admin.GetAsync($"/api/v1/admin/storage-migrations/{jobId}"));
        } while ((job.GetProperty("state").GetString() is "Queued" or "Running") && DateTimeOffset.UtcNow < deadline);

        Assert.Equal("Completed", job.GetProperty("state").GetString());
        Assert.Equal(1, job.GetProperty("copiedFiles").GetInt64());
        Assert.Single(s3.Objects); // source bytes remain available
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Attachments.AsNoTracking().SingleAsync(x => x.Id == attachmentId, Ct);
            Assert.Equal("S3", row.StorageProvider); // the copy stage never cuts references over
        }
        var download = await ben.GetAsync($"/api/v1/attachments/{attachmentId}/content");
        AssertStatus(HttpStatusCode.OK, download);
        Assert.Equal(content, await download.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task Storage_migration_source_cleanup_waits_for_the_rollback_window_and_removes_only_unused_verified_copies()
    {
        // A finished Local -> S3 cutover (S3 active), seeded directly: copying and the restart-based
        // switch are covered by the tests above.
        await using var s3 = await FakeS3.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var settings = new Dictionary<string, string?>(FakeS3.Settings("chatx")) { ["Attachments:MigrationRollbackWindow"] = "1.00:00:00" };
        await using var api = await StartAsync(db, settings, services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(s3.CreateHandler));
        var (admin, adminId) = await SignedInAsync(api, "cleanup-admin@example.org", "Cleanup Admin");
        var (ana, anaId) = await SignedInAsync(api, "cleanup-ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "cleanup-ben@example.org", "Ben");
        using var _1 = admin; using var _2 = ana; using var _3 = ben;
        await using (var scope = api.Services.CreateAsyncScope())
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUserAccountManager>().AddToRoleAsync(adminId, Roles.InstallationAdministrator, Ct)).Succeeded);
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var conversationId = await DirectAsync(ana, benId);
        var contents = new Dictionary<string, byte[]>();
        var ids = new Dictionary<string, Guid>();
        foreach (var (name, size) in new[] { ("live", 4096), ("deleted", 2048), ("at-source", 3072), ("corrupt", 1024), ("after-cutover", 1536) })
        {
            contents[name] = TestFiles.Png(size);
            ids[name] = await UploadReadyAsync(ana, conversationId, $"{name}.png", contents[name]);
            AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{conversationId}/messages", new
            {
                clientMessageId = $"cleanup-{name}", body = name, attachmentIds = new[] { ids[name] },
            }));
        }

        var jobId = Guid.CreateVersion7();
        var reverseJobId = Guid.CreateVersion7();
        var keys = new Dictionary<string, string>();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            var local = scope.ServiceProvider.GetRequiredService<IAttachmentStorageProviderRegistry>().Resolve("Local");
            var now = DateTimeOffset.UtcNow;
            var rows = await data.Attachments.AsNoTracking().Where(a => ids.Values.Contains(a.Id)).ToListAsync(Ct);
            foreach (var (name, id) in ids)
            {
                var row = rows.Single(a => a.Id == id);
                keys[name] = row.StorageKey;
                Assert.Equal("S3", row.StorageProvider ?? "S3");
                await local.PutAsync(row.StorageKey, new MemoryStream(contents[name]), row.Size, row.ContentType, Ct); // the copy the cutover left behind
                data.AttachmentStorageMigrationFiles.Add(new AttachmentStorageMigrationFile
                {
                    Id = Guid.CreateVersion7(), JobId = name == "after-cutover" ? reverseJobId : jobId, AttachmentId = id, StorageKey = row.StorageKey,
                    FileName = row.FileName, ContentType = row.ContentType, Size = row.Size, Sha256 = row.Sha256, State = "Copied", CopiedAtUtc = now,
                });
            }
            data.AttachmentStorageMigrationJobs.Add(new AttachmentStorageMigrationJob
            {
                Id = jobId, SourceProvider = "Local", DestinationProvider = "S3", State = "CutoverComplete", CreatedAtUtc = now.AddDays(-10), UpdatedAtUtc = now.AddHours(-2),
            });
            data.AttachmentStorageMigrationJobs.Add(new AttachmentStorageMigrationJob
            {
                Id = reverseJobId, SourceProvider = "S3", DestinationProvider = "Local", State = "Completed", CreatedAtUtc = now.AddDays(-1), UpdatedAtUtc = now.AddDays(-1),
            });
            await data.SaveChangesAsync(Ct);
            // "deleted": its content is gone; "at-source": still served from Local; "corrupt": the active S3 copy no longer matches.
            await data.Attachments.Where(a => a.Id == ids["deleted"]).ExecuteUpdateAsync(x => x.SetProperty(a => a.ContentRemoved, true), Ct);
            await data.Attachments.Where(a => a.Id == ids["at-source"]).ExecuteUpdateAsync(x => x.SetProperty(a => a.StorageProvider, "Local"), Ct);
        }
        var corruptKey = s3.Objects.Keys.Single(k => k.EndsWith(keys["corrupt"], StringComparison.Ordinal));
        var tampered = s3.Objects[corruptKey].Data.ToArray();
        tampered[^1] ^= 0xFF;
        s3.Objects[corruptKey] = (tampered, s3.Objects[corruptKey].ContentType);

        var cleanup = $"/api/v1/admin/storage-migrations/{jobId}/clean-up-source";
        AssertStatus(HttpStatusCode.Forbidden, await ana.PostAsync(cleanup, new { }));
        var listed = await JsonAsync(await admin.GetAsync($"/api/v1/admin/storage-migrations/{jobId}"));
        Assert.True(listed.GetProperty("sourceCleanupAvailableAtUtc").GetDateTimeOffset() > DateTimeOffset.UtcNow);
        Assert.Equal("storage_migration_rollback_window_open", await ErrorCodeAsync(await admin.PostAsync(cleanup, new { })));

        var pausedReverse = Guid.CreateVersion7();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            await data.AttachmentStorageMigrationJobs.Where(x => x.Id == jobId).ExecuteUpdateAsync(x => x.SetProperty(j => j.UpdatedAtUtc, DateTimeOffset.UtcNow.AddDays(-2)), Ct);
            data.AttachmentStorageMigrationJobs.Add(new AttachmentStorageMigrationJob
            {
                Id = pausedReverse, SourceProvider = "S3", DestinationProvider = "Local", State = "Paused", CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await data.SaveChangesAsync(Ct);
        }
        Assert.Equal("storage_migration_rollback_copy_in_progress", await ErrorCodeAsync(await admin.PostAsync(cleanup, new { })));
        await using (var scope = api.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().AttachmentStorageMigrationJobs.Where(x => x.Id == pausedReverse).ExecuteDeleteAsync(Ct);

        var started = await admin.PostAsync(cleanup, new { });
        AssertStatus(HttpStatusCode.OK, started, await started.Content.ReadAsStringAsync(Ct));
        Assert.Equal("SourceCleanupQueued", (await JsonAsync(started)).GetProperty("state").GetString());
        Assert.Equal("storage_migration_not_ready_for_source_cleanup", await ErrorCodeAsync(await admin.PostAsync(cleanup, new { })));

        JsonElement job = default;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        do
        {
            await Task.Delay(250, Ct);
            job = await JsonAsync(await admin.GetAsync($"/api/v1/admin/storage-migrations/{jobId}"));
        } while (job.GetProperty("state").GetString() is "SourceCleanupQueued" or "SourceCleaning" && DateTimeOffset.UtcNow < deadline);

        Assert.Equal("SourceCleanedWithWarnings", job.GetProperty("state").GetString());
        Assert.Equal(2, job.GetProperty("sourceDeletedFiles").GetInt64()); // live, deleted
        Assert.Equal(2, job.GetProperty("sourceKeptFiles").GetInt64()); // at-source, corrupt
        Assert.Equal(4, job.GetProperty("copiedFiles").GetInt64());
        var reverse = await JsonAsync(await admin.GetAsync($"/api/v1/admin/storage-migrations/{reverseJobId}"));
        Assert.Equal("Superseded", reverse.GetProperty("state").GetString());
        Assert.Equal(1, reverse.GetProperty("sourceDeletedFiles").GetInt64()); // after-cutover

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var local = scope.ServiceProvider.GetRequiredService<IAttachmentStorageProviderRegistry>().Resolve("Local");
            foreach (var name in new[] { "live", "deleted", "after-cutover" })
                Assert.Null(await local.OpenReadAsync(keys[name], Ct));
            foreach (var name in new[] { "at-source", "corrupt" })
            {
                await using var kept = await local.OpenReadAsync(keys[name], Ct);
                Assert.NotNull(kept);
            }
            var data = scope.ServiceProvider.GetRequiredService<ChatXDbContext>();
            var kept2 = await data.AttachmentStorageMigrationFiles.AsNoTracking().Where(f => f.JobId == jobId && f.State == "SourceKept")
                .ToDictionaryAsync(f => f.AttachmentId, f => f.LastError, Ct);
            Assert.Equal("in_use_at_source", kept2[ids["at-source"]]);
            Assert.Equal("active_copy_mismatch", kept2[ids["corrupt"]]);
            var audit = await data.AuditEntries.AsNoTracking().Where(a => a.TargetId == jobId.ToString("D")).Select(a => a.Action).ToListAsync(Ct);
            Assert.Contains("admin.storage_migration.source_cleanup_started", audit);
            Assert.Contains("admin.storage_migration.source_cleanup_completed", audit);
        }
        foreach (var name in new[] { "live", "at-source", "after-cutover" })
        {
            var download = await ben.GetAsync($"/api/v1/attachments/{ids[name]}/content");
            AssertStatus(HttpStatusCode.OK, download);
            Assert.Equal(contents[name], await download.Content.ReadAsByteArrayAsync(Ct));
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Files_are_uploaded_sent_with_a_message_and_downloaded_only_by_participants(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        await BecomeContactsAsync(ana, anaId, carl, carlId);
        var direct = await DirectAsync(ana, benId);

        var png = TestFiles.Png(4096);
        var upload = await ana.UploadAsync($"/api/v1/conversations/{direct}/attachments", "../../holiday photo.PNG", png, "image/png");
        AssertStatus(HttpStatusCode.Created, upload, await upload.Content.ReadAsStringAsync(Ct));
        var uploaded = await JsonAsync(upload);
        var attachmentId = uploaded.GetProperty("id").GetGuid();
        Assert.Equal(("holiday photo.PNG", "image/png", "image", 4096L, "ready"), (
            uploaded.GetProperty("fileName").GetString(), uploaded.GetProperty("contentType").GetString(), uploaded.GetProperty("kind").GetString(),
            uploaded.GetProperty("size").GetInt64(), uploaded.GetProperty("status").GetString()));

        // Unsent: only the uploader may see it.
        AssertStatus(HttpStatusCode.OK, await ana.GetAsync($"/api/v1/attachments/{attachmentId}/content"));
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await ben.GetAsync($"/api/v1/attachments/{attachmentId}/content")));

        // A message with only an attachment.
        var send = await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "m1", body = "", attachmentIds = new[] { attachmentId } });
        AssertStatus(HttpStatusCode.Created, send, await send.Content.ReadAsStringAsync(Ct));
        var message = await JsonAsync(send);
        Assert.Equal(attachmentId, message.GetProperty("attachments")[0].GetProperty("id").GetGuid());

        // Retrying the same send is idempotent; reusing the file elsewhere is refused.
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "m1", body = "", attachmentIds = new[] { attachmentId } }));
        Assert.Equal("validation_failed", await ErrorCodeAsync(await ana.PostAsync($"/api/v1/conversations/{direct}/messages",
            new { clientMessageId = "m2", body = "again", attachmentIds = new[] { attachmentId } })));

        // Ben sees it in history and downloads the exact bytes; images are inline and sandboxed.
        var history = (await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{direct}/history"))).GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("kind").GetString() == "message");
        Assert.Equal("holiday photo.PNG", history.GetProperty("attachments")[0].GetProperty("fileName").GetString());
        var download = await ben.GetAsync($"/api/v1/attachments/{attachmentId}/content");
        AssertStatus(HttpStatusCode.OK, download);
        Assert.Equal(png, await download.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("image/png", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("inline", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Contains("sandbox", download.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("attachment", (await ben.GetAsync($"/api/v1/attachments/{attachmentId}/content?download=true")).Content.Headers.ContentDisposition!.DispositionType);

        // Conditional requests revalidate after authorization.
        using (var conditional = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/attachments/{attachmentId}/content"))
        {
            conditional.Headers.IfNoneMatch.Add(download.Headers.ETag!);
            AssertStatus(HttpStatusCode.NotModified, await ben.Client.SendAsync(conditional, Ct));
        }

        // Outsiders and anonymous callers get nothing, not even metadata.
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await carl.GetAsync($"/api/v1/attachments/{attachmentId}/content")));
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await carl.GetAsync($"/api/v1/attachments/{attachmentId}")));
        using (var conditional = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/attachments/{attachmentId}/content"))
        {
            conditional.Headers.IfNoneMatch.Add(download.Headers.ETag!);
            AssertStatus(HttpStatusCode.NotFound, await carl.Client.SendAsync(conditional, Ct));
        }

        using var anonymous = api.CreateHttpsClient();
        AssertStatus(HttpStatusCode.Unauthorized, await anonymous.GetAsync(new Uri($"/api/v1/attachments/{attachmentId}/content", UriKind.Relative), Ct));

        // Carl cannot upload into a conversation he is not part of, nor attach Ana's file.
        Assert.Equal("conversation_not_found", await ErrorCodeAsync(await carl.UploadAsync($"/api/v1/conversations/{direct}/attachments", "x.png", png)));

        // Metadata persisted with the generated key, never the user's name.
        await using var scope = api.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Attachments.AsNoTracking().SingleAsync(a => a.Id == attachmentId, Ct);
        Assert.Equal((anaId, direct, AttachmentStatus.Ready, message.GetProperty("id").GetGuid()), (stored.OwnerUserId, stored.ConversationId, stored.Status, stored.MessageEntryId!.Value));
        Assert.Equal("Local", stored.StorageProvider);
        Assert.Matches("^[0-9]{4}/[0-9]{2}/[0-9a-f]{32}$", stored.StorageKey);
        Assert.Equal(64, stored.Sha256.Length);
        Assert.True(File.Exists(Path.Combine(api.StorageRoot, stored.StorageKey.Replace('/', Path.DirectorySeparatorChar))));
    }

    [Fact]
    public async Task Invalid_types_and_content_are_rejected()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);
        var path = $"/api/v1/conversations/{direct}/attachments";

        async Task<string?> FieldError(HttpResponseMessage response)
        {
            AssertStatus(HttpStatusCode.BadRequest, response, await response.Content.ReadAsStringAsync(Ct));
            return (await JsonAsync(response)).GetProperty("errors").GetProperty("file")[0].GetString();
        }

        Assert.Equal("attachment_type_not_allowed", await FieldError(await ana.UploadAsync(path, "setup.exe", [0x4D, 0x5A, 0x90, 0x00])));
        Assert.Equal("attachment_type_not_allowed", await FieldError(await ana.UploadAsync(path, "drawing.svg", TestFiles.Text("<svg onload=alert(1)/>"), "image/svg+xml")));
        Assert.Equal("attachment_type_not_allowed", await FieldError(await ana.UploadAsync(path, "page.html", TestFiles.Text("<script></script>"), "text/html")));
        Assert.Equal("attachment_type_not_allowed", await FieldError(await ana.UploadAsync(path, "no-extension", TestFiles.Png())));
        Assert.Equal("attachment_signature_mismatch", await FieldError(await ana.UploadAsync(path, "photo.png", TestFiles.Pdf(), "image/png")));
        Assert.Equal("attachment_signature_mismatch", await FieldError(await ana.UploadAsync(path, "report.docx", TestFiles.Zip())));
        Assert.Equal("attachment_signature_mismatch", await FieldError(await ana.UploadAsync(path, "notes.txt", [0x00, 0x01, 0x02, 0xFF], "text/plain")));
        Assert.Equal("attachment_type_mismatch", await FieldError(await ana.UploadAsync(path, "photo.png", TestFiles.Png(), "text/html")));
        Assert.Equal("attachment_empty", await FieldError(await ana.UploadAsync(path, "empty.pdf", [])));

        // The allowed types with genuine content are accepted, with the detected type.
        foreach (var (name, bytes, type) in new[]
        {
            ("paper.pdf", TestFiles.Pdf(), "application/pdf"),
            ("report.docx", TestFiles.OfficePackage("word/document.xml"), "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            ("sheet.xlsx", TestFiles.OfficePackage("xl/workbook.xml"), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            ("bundle.zip", TestFiles.Zip(), "application/zip"),
            ("data.csv", TestFiles.Text("a;b\n1;2\n"), "text/csv"),
            ("readme.txt", TestFiles.Text("Hola, ¿qué tal?\n"), "text/plain"),
        })
        {
            var ok = await ana.UploadAsync(path, name, bytes);
            AssertStatus(HttpStatusCode.Created, ok, await ok.Content.ReadAsStringAsync(Ct));
            Assert.Equal(type, (await JsonAsync(ok)).GetProperty("contentType").GetString());
        }

        // Not multipart, or no file part.
        var json = await ana.PostAsync(path, new { file = "x" });
        Assert.Equal("multipart_required", (await JsonAsync(json)).GetProperty("errors").GetProperty("file")[0].GetString());
    }

    [Fact]
    public async Task Size_count_and_quota_limits_are_enforced()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new()
        {
            ["Attachments:MaxFileSize"] = "4096",
            ["Attachments:UserQuota"] = "10000",
            ["Attachments:MaxPerMessage"] = "2",
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);
        var path = $"/api/v1/conversations/{direct}/attachments";

        var tooLarge = await ana.UploadAsync(path, "big.png", TestFiles.Png(5000));
        AssertStatus(HttpStatusCode.RequestEntityTooLarge, tooLarge);
        Assert.Equal("attachment_too_large", await ErrorCodeAsync(tooLarge));

        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var ok = await ana.UploadAsync(path, $"p{i}.png", TestFiles.Png(3000));
            AssertStatus(HttpStatusCode.Created, ok);
            ids.Add((await JsonAsync(ok)).GetProperty("id").GetGuid());
        }

        var quota = await ana.UploadAsync(path, "p4.png", TestFiles.Png(3000));
        AssertStatus(HttpStatusCode.RequestEntityTooLarge, quota);
        Assert.Equal("attachment_quota_exceeded", await ErrorCodeAsync(quota));

        // Too many for one message.
        var many = await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "m", body = "x", attachmentIds = ids });
        Assert.Equal("too_many_attachments", (await JsonAsync(many)).GetProperty("errors").GetProperty("attachmentIds")[0].GetString());

        // Removing an unsent upload frees the quota (and the stored file).
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/attachments/{ids[2]}"));
        AssertStatus(HttpStatusCode.Created, await ana.UploadAsync(path, "p5.png", TestFiles.Png(3000)));

        var limits = await JsonAsync(await ana.GetAsync("/api/v1/attachments/limits"));
        Assert.Equal((4096L, 2, 10000L, false), (limits.GetProperty("maxFileSize").GetInt64(), limits.GetProperty("maxPerMessage").GetInt32(),
            limits.GetProperty("userQuota").GetInt64(), limits.GetProperty("scanningEnabled").GetBoolean()));
        Assert.Contains("pdf", limits.GetProperty("allowedExtensions").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Deleting_a_message_removes_its_files_and_leavers_lose_access()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new() { ["Retention:DeletedMessageDays"] = "0" }); // no restore window (Phase 78)
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        await BecomeContactsAsync(ana, anaId, carl, carlId);
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Trip", userIds = new[] { benId, carlId } })))
            .GetProperty("id").GetGuid();

        var first = await UploadReadyAsync(ana, group, "plan.pdf", TestFiles.Pdf());
        var second = await UploadReadyAsync(ana, group, "map.png", TestFiles.Png());
        var m1 = (await JsonAsync(await ana.PostAsync($"/api/v1/conversations/{group}/messages", new { clientMessageId = "a", body = "Plan", attachmentIds = new[] { first } })))
            .GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{group}/messages", new { clientMessageId = "b", body = "Map", attachmentIds = new[] { second } }));
        AssertStatus(HttpStatusCode.OK, await carl.GetAsync($"/api/v1/attachments/{second}/content"));

        // Sent files cannot be removed on their own.
        Assert.Equal("attachment_in_use", await ErrorCodeAsync(await ana.SendAsync(HttpMethod.Delete, $"/api/v1/attachments/{first}")));

        // Deleting the message deletes its file: metadata says deleted and the stored bytes are gone.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{group}/messages/{m1}"));
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await ben.GetAsync($"/api/v1/attachments/{first}/content")));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Attachments.AsNoTracking().SingleAsync(a => a.Id == first, Ct);
            Assert.Equal((AttachmentStatus.Deleted, true), (row.Status, row.ContentRemoved));
            Assert.False(File.Exists(Path.Combine(api.StorageRoot, row.StorageKey.Replace('/', Path.DirectorySeparatorChar))));
        }

        var tombstone = (await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{group}/history"))).GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == m1);
        Assert.Equal(JsonValueKind.Null, tombstone.GetProperty("attachments").ValueKind);

        // Carl leaves: his access to the group's files ends at once.
        AssertStatus(HttpStatusCode.NoContent, await carl.PostAsync($"/api/v1/conversations/{group}/leave"));
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await carl.GetAsync($"/api/v1/attachments/{second}/content")));
        AssertStatus(HttpStatusCode.OK, await ben.GetAsync($"/api/v1/attachments/{second}/content"));
    }

    [Fact]
    public async Task Cleanup_removes_abandoned_uploads_and_is_idempotent()
    {
        var clock = new AdjustableTime();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new() { ["Attachments:CleanupInterval"] = "01:00:00" }, services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);
        var abandoned = await UploadReadyAsync(ana, direct, "draft.pdf", TestFiles.Pdf());
        var sent = await UploadReadyAsync(ana, direct, "final.pdf", TestFiles.Pdf());
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "f", body = "Final", attachmentIds = new[] { sent } }));

        // A day later the unsent upload goes; the sent one stays.
        clock.Offset = TimeSpan.FromHours(25);
        await using var scope = api.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<AttachmentService>();
        var result = await service.CleanUpAsync(100, Ct);
        Assert.Equal((1, 1), (result.Abandoned, result.ContentRemoved));
        Assert.Equal(new AttachmentService.CleanupResult(0, 0, 0), await service.CleanUpAsync(100, Ct));

        var rows = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Attachments.AsNoTracking().ToDictionaryAsync(a => a.Id, Ct);
        Assert.Equal((AttachmentStatus.Deleted, true), (rows[abandoned].Status, rows[abandoned].ContentRemoved));
        Assert.Equal(AttachmentStatus.Ready, rows[sent].Status);
        Assert.Single(Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Quarantined_files_stay_unavailable_until_a_clean_scan()
    {
        var scanner = new FakeScanner { Verdict = ScanVerdict.Unavailable };
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new() { ["Attachments:CleanupInterval"] = "01:00:00" }, services =>
        {
            services.RemoveAll<IMalwareScanner>();
            services.AddSingleton<IMalwareScanner>(scanner);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);

        var upload = await ana.UploadAsync($"/api/v1/conversations/{direct}/attachments", "scan-me.pdf", TestFiles.Pdf());
        AssertStatus(HttpStatusCode.Created, upload);
        var id = (await JsonAsync(upload)).GetProperty("id").GetGuid();
        Assert.Equal("quarantined", (await JsonAsync(upload)).GetProperty("status").GetString());
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await ana.GetAsync($"/api/v1/attachments/{id}/content")));
        var early = await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "q", body = "x", attachmentIds = new[] { id } });
        Assert.Equal("attachment_not_ready", (await JsonAsync(early)).GetProperty("errors").GetProperty("attachmentIds")[0].GetString());

        // The scanner comes back with a clean verdict: the cleanup job releases the file.
        scanner.Verdict = ScanVerdict.Clean;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            Assert.Equal(1, (await scope.ServiceProvider.GetRequiredService<AttachmentService>().CleanUpAsync(100, Ct)).Rescanned);
        }

        Assert.Equal("ready", (await JsonAsync(await ana.GetAsync($"/api/v1/attachments/{id}"))).GetProperty("status").GetString());
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "q2", body = "x", attachmentIds = new[] { id } }));

        // An infected file is rejected and nothing is kept.
        scanner.Verdict = ScanVerdict.Infected;
        var infected = await ana.UploadAsync($"/api/v1/conversations/{direct}/attachments", "eicar.txt", TestFiles.Text("X5O!P%@AP[4\\PZX54(P^)7CC)7}$EICAR"));
        Assert.Equal("attachment_infected", (await JsonAsync(infected)).GetProperty("errors").GetProperty("file")[0].GetString());
        Assert.Single(Directory.GetFiles(api.StorageRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task S3_compatible_storage_stores_serves_and_deletes_objects()
    {
        await using var s3 = await FakeS3.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new(FakeS3.Settings("chatx")), services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(s3.CreateHandler));
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);

        var png = TestFiles.Png(10000);
        var id = await UploadReadyAsync(ana, direct, "photo.png", png);
        var (key, stored) = Assert.Single(s3.Objects);
        Assert.StartsWith("chatx/", key, StringComparison.Ordinal);
        Assert.Equal(png, stored.Data);
        Assert.Equal("image/png", stored.ContentType);
        Assert.False(Directory.Exists(api.StorageRoot));

        var m = (await JsonAsync(await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "s", body = "S3", attachmentIds = new[] { id } })))
            .GetProperty("id").GetGuid();
        var download = await ben.GetAsync($"/api/v1/attachments/{id}/content");
        AssertStatus(HttpStatusCode.OK, download);
        Assert.Equal(png, await download.Content.ReadAsByteArrayAsync(Ct));

        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{direct}/messages/{m}"));
        Assert.Single(s3.Objects); // kept for the restore window (Phase 78)
        Assert.Equal("attachment_not_found", await ErrorCodeAsync(await ben.GetAsync($"/api/v1/attachments/{id}/content")));
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/conversations/{direct}/deleted-messages/{m}"));
        Assert.Empty(s3.Objects);
        Assert.Contains(s3.Requests, r => r.StartsWith("DELETE /chatx-attachments/chatx/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task S3_failures_never_leave_an_available_attachment()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new(FakeS3.Settings()), services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new FailingHandler()));
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);

        var upload = await ana.UploadAsync($"/api/v1/conversations/{direct}/attachments", "photo.png", TestFiles.Png());
        AssertStatus(HttpStatusCode.ServiceUnavailable, upload);
        Assert.Equal("attachment_storage_unavailable", await ErrorCodeAsync(upload));

        await using var scope = api.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<ChatXDbContext>().Attachments.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(AttachmentStatus.Deleted, row.Status);
    }

    // ---- helpers -------------------------------------------------------------------------------

    [Fact]
    public async Task Audio_and_video_play_inline_and_seek_with_byte_ranges()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        await AssertMediaRangesAsync(api, null);
    }

    [Fact]
    public async Task S3_storage_reads_only_the_requested_range()
    {
        await using var s3 = await FakeS3.StartAsync();
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, new(FakeS3.Settings("chatx")), services =>
            services.AddHttpClient(S3AttachmentStorage.HttpClientName).ConfigurePrimaryHttpMessageHandler(s3.CreateHandler));
        await AssertMediaRangesAsync(api, s3);
    }

    [Fact]
    public async Task A_recorded_voice_note_is_sent_as_audio_and_listed_as_media()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db);
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);

        // What Chromium's recorder writes: WebM (EBML) with Opus audio, declared as audio/webm.
        byte[] recording = [0x1A, 0x45, 0xDF, 0xA3, .. Enumerable.Repeat((byte)0x42, 2000)];
        var upload = await ana.UploadAsync($"/api/v1/conversations/{direct}/attachments", "voice-note-20261209-103012.weba", recording, "audio/webm");
        AssertStatus(HttpStatusCode.Created, upload, await upload.Content.ReadAsStringAsync(Ct));
        var id = (await JsonAsync(upload)).GetProperty("id").GetGuid();
        var sent = await JsonAsync(await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "voice", body = "", attachmentIds = new[] { id } }));
        var file = sent.GetProperty("attachments").EnumerateArray().Single();
        Assert.Equal(("audio", "audio/webm"), (file.GetProperty("kind").GetString(), file.GetProperty("contentType").GetString()));

        // It plays inline with seeking, and the gallery lists it under media.
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/attachments/{id}/content");
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1990, null);
        using var tail = await ben.Client.SendAsync(request, Ct);
        AssertStatus(HttpStatusCode.PartialContent, tail);
        Assert.Equal(("inline", 14L), (tail.Content.Headers.ContentDisposition!.DispositionType, tail.Content.Headers.ContentLength!.Value));
        var media = await JsonAsync(await ben.GetAsync($"/api/v1/conversations/{direct}/files?kind=media"));
        Assert.Equal(id, media.GetProperty("items").EnumerateArray().Single().GetProperty("file").GetProperty("id").GetGuid());

        // A file named as a voice note must still be WebM.
        var fake = await ana.UploadAsync($"/api/v1/conversations/{direct}/attachments", "voice-note.weba", TestFiles.Pdf(), "audio/webm");
        Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);
        Assert.Contains("attachment_signature_mismatch", await fake.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private static async Task AssertMediaRangesAsync(ChatXApiFactory api, FakeS3? s3)
    {
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        var direct = await DirectAsync(ana, benId);

        var video = TestFiles.Mp4(5000);
        var id = await UploadReadyAsync(ana, direct, "clip.mp4", video);
        var sent = await JsonAsync(await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "v", body = "Clip", attachmentIds = new[] { id } }));
        var file = sent.GetProperty("attachments").EnumerateArray().Single();
        Assert.Equal(("video", "video/mp4"), (file.GetProperty("kind").GetString(), file.GetProperty("contentType").GetString()));

        // The whole file: inline, and ranges are offered.
        var url = $"/api/v1/attachments/{id}/content";
        using var whole = await ben.Client.GetAsync(url, Ct);
        AssertStatus(HttpStatusCode.OK, whole);
        Assert.Equal("bytes", whole.Headers.AcceptRanges.Single());
        Assert.Equal("inline", whole.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal(video, await whole.Content.ReadAsByteArrayAsync(Ct));
        var etag = whole.Headers.ETag!.Tag;

        async Task<HttpResponseMessage> RangeAsync(string range, string? ifRange = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Range", range);
            if (ifRange is not null)
            {
                request.Headers.TryAddWithoutValidation("If-Range", ifRange);
            }

            return await ben.Client.SendAsync(request, Ct);
        }

        // A middle part, the open end and the last bytes.
        using (var part = await RangeAsync("bytes=1000-1999"))
        {
            AssertStatus(HttpStatusCode.PartialContent, part);
            Assert.Equal("bytes 1000-1999/5000", part.Content.Headers.ContentRange!.ToString());
            Assert.Equal(1000, part.Content.Headers.ContentLength);
            Assert.Equal(video[1000..2000], await part.Content.ReadAsByteArrayAsync(Ct));
        }

        using (var tail = await RangeAsync("bytes=4990-"))
        {
            Assert.Equal(video[4990..], await tail.Content.ReadAsByteArrayAsync(Ct));
        }

        using (var suffix = await RangeAsync("bytes=-10", etag))
        {
            AssertStatus(HttpStatusCode.PartialContent, suffix);
            Assert.Equal(video[^10..], await suffix.Content.ReadAsByteArrayAsync(Ct));
        }

        // Past the end: 416 with the size. A changed file (another ETag): the whole file again.
        using (var past = await RangeAsync("bytes=5000-"))
        {
            AssertStatus(HttpStatusCode.RequestedRangeNotSatisfiable, past);
            Assert.Equal("bytes */5000", past.Content.Headers.ContentRange!.ToString());
        }

        using (var changed = await RangeAsync("bytes=0-9", "\"other\""))
        {
            AssertStatus(HttpStatusCode.OK, changed);
            Assert.Equal(video, await changed.Content.ReadAsByteArrayAsync(Ct));
        }

        // Other people still get nothing.
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _3 = carl;
        using (var outsider = await carl.Client.GetAsync(url, Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        }

        if (s3 is not null)
        {
            Assert.Contains("RANGE bytes=1000-1999", s3.Requests);
            Assert.Contains("RANGE bytes=4990-4999", s3.Requests);
        }
    }

    private static async Task<Guid> DirectAsync(ApiSession session, Guid otherId) =>
        (await JsonAsync(await session.PostAsync("/api/v1/conversations/direct", new { userId = otherId }))).GetProperty("id").GetGuid();

    private static async Task<Guid> UploadReadyAsync(ApiSession session, Guid conversationId, string name, byte[] content)
    {
        var response = await session.UploadAsync($"/api/v1/conversations/{conversationId}/attachments", name, content);
        AssertStatus(HttpStatusCode.Created, response, await response.Content.ReadAsStringAsync(Ct));
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("Connection refused (test).");
    }
}
