namespace Audorix.KnockTwice.Domain.Conversations;

public enum ConversationExportStatus
{
    Pending = 1,
    Running = 2,
    Ready = 3,
    Failed = 4,
}

/// <summary>
/// A copy of part of a conversation for one person to download (Phase 79, ADR-043). It is built in
/// the background and erased when its time is over. Progress is written by the worker with
/// conditional updates, so this class only knows how an export starts.
/// </summary>
public sealed class ConversationExport
{
    public const int TimeZoneMaxLength = 64;

    /// <summary>Unfinished and stored exports one person may have at a time.</summary>
    public const int MaxPerPerson = 10;

    private ConversationExport(Guid id, Guid conversationId, Guid userId, string storageKey, long upToSequence)
    {
        Id = id;
        ConversationId = conversationId;
        UserId = userId;
        StorageKey = storageKey;
        UpToSequence = upToSequence;
    }

    public Guid Id { get; private set; }

    public Guid ConversationId { get; private set; }

    /// <summary>Who asked for it; nobody else can see or download it.</summary>
    public Guid UserId { get; private set; }

    /// <summary>First moment included (UTC ticks); null = from the start.</summary>
    public long? FromTicks { get; private set; }

    /// <summary>First moment no longer included (UTC ticks); null = up to the request.</summary>
    public long? ToTicks { get; private set; }

    /// <summary>The last history position when it was requested; later entries are not included.</summary>
    public long UpToSequence { get; private set; }

    public bool IncludeFiles { get; private set; }

    /// <summary>IANA time zone for the times on the readable page.</summary>
    public string TimeZone { get; private set; } = "UTC";

    /// <summary>Language of the readable page: <c>en</c> or <c>es</c>.</summary>
    public string Language { get; private set; } = "en";

    public ConversationExportStatus Status { get; private set; } = ConversationExportStatus.Pending;

    public string StorageKey { get; private set; }

    /// <summary>Set before the first byte is written, so a crash leaves something to clean up.</summary>
    public string? StorageProvider { get; private set; }

    public long Size { get; private set; }

    public int MessageCount { get; private set; }

    public int FileCount { get; private set; }

    /// <summary>Files left out: over the size limit, or no longer readable.</summary>
    public int SkippedFileCount { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>When a worker may take it: the next try, or the end of the current worker's lease.</summary>
    public long AvailableTicks { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public long RequestedTicks { get; private set; }

    /// <summary>Its time runs from here: the request, then the moment it was ready. 0 = erase now.</summary>
    public long KeptFromTicks { get; private set; }

    public DateTimeOffset RequestedAtUtc => new(RequestedTicks, TimeSpan.Zero);

    public bool IsUnfinished => Status is ConversationExportStatus.Pending or ConversationExportStatus.Running;

    public static ConversationExport Request(
        Guid id, Guid conversationId, Guid userId, string storageKey, long upToSequence, DateTimeOffset? from, DateTimeOffset? to,
        bool includeFiles, string timeZone, string language, DateTimeOffset nowUtc)
    {
        if (from is { } start && to is { } end && start >= end)
        {
            throw new DomainRuleException("export_range_invalid", "The export must end after it starts.");
        }

        return new(id, conversationId, userId, storageKey, upToSequence)
        {
            FromTicks = from?.UtcTicks,
            ToTicks = to?.UtcTicks,
            IncludeFiles = includeFiles,
            TimeZone = timeZone,
            Language = language,
            AvailableTicks = nowUtc.UtcTicks,
            RequestedTicks = nowUtc.UtcTicks,
            KeptFromTicks = nowUtc.UtcTicks,
        };
    }
}
