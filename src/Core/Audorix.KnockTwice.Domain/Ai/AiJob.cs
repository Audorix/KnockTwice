namespace Audorix.KnockTwice.Domain.Ai;

public enum AiJobState
{
    Waiting = 1,
    Running = 2,
    Done = 3,
    Failed = 4,
    Cancelled = 5,
}

public enum AiJobKind
{
    /// <summary>An owner tries speech-to-text with a short recording in the settings.</summary>
    SpeechTrial = 1,

    /// <summary>A voice note of a conversation, for everybody who can read the message (Phase 92).</summary>
    VoiceNote = 2,
}

/// <summary>
/// Work for an AI provider that nobody waits for with an open request (Phase 91, ADR-055). The
/// worker writes its progress with conditional updates, so this class only knows how a job starts.
/// </summary>
public sealed class AiJob
{
    private AiJob(Guid id, Guid organizationId, Guid userId, AiCapability capability, AiJobKind kind)
    {
        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        Capability = capability;
        Kind = kind;
    }

    public Guid Id { get; private set; }

    /// <summary>Whose provider and limit are used.</summary>
    public Guid OrganizationId { get; private set; }

    /// <summary>Who asked for it.</summary>
    public Guid UserId { get; private set; }

    public AiCapability Capability { get; private set; }

    public AiJobKind Kind { get; private set; }

    /// <summary>The sent file it is about; null for a try-out, which has a recording of its own.</summary>
    public Guid? AttachmentId { get; private set; }

    public AiJobState State { get; private set; } = AiJobState.Waiting;

    public string ContentType { get; private set; } = string.Empty;

    /// <summary>Length of the audio, measured by the server or estimated from its size.</summary>
    public int AudioSeconds { get; private set; }

    /// <summary>How often a worker has taken it.</summary>
    public int Attempts { get; private set; }

    /// <summary>When a worker may take it: the next attempt, or the end of the current worker's lease.</summary>
    public long AvailableTicks { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public long RequestedTicks { get; private set; }

    /// <summary>0 while it is waiting or running.</summary>
    public long FinishedTicks { get; private set; }

    /// <summary>Why the last attempt failed, or why it was stopped.</summary>
    public string? ErrorCode { get; private set; }

    public string? Result { get; private set; }

    public bool IsUnfinished => State is AiJobState.Waiting or AiJobState.Running;

    public static AiJob SpeechTrial(Guid id, Guid organizationId, Guid userId, string contentType, int audioSeconds, DateTimeOffset nowUtc) =>
        new(id, organizationId, userId, AiCapability.Speech, AiJobKind.SpeechTrial)
        {
            ContentType = contentType,
            AudioSeconds = audioSeconds,
            AvailableTicks = nowUtc.UtcTicks,
            RequestedTicks = nowUtc.UtcTicks,
        };

    public static AiJob VoiceNote(Guid id, Guid organizationId, Guid userId, Guid attachmentId, string contentType, int audioSeconds, DateTimeOffset nowUtc) =>
        new(id, organizationId, userId, AiCapability.Speech, AiJobKind.VoiceNote)
        {
            AttachmentId = attachmentId,
            ContentType = contentType,
            AudioSeconds = audioSeconds,
            AvailableTicks = nowUtc.UtcTicks,
            RequestedTicks = nowUtc.UtcTicks,
        };
}

/// <summary>A recording that belongs to a job only. It is erased as soon as the job has succeeded or was cancelled.</summary>
public sealed class AiJobAudio
{
    private AiJobAudio(Guid jobId, byte[] content)
    {
        JobId = jobId;
        Content = content;
    }

    public Guid JobId { get; private set; }

    public byte[] Content { get; private set; }

    public static AiJobAudio Of(Guid jobId, byte[] content) => new(jobId, content);
}
