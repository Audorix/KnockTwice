using Audorix.KnockTwice.Domain.Recovery;

namespace Audorix.KnockTwice.Application.Recovery;

/// <summary><c>Backup:*</c> settings.</summary>
public sealed class BackupSettings
{
    public const string SectionName = "Backup";

    /// <summary>Administrators are warned when the last good backup is older.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(2);

    public bool IsValid() => MaxAge >= TimeSpan.FromHours(1) && MaxAge <= TimeSpan.FromDays(90);
}

/// <param name="Code">See <see cref="RestoreProblems"/>.</param>
/// <param name="Blocking">False for what is worth a look, but can also be so in a healthy installation.</param>
/// <param name="Examples">Identifiers or technical names, no personal data.</param>
public sealed record RestoreProblem(string Code, bool Blocking, long Count, IReadOnlyList<string> Examples);

public static class RestoreProblems
{
    public const string DatabaseUnreadable = "database_unreadable";
    public const string DatabaseDamaged = "database_damaged";

    /// <summary>The copy needs the <c>migrate</c> command before it can be checked.</summary>
    public const string MigrationsPending = "migrations_pending";

    /// <summary>Constraints or indexes were not restored.</summary>
    public const string SchemaIncomplete = "schema_incomplete";
    public const string BrokenReferences = "broken_references";
    public const string NoAdministrator = "no_administrator";
    public const string AccountsWithoutProfile = "accounts_without_profile";
    public const string WorkspaceAccessWithoutMembership = "workspace_access_without_membership";
    public const string OrganizationsWithoutOwner = "organizations_without_owner";
    public const string SecretsUnreadable = "secrets_unreadable";
    public const string FilesMissing = "files_missing";
    public const string FilesChanged = "files_changed";
    public const string FilesUnavailable = "files_unavailable";
}

/// <summary>What <c>verify-restore</c> found. Written to a file and recorded in the live installation.</summary>
/// <param name="InstallationId">A restored copy has the identifier of the installation it came from.</param>
/// <param name="DataUntilUtc">The newest message: how old the backup really is.</param>
/// <param name="FilesElsewhere">Files on organizations' own drives, which are not in the backup and were not checked.</param>
public sealed record RestoreResult(
    int Format, Guid InstallationId, DateTimeOffset CheckedAtUtc, DateTimeOffset? DataUntilUtc, long Accounts, long Organizations, long Conversations, long Messages,
    long Files, long FileBytes, long FilesElsewhere, IReadOnlyList<RestoreProblem> Problems)
{
    public const int CurrentFormat = 1;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Succeeded => !Problems.Any(p => p.Blocking);
}

/// <summary>Checks the database and files this process is configured with. Only reads.</summary>
public interface IRestoreVerifier
{
    Task<RestoreResult> VerifyAsync(IProgress<long> filesChecked, CancellationToken cancellationToken);
}

public sealed record AdministratorAddress(string Email, string DisplayName, string Language);

public interface IRecoveryStore
{
    void Add(RecoveryReport report);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    Task DeleteBeforeAsync(RecoveryReportKind kind, long ticks, CancellationToken cancellationToken);

    /// <summary>The newest report, or the newest good one. Not tracked.</summary>
    Task<RecoveryReport?> FindLastAsync(RecoveryReportKind kind, bool succeededOnly, CancellationToken cancellationToken);

    Task<RecoveryReport?> FindFirstAsync(RecoveryReportKind kind, CancellationToken cancellationToken);

    Task<IReadOnlyList<RecoveryReport>> ListAsync(int take, CancellationToken cancellationToken);

    /// <summary>True for one caller only, until it is released.</summary>
    Task<bool> ClaimWarningAsync(Guid reportId, long nowTicks, CancellationToken cancellationToken);

    Task ReleaseWarningAsync(Guid reportId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AdministratorAddress>> ListAdministratorsAsync(CancellationToken cancellationToken);
}
