using System.Globalization;

namespace Audorix.KnockTwice.Domain.Conversations;

/// <summary>
/// What is needed to restore a deleted message (Phase 78, ADR-042). The message itself becomes a
/// tombstone without text at once, so nothing that reads history can show it; the text waits here
/// for the restore window, readable only by the person who deleted it. The row goes when the
/// message is restored, erased for good, or the window ends.
/// </summary>
public sealed class DeletedMessage
{
    private DeletedMessage(Guid entryId, Guid conversationId, Guid deletedByUserId, long deletedTicks, string body, string mentions)
    {
        EntryId = entryId;
        ConversationId = conversationId;
        DeletedByUserId = deletedByUserId;
        DeletedTicks = deletedTicks;
        Body = body;
        Mentions = mentions;
    }

    public Guid EntryId { get; private set; }

    public Guid ConversationId { get; private set; }

    public Guid DeletedByUserId { get; private set; }

    /// <summary>When it was deleted (UTC ticks, comparable on every database).</summary>
    public long DeletedTicks { get; private set; }

    public string Body { get; private set; }

    /// <summary>Who the message mentioned: <c>user id:kind</c>, separated by commas.</summary>
    public string Mentions { get; private set; }

    /// <summary>For a translated support reply (Phase 90): what the agent wrote, and the language it was sent in.</summary>
    public string? OriginalBody { get; private set; }

    public string? TranslatedTo { get; private set; }

    /// <summary>The documents the message linked to (Phase 81).</summary>
    public string? DocumentsJson { get; private set; }

    public IReadOnlyList<LinkedDocument> Documents => LinkedDocument.Read(DocumentsJson);

    public DateTimeOffset DeletedAtUtc => new(DeletedTicks, TimeSpan.Zero);

    /// <summary>Call it before <see cref="ConversationEvent.Delete"/> removes the text.</summary>
    public static DeletedMessage Keep(ConversationEvent message, Guid deletedByUserId, IEnumerable<MessageMention> mentions, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new(message.Id, message.ConversationId, deletedByUserId, nowUtc.UtcTicks, message.Body ?? string.Empty,
            string.Join(',', mentions.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.UserId:N}:{(int)m.Kind}"))))
        {
            DocumentsJson = message.DocumentsJson,
            OriginalBody = message.OriginalBody,
            TranslatedTo = message.TranslatedTo,
        };
    }

    public IReadOnlyList<(Guid UserId, MentionKind Kind)> ReadMentions() =>
        Mentions.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(m => (Guid.ParseExact(m[..32], "N"), (MentionKind)int.Parse(m[33..], CultureInfo.InvariantCulture)))
            .ToList();
}
