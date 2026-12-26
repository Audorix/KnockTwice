namespace Audorix.KnockTwice.Domain.Recovery;

public enum RecoveryReportKind
{
    DatabaseBackup = 1,
    FilesBackup = 2,

    /// <summary>A backup was restored somewhere else and checked there.</summary>
    RestoreCheck = 3,
}

/// <summary>What an operator's backup job or a restore check reported (Phase 87). Knock Twice makes no backups itself.</summary>
public sealed class RecoveryReport
{
    public const int NoteMaxLength = 500;

    private RecoveryReport(Guid id, RecoveryReportKind kind, bool succeeded, long reportedAtTicks)
    {
        Id = id;
        Kind = kind;
        Succeeded = succeeded;
        ReportedAtTicks = reportedAtTicks;
    }

    public Guid Id { get; private set; }

    public RecoveryReportKind Kind { get; private set; }

    public bool Succeeded { get; private set; }

    public long ReportedAtTicks { get; private set; }

    /// <summary>In the operator's words.</summary>
    public string? Note { get; private set; }

    /// <summary>The result of a restore check, as JSON.</summary>
    public string? Details { get; private set; }

    /// <summary>
    /// When administrators were warned. It is kept on the last good backup (or the first report when there
    /// is none), so there is one warning until the next good backup. Changed only in the database.
    /// </summary>
    public long? WarnedAtTicks { get; private set; }

    public static RecoveryReport Create(Guid id, RecoveryReportKind kind, bool succeeded, DateTimeOffset nowUtc, string? note = null, string? details = null)
    {
        var text = note is null ? string.Empty : string.Concat(note.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        return new RecoveryReport(id, kind, succeeded, nowUtc.UtcTicks)
        {
            Note = text.Length == 0 ? null : text.Length > NoteMaxLength ? text[..NoteMaxLength] : text,
            Details = details,
        };
    }
}
