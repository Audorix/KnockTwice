using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Conversations;

/// <summary>
/// Phase 58: a reply the support team keeps for questions that come up often, shared by an
/// organization's support staff. The text may contain placeholders the desk fills in when the reply
/// is inserted: <c>{{customer}}</c>, <c>{{agent}}</c> and <c>{{case}}</c>. Inserting only fills the
/// composer; the agent still reads and sends the message.
/// </summary>
public sealed class SavedReply
{
    public const int TitleMaxLength = 80;
    public const int BodyMaxLength = 4000;
    public const int MaxPerOrganization = 200;

    private SavedReply(Guid id, Guid organizationId, string title, string body, Guid createdByUserId, DateTimeOffset createdAtUtc)
    {
        Id = id;
        OrganizationId = organizationId;
        Title = title;
        Body = body;
        CreatedByUserId = createdByUserId;
        UpdatedByUserId = createdByUserId;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    /// <summary>What agents pick it by, for example "Password reset".</summary>
    public string Title { get; private set; }

    public string Body { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public Guid UpdatedByUserId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static SavedReply Create(Guid id, Guid organizationId, string? title, string? body, Guid userId, DateTimeOffset nowUtc) =>
        new(Require.Id(id), Require.Id(organizationId), RequireTitle(title), RequireBody(body), Require.Id(userId), Require.Utc(nowUtc));

    public void Update(string? title, string? body, Guid userId, DateTimeOffset nowUtc)
    {
        Title = RequireTitle(title);
        Body = RequireBody(body);
        UpdatedByUserId = Require.Id(userId);
        UpdatedAtUtc = Require.Utc(nowUtc);
    }

    private static string RequireTitle(string? title) => Require.Name(title ?? string.Empty, TitleMaxLength, "saved_reply_title");

    private static string RequireBody(string? body)
    {
        var text = (body ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (text.Length == 0)
        {
            throw new DomainRuleException("saved_reply_body_required", "A saved reply needs some text.");
        }

        if (text.Length > BodyMaxLength || text.Any(c => char.IsControl(c) && c is not '\n' and not '\t'))
        {
            throw new DomainRuleException("saved_reply_body_invalid", $"A saved reply may contain at most {BodyMaxLength} characters.");
        }

        return text;
    }
}
