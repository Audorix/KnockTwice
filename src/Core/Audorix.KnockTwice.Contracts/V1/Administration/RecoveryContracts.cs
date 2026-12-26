namespace Audorix.KnockTwice.Contracts.V1.Administration;

/// <summary>Reported backups and restore checks (Phase 87).</summary>
public sealed record RecoveryResponse(
    double MaxAgeHours, BackupStatusResponse Database, BackupStatusResponse Files, RestoreCheckResponse? LastRestoreCheck, IReadOnlyList<RecoveryReportResponse> Recent);

/// <param name="State"><c>unknown</c> (never reported), <c>good</c>, <c>overdue</c> or <c>failed</c>.</param>
public sealed record BackupStatusResponse(string State, DateTimeOffset? LastReportAtUtc, DateTimeOffset? LastGoodAtUtc, string? Note);

/// <param name="DataUntilUtc">The newest message in the restored copy.</param>
/// <param name="FilesElsewhere">Files on organizations' own drives, which were not checked.</param>
public sealed record RestoreCheckResponse(
    bool Succeeded, DateTimeOffset ReportedAtUtc, DateTimeOffset CheckedAtUtc, DateTimeOffset? DataUntilUtc, long Messages, long Files, long FileBytes, long FilesElsewhere,
    IReadOnlyList<RestoreProblemResponse> Problems);

public sealed record RestoreProblemResponse(string Code, bool Blocking, long Count);

/// <param name="Kind"><c>database</c>, <c>files</c> or <c>restore</c>.</param>
public sealed record RecoveryReportResponse(string Kind, bool Succeeded, DateTimeOffset ReportedAtUtc, string? Note);
