using System.Text.Json;
using Audorix.KnockTwice.Application.Recovery;
using Audorix.KnockTwice.Contracts.V1.Administration;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Recovery;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary>Phase 87: backup status for administrators. Reports come from operator commands only.</summary>
internal static class RecoveryEndpoints
{
    public static RouteGroupBuilder MapRecoveryEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/admin/recovery", async (RecoveryService service, IOptions<BackupSettings> settings, CancellationToken ct) =>
        {
            var status = await service.GetAsync(ct);
            return TypedResults.Ok(new RecoveryResponse(settings.Value.MaxAge.TotalHours, ToResponse(status.Database), ToResponse(status.Files), ToRestore(status.LastRestoreCheck),
                status.Recent.Select(r => new RecoveryReportResponse(
                    r.Kind switch { RecoveryReportKind.DatabaseBackup => "database", RecoveryReportKind.FilesBackup => "files", _ => "restore" }, r.Succeeded, Time(r.ReportedAtTicks), r.Note)).ToList()));
        }).RequireAuthorization(Permissions.InstallationRead).WithTags("Administration")
            .WithSummary("When backups were last reported, and the result of the last restore check.");
        return v1;
    }

    private static BackupStatusResponse ToResponse(BackupStatus s) => new(
        s.State switch { BackupState.Good => "good", BackupState.Overdue => "overdue", BackupState.Failed => "failed", _ => "unknown" },
        s.Last is { } last ? Time(last.ReportedAtTicks) : null, s.LastGood is { } good ? Time(good.ReportedAtTicks) : null, s.Last?.Note);

    private static RestoreCheckResponse? ToRestore(RecoveryReport? report) =>
        report?.Details is { } details && JsonSerializer.Deserialize<RestoreResult>(details, RecoveryService.Json) is { } r
            ? new RestoreCheckResponse(report.Succeeded, Time(report.ReportedAtTicks), r.CheckedAtUtc, r.DataUntilUtc, r.Messages, r.Files, r.FileBytes, r.FilesElsewhere,
                r.Problems.Select(p => new RestoreProblemResponse(p.Code, p.Blocking, p.Count)).ToList())
            : null;

    private static DateTimeOffset Time(long ticks) => new(ticks, TimeSpan.Zero);
}
