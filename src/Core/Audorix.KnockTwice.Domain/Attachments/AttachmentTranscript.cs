using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Attachments;

/// <summary>
/// What is said in a voice note (Phase 92), written down by the organization's provider because
/// somebody asked. Everybody who can read the message sees it; it goes with the message.
/// </summary>
public sealed class AttachmentTranscript
{
    private AttachmentTranscript(Guid attachmentId, Guid conversationId, Guid messageId, string text, DateTimeOffset createdAtUtc)
    {
        AttachmentId = attachmentId;
        ConversationId = conversationId;
        MessageId = messageId;
        Text = text;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid AttachmentId { get; private set; }

    public Guid ConversationId { get; private set; }

    public Guid MessageId { get; private set; }

    /// <summary>Empty when nobody speaks.</summary>
    public string Text { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static AttachmentTranscript Of(Guid attachmentId, Guid conversationId, Guid messageId, string text, DateTimeOffset nowUtc) =>
        new(Require.Id(attachmentId), Require.Id(conversationId), Require.Id(messageId), text, Require.Utc(nowUtc));
}
