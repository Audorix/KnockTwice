namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>A saved translation. The message is the only original; this goes when it is edited or deleted (Phase 88).</summary>
public sealed class StoredMessageTranslation
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public Guid ConversationId { get; set; }
    public string TargetLanguage { get; set; } = string.Empty;
    public string SourceSha256 { get; set; } = string.Empty;
    public string TranslatedText { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}
