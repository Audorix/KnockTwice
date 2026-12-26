namespace Audorix.KnockTwice.Domain.Organizations;

public enum FileMoveState
{
    Running = 1,
    Done = 2,

    /// <summary>By an owner or administrator. What was moved stays moved.</summary>
    Stopped = 3,

    /// <summary>The storage refused too often, or is full; see <see cref="OrganizationFileMove.ErrorCode"/>.</summary>
    Failed = 4,
}

/// <summary>
/// The latest move of an organization's existing documents to where its new ones go (Phase 84,
/// ADR-048): at most one row per organization. Changed only by conditional updates in the database.
/// </summary>
public sealed class OrganizationFileMove
{
    public const int ErrorCodeMaxLength = 64;

    private OrganizationFileMove(Guid organizationId, Guid startedByUserId)
    {
        OrganizationId = organizationId;
        StartedByUserId = startedByUserId;
    }

    public Guid OrganizationId { get; private set; }

    /// <summary>The company drive documents go to, as attachments name it; null = the installation's storage.</summary>
    public string? Target { get; private set; }

    public Guid StartedByUserId { get; private set; }

    public FileMoveState State { get; private set; } = FileMoveState.Running;

    /// <summary>What there was to move at the start.</summary>
    public long Files { get; private set; }

    public long Bytes { get; private set; }

    public long MovedFiles { get; private set; }

    public long MovedBytes { get; private set; }

    /// <summary>Files left where they are because they are missing, were changed in the drive, or were refused.</summary>
    public int Skipped { get; private set; }

    /// <summary>Refusals in a row.</summary>
    public int Failures { get; private set; }

    public string? ErrorCode { get; private set; }

    public long StartedAtTicks { get; private set; }

    public long? FinishedAtTicks { get; private set; }

    /// <summary>Not worked on before this time: a lease, or a pause after a refusal.</summary>
    public long NotBeforeTicks { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public static OrganizationFileMove Start(Guid organizationId, Guid userId, string? target, long files, long bytes, DateTimeOffset nowUtc) =>
        new(Require.Id(organizationId), Require.Id(userId))
        {
            Target = target,
            Files = files,
            Bytes = bytes,
            StartedAtTicks = nowUtc.UtcTicks,
            NotBeforeTicks = nowUtc.UtcTicks,
        };
}

/// <summary>
/// Stored bytes nothing refers to (any more), to be deleted (Phase 84). Written before a copy is made
/// and when a file changes its place, so that no copy is forgotten after a crash or a refusal.
/// </summary>
public sealed class StoredFileRemoval
{
    private StoredFileRemoval(Guid id, string storageKey, long notBeforeTicks)
    {
        Id = id;
        StorageKey = storageKey;
        NotBeforeTicks = notBeforeTicks;
    }

    public Guid Id { get; private set; }

    public string? StorageProvider { get; private set; }

    public string StorageKey { get; private set; }

    public long NotBeforeTicks { get; private set; }

    public int Attempts { get; private set; }

    public static StoredFileRemoval Plan(Guid id, string? storageProvider, string storageKey, DateTimeOffset notBefore) =>
        new(Require.Id(id), storageKey, notBefore.UtcTicks) { StorageProvider = storageProvider };
}
