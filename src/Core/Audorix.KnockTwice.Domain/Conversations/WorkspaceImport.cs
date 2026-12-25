namespace Audorix.KnockTwice.Domain.Conversations;

public enum WorkspaceImportStatus
{
    /// <summary>The dry run: the file is read and reported on, nothing is changed.</summary>
    Checking = 1,

    /// <summary>The report is ready; an owner chooses the channels and starts.</summary>
    Checked = 2,

    Importing = 3,
    Completed = 4,

    /// <summary>Stopped by an error; it can be tried again and continues where it stopped.</summary>
    Failed = 5,
}

/// <summary>
/// An export file of another chat product brought into an organization (Phase 80, ADR-044). Progress
/// is written by the worker with conditional updates; this class covers what owners do.
/// </summary>
public sealed class WorkspaceImport
{
    public const string Slack = "slack";

    private WorkspaceImport(Guid id, Guid organizationId, Guid userId, string fileName, string storageKey, string storageProvider, long size)
    {
        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        FileName = fileName;
        StorageKey = storageKey;
        StorageProvider = storageProvider;
        Size = size;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>The owner who uploaded it, or who started it last: becomes administrator of the new channels.</summary>
    public Guid UserId { get; private set; }

    public string FileName { get; private set; }

    /// <summary>Null once the file was erased.</summary>
    public string? StorageKey { get; private set; }

    public string StorageProvider { get; private set; }

    public long Size { get; private set; }

    public WorkspaceImportStatus Status { get; private set; } = WorkspaceImportStatus.Checking;

    /// <summary>Chosen when the import starts; null while it was only checked.</summary>
    public Guid? WorkspaceId { get; private set; }

    /// <summary>The report of the dry run (JSON).</summary>
    public string? Report { get; private set; }

    /// <summary>The chosen channels: their ids in the source (JSON array).</summary>
    public string? Selection { get; private set; }

    public int DoneMessages { get; private set; }

    public int TotalMessages { get; private set; }

    public string? ErrorCode { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>When a worker may take it: the next try, or the end of the current worker's lease.</summary>
    public long AvailableTicks { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public long CreatedTicks { get; private set; }

    public long? CompletedTicks { get; private set; }

    public bool IsRunning => Status is WorkspaceImportStatus.Checking or WorkspaceImportStatus.Importing;

    public static WorkspaceImport Upload(
        Guid id, Guid organizationId, Guid userId, string fileName, string storageKey, string storageProvider, long size, DateTimeOffset nowUtc) =>
        new(id, organizationId, userId, fileName.Length > 200 ? fileName[..200] : fileName, storageKey, storageProvider, size)
        {
            CreatedTicks = nowUtc.UtcTicks,
            AvailableTicks = nowUtc.UtcTicks,
        };

    public void Start(Guid userId, Guid workspaceId, string selection, int totalMessages, DateTimeOffset nowUtc)
    {
        if (Status != WorkspaceImportStatus.Checked || StorageKey is null)
        {
            throw new DomainRuleException("import_not_ready", "Only a checked import can be started.");
        }

        UserId = userId;
        WorkspaceId = workspaceId;
        Selection = selection;
        TotalMessages = totalMessages;
        Queue(WorkspaceImportStatus.Importing, nowUtc);
    }

    /// <summary>Continues after an error: the same step, from where it stopped.</summary>
    public void Retry(DateTimeOffset nowUtc)
    {
        if (Status != WorkspaceImportStatus.Failed || StorageKey is null)
        {
            throw new DomainRuleException("import_not_ready", "Only a failed import can be tried again.");
        }

        Queue(WorkspaceId is null ? WorkspaceImportStatus.Checking : WorkspaceImportStatus.Importing, nowUtc);
    }

    private void Queue(WorkspaceImportStatus status, DateTimeOffset nowUtc)
    {
        Status = status;
        ErrorCode = null;
        Attempts = 0;
        LeaseToken = null;
        AvailableTicks = nowUtc.UtcTicks;
    }
}

/// <summary>
/// A channel of the source and what became of it here. One row per source channel and organization,
/// for ever: a later import skips it, or continues it when it was not finished.
/// </summary>
public sealed class ImportedChannel
{
    private ImportedChannel(Guid id, Guid organizationId, string sourceKey, Guid conversationId)
    {
        Id = id;
        OrganizationId = organizationId;
        SourceKey = sourceKey;
        ConversationId = conversationId;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>For example <c>slack:C012AB3CD</c>.</summary>
    public string SourceKey { get; private set; }

    public Guid ConversationId { get; private set; }

    /// <summary>The import that wrote it last; null when that import was deleted.</summary>
    public Guid? ImportId { get; private set; }

    /// <summary>The last message written (its time in the source, in microseconds), saved together with that message.</summary>
    public long Position { get; private set; }

    public int Messages { get; private set; }

    public bool Completed { get; private set; }

    public static ImportedChannel Begin(Guid id, Guid organizationId, string sourceKey, Guid conversationId, Guid importId) =>
        new(id, organizationId, sourceKey, conversationId) { ImportId = importId };

    public void ContinueBy(Guid importId) => ImportId = importId;

    public void Advance(long position, int messages)
    {
        Position = position;
        Messages += messages;
    }

    public void Complete() => Completed = true;
}

/// <summary>The stand-in for an author of the source who is not a member of the organization.</summary>
public sealed class ImportedPerson
{
    private ImportedPerson(Guid userId, Guid organizationId, string sourceKey)
    {
        UserId = userId;
        OrganizationId = organizationId;
        SourceKey = sourceKey;
    }

    public Guid UserId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string SourceKey { get; private set; }

    public static ImportedPerson Create(Guid userId, Guid organizationId, string sourceKey) => new(userId, organizationId, sourceKey);
}
