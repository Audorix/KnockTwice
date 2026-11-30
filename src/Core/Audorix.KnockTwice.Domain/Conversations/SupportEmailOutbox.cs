using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Conversations;

/// <summary>
/// Phase 61, email pilot: a team reply waiting to be emailed to the case's reply address. Written
/// with the message in the same save, sent by a background worker, retried with a delay and dropped
/// after the last attempt (the reply stays in the conversation either way).
/// </summary>
public sealed class SupportEmailOutbox
{
    private SupportEmailOutbox(Guid id, Guid conversationId, Guid entryId, DateTimeOffset createdAtUtc)
    {
        Id = id;
        ConversationId = conversationId;
        EntryId = entryId;
        CreatedAtUtc = createdAtUtc;
        DueAtTicks = createdAtUtc.UtcTicks;
    }

    public Guid Id { get; private set; }

    public Guid ConversationId { get; private set; }

    /// <summary>The team's message to send.</summary>
    public Guid EntryId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>When the next attempt is due (UTC ticks, so every database can order and compare it).</summary>
    public long DueAtTicks { get; private set; }

    public int Attempts { get; private set; }

    public static SupportEmailOutbox Create(Guid id, ConversationEvent entry, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new SupportEmailOutbox(Require.Id(id), entry.ConversationId, entry.Id, Require.Utc(nowUtc));
    }

    /// <summary>Counts a failed attempt and waits <paramref name="delay"/> times the attempts before the next.</summary>
    public void Failed(DateTimeOffset nowUtc, TimeSpan delay)
    {
        Attempts++;
        DueAtTicks = (Require.Utc(nowUtc) + (delay * Attempts)).UtcTicks;
    }
}
