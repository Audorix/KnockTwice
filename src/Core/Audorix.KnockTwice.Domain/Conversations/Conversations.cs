using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Conversations;

/// <summary>Conversation kinds (Architecture §5.3). Website conversations double as the support conversations of Phase 11.</summary>
public enum ConversationType
{
    Direct = 1,
    Group = 2,

    /// <summary>A website visitor and the widget's responders (Phase 10); worked in the support inbox (Phase 11).</summary>
    Website = 3,

    /// <summary>A named conversation inside a workspace (Phase 11): public (browsable) or private.</summary>
    Channel = 4,
}

public enum ChannelVisibility
{
    /// <summary>Any member of the workspace can find and join it.</summary>
    Public = 1,

    /// <summary>Invitation only; invisible to people outside it (except workspace and organization administrators).</summary>
    Private = 2,
}

/// <summary>Support state of a website conversation (Phase 11; Pending added in the 2026-11 redesign).</summary>
public enum SupportStatus
{
    Open = 1,

    /// <summary>Shown as "Resolved".</summary>
    Closed = 2,

    /// <summary>Waiting for the customer; their next message opens it again.</summary>
    Pending = 3,
}

/// <summary>How urgent a support case is (Phase 58). New cases are <see cref="Normal"/>.</summary>
public enum SupportPriority
{
    Low = 1,
    Normal = 2,
    High = 3,
    Urgent = 4,
}

/// <summary>Ownership scope (ADR-021, accepted): personal conversations authorize by participation; organization conversations also need active organization membership.</summary>
public enum ConversationScope
{
    Personal = 1,
    Organization = 2,
}

/// <summary>Per-conversation notification level (Phase 17).</summary>
public enum NotificationLevel
{
    All = 1,
    Mentions = 2,
    Nothing = 3,
}

public enum ParticipantRole
{
    Member = 1,
    Administrator = 2,
    Owner = 3,
}

public enum ParticipantStatus
{
    Active = 1,
    Left = 2,
    Removed = 3,
}

/// <summary>What a history entry records. Phase 6 messages share the same per-conversation sequence.</summary>
public enum ConversationEventKind
{
    Created = 1,
    MemberAdded = 2,
    MemberRemoved = 3,
    MemberLeft = 4,
    Renamed = 5,
    DescriptionChanged = 6,
    RoleChanged = 7,
    Message = 8,

    /// <summary>A support conversation was assigned (subject = assignee) or unassigned (no subject).</summary>
    Assigned = 9,

    /// <summary>A support conversation was closed or reopened (text "closed"/"open").</summary>
    StatusChanged = 10,

    /// <summary>A channel became public or private (text "public"/"private").</summary>
    VisibilityChanged = 11,

    /// <summary>Phase 18: a message was pinned (the entry refers to it like a reply).</summary>
    Pinned = 12,

    /// <summary>A channel was archived or restored (text "archived"/"restored"; redesign 2026-11).</summary>
    Archived = 13,

    /// <summary>Phase 76: a partner room has a new host (the subject).</summary>
    HostChanged = 14,

    /// <summary>Phase 79: someone exported the conversation.</summary>
    Exported = 15,

    /// <summary>Phase 80: the channel was brought in from another product; the text says which.</summary>
    Imported = 16,
}

#pragma warning disable CA1711 // "Permission" is the domain term, as for OrganizationPermission.
public enum ConversationPermission
#pragma warning restore CA1711
{
    ManageSettings = 1,
    ManageMembers = 2,
    ManageRoles = 3,
}

/// <summary>
/// A direct or group conversation. <see cref="LastSequence"/> is the per-conversation sequence
/// (ADR-022, accepted): every history entry takes the next number while the row's concurrency
/// token protects the increment, so numbers are unique, ordered and never derived from MAX + 1.
/// Direct conversations carry a <see cref="DirectKey"/> that is unique per pair and scope.
/// </summary>
public sealed class Conversation
{
    public const int TitleMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    private Conversation(
        Guid id, ConversationType type, ConversationScope scope, Guid? organizationId, string? title, string? directKey, Guid createdByUserId, DateTimeOffset createdAtUtc)
    {
        Id = id;
        Type = type;
        Scope = scope;
        OrganizationId = organizationId;
        Title = title;
        DirectKey = directKey;
        CreatedByUserId = createdByUserId;
        CreatedAtUtc = createdAtUtc;
        LastActivityAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }

    public ConversationType Type { get; private set; }

    public ConversationScope Scope { get; private set; }

    /// <summary>Set exactly when <see cref="Scope"/> is <see cref="ConversationScope.Organization"/>.</summary>
    public Guid? OrganizationId { get; private set; }

    /// <summary>Group name; null for direct conversations (shown as the other person's name).</summary>
    public string? Title { get; private set; }

    public string? Description { get; private set; }

    public string? DirectKey { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset LastActivityAtUtc { get; private set; }

    public long LastSequence { get; private set; }

    /// <summary>Created by the demo data loader; removed with its history when demo data is cleared.</summary>
    public bool IsDemo { get; private set; }

    public void MarkAsDemo() => IsDemo = true;

    /// <summary>
    /// Phase 57: a website conversation an owner or administrator started from the widget settings to
    /// try the widget. Handled like any other case, marked "Test" for staff.
    /// </summary>
    public bool IsTest { get; private set; }

    public void MarkAsTest() => IsTest = Type == ConversationType.Website
        ? true
        : throw new DomainRuleException("conversation_not_website", "Only website conversations can be test conversations.");

    /// <summary>The website widget a <see cref="ConversationType.Website"/> conversation came from.</summary>
    public Guid? WidgetId { get; private set; }

    // ---- Channels (Phase 11) -----------------------------------------------------------------

    public const int ChannelNameMaxLength = 80;

    /// <summary>The workspace a channel belongs to.</summary>
    public Guid? WorkspaceId { get; private set; }

    public ChannelVisibility? Visibility { get; private set; }

    /// <summary>Workspace id plus the upper-cased name: unique, so names do not repeat within a workspace.</summary>
    public string? ChannelKey { get; private set; }

    public bool IsChannel => Type == ConversationType.Channel;

    /// <summary>
    /// Phase 76 (ADR-040): a private channel shared with people outside the organization. Guests
    /// can be invited only to partner rooms, and a partner room never becomes public.
    /// </summary>
    public bool IsPartnerRoom { get; private set; }

    /// <summary>The member responsible for a partner room; null when no manager is left in it.</summary>
    public Guid? HostUserId { get; private set; }

    public void SetHost(Guid? userId)
    {
        if (!IsPartnerRoom)
        {
            throw new DomainRuleException("partner_room_required", "Only partner rooms have a host.");
        }

        HostUserId = userId is { } id ? Require.Id(id) : null;
    }

    /// <summary>
    /// When the channel was archived (redesign 2026-11): its history stays readable, but nobody can
    /// post, edit, react, join or be added until a manager restores it.
    /// </summary>
    public DateTimeOffset? ArchivedAtUtc { get; private set; }

    public bool IsArchived => ArchivedAtUtc is not null;

    public void Archive(DateTimeOffset nowUtc)
    {
        RequireChannel();
        ArchivedAtUtc ??= Require.Utc(nowUtc);
    }

    public void Restore()
    {
        RequireChannel();
        ArchivedAtUtc = null;
    }

    // ---- Support (Phase 11, website conversations) ------------------------------------------

    public SupportStatus? SupportStatus { get; private set; }

    /// <summary>The agent responsible for a website conversation, if any.</summary>
    public Guid? AssignedToUserId { get; private set; }

    public const int SubjectMaxLength = 120;

    /// <summary>What a support conversation is about (redesign 2026-11), set by support staff; null until then.</summary>
    public string? Subject { get; private set; }

    public const int LanguageMaxLength = 8;

    /// <summary>Phase 90: the language the customer writes in, recognized by the AI provider or chosen by an agent.</summary>
    public string? CustomerLanguage { get; private set; }

    /// <summary>True when it changed.</summary>
    public bool SetCustomerLanguage(string language)
    {
        RequireWebsite();
        if (string.IsNullOrWhiteSpace(language) || language.Length > LanguageMaxLength)
        {
            throw new DomainRuleException("language_invalid", "A language tag is required.");
        }

        var changed = CustomerLanguage != language;
        CustomerLanguage = language;
        return changed;
    }

    public const int EmailSubjectMaxLength = 200;
    public const int EmailMessageIdMaxLength = 500;

    /// <summary>Phase 61: the case started with an email to the widget's support address.</summary>
    public bool StartedByEmail { get; private set; }

    /// <summary>Phase 61: the subject of the first email, used for the replies' subject line.</summary>
    public string? EmailSubject { get; private set; }

    /// <summary>Phase 61: the Message-ID of the customer's latest email, so replies thread under it.</summary>
    public string? LastEmailMessageId { get; private set; }

    /// <summary>Records an email from the customer: the first one starts the email thread and names it.</summary>
    public void RecordInboundEmail(string? subject, string? messageId, bool startsCase)
    {
        RequireWebsite();
        if (startsCase)
        {
            StartedByEmail = true;
        }

        var text = string.Join(' ', (subject ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (EmailSubject is null && text.Length > 0)
        {
            EmailSubject = text.Length <= EmailSubjectMaxLength ? text : text[..EmailSubjectMaxLength];
        }

        if (!string.IsNullOrWhiteSpace(messageId) && messageId.Length <= EmailMessageIdMaxLength && !messageId.Any(char.IsControl))
        {
            LastEmailMessageId = messageId.Trim();
        }
    }

    /// <summary>Phase 59: when the team first replied (a message from someone other than the visitor).</summary>
    public DateTimeOffset? FirstResponseAtUtc { get; private set; }

    /// <summary>Records the team's first reply to a website conversation; true the first time.</summary>
    public bool RecordFirstResponse(DateTimeOffset nowUtc)
    {
        if (Type != ConversationType.Website || FirstResponseAtUtc is not null)
        {
            return false;
        }

        FirstResponseAtUtc = Require.Utc(nowUtc);
        return true;
    }

    /// <summary>Phase 58: how urgent the case is; routing takes more urgent cases first.</summary>
    public SupportPriority SupportPriority { get; private set; } = SupportPriority.Normal;

    /// <summary>True when it changed.</summary>
    public bool SetSupportPriority(SupportPriority priority)
    {
        RequireWebsite();
        if (!Enum.IsDefined(priority))
        {
            throw new DomainRuleException("support_priority_invalid", "The priority must be low, normal, high or urgent.");
        }

        if (SupportPriority == priority)
        {
            return false;
        }

        SupportPriority = priority;
        return true;
    }

    public const int MaxSupportTags = 10;
    public const int SupportTagMaxLength = 32;

    /// <summary>Phase 58: the case's tags, lower case, one per line (see <see cref="Tags"/>).</summary>
    public string SupportTags { get; private set; } = string.Empty;

    public IReadOnlyList<string> Tags => SupportTags.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Replaces the tags: trimmed, inner spaces collapsed, lower case, duplicates and blanks dropped,
    /// order kept. At most <see cref="MaxSupportTags"/> of up to <see cref="SupportTagMaxLength"/>
    /// characters. True when they changed.
    /// </summary>
    public bool SetSupportTags(IEnumerable<string?>? tags)
    {
        RequireWebsite();
        var normalized = new List<string>();
        foreach (var tag in tags ?? [])
        {
            var text = NormalizeSupportTag(tag);
            if (text.Length > 0 && !normalized.Contains(text, StringComparer.Ordinal))
            {
                normalized.Add(text);
            }
        }

        if (normalized.Count > MaxSupportTags)
        {
            throw new DomainRuleException("support_tags_too_many", $"A case may have at most {MaxSupportTags} tags.");
        }

        var joined = string.Join('\n', normalized);
        if (SupportTags == joined)
        {
            return false;
        }

        SupportTags = joined;
        return true;
    }

    /// <summary>The form tags are kept in; empty for a blank tag.</summary>
    public static string NormalizeSupportTag(string? tag)
    {
        var text = string.Join(' ', (tag ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        if (text.Length > SupportTagMaxLength || text.Any(char.IsControl) || text.Contains('#', StringComparison.Ordinal))
        {
            throw new DomainRuleException("support_tag_invalid", $"Tags may contain at most {SupportTagMaxLength} characters, no # and no line breaks.");
        }

        return text;
    }

    /// <summary>Sets or (with null or blank) clears the subject. True when it changed.</summary>
    public bool SetSubject(string? subject)
    {
        RequireWebsite();
        var text = subject?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            text = null;
        }
        else if (text.Length > SubjectMaxLength || text.Any(char.IsControl))
        {
            throw new DomainRuleException("subject_invalid", $"The subject may contain at most {SubjectMaxLength} characters and no line breaks.");
        }

        if (Subject == text)
        {
            return false;
        }

        Subject = text;
        return true;
    }

    /// <summary>
    /// Readable case number of a website conversation (Phase 56), counted per organization from 1;
    /// shown as <c>#1042</c>. Given once when the conversation is first saved.
    /// </summary>
    public long? CaseNumber { get; private set; }

    public void AssignCaseNumber(long number)
    {
        RequireWebsite();
        if (number < 1)
        {
            throw new DomainRuleException("value_invalid", "Case numbers start at 1.");
        }

        CaseNumber ??= number;
    }

    public const int ReplyEmailMaxLength = 254;

    /// <summary>
    /// Where the visitor asked to be answered by email (Phase 56, offline intake). Typed by the
    /// visitor and not verified; shown to support staff only.
    /// </summary>
    public string? ReplyEmail { get; private set; }

    /// <summary>Sets or (with null or blank) clears the reply address. True when it changed.</summary>
    public bool SetReplyEmail(string? email)
    {
        RequireWebsite();
        var text = email?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            text = null;
        }
        else if (!IsEmailAddress(text))
        {
            throw new DomainRuleException("reply_email_invalid", "Enter an email address like name@example.org.");
        }

        if (ReplyEmail == text)
        {
            return false;
        }

        ReplyEmail = text;
        return true;
    }

    private static bool IsEmailAddress(string text) =>
        text.Length <= ReplyEmailMaxLength && !text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
        && System.Net.Mail.MailAddress.TryCreate(text, out var address) && address.Address == text
        && address.Host.Contains('.', StringComparison.Ordinal) && !address.Host.EndsWith('.');

    /// <summary>An organization conversation between a website visitor and the widget's responders; titled with the visitor's name.</summary>
    public static Conversation CreateWebsite(Guid id, Guid organizationId, Guid widgetId, string visitorName, Guid visitorUserId, DateTimeOffset nowUtc) =>
        new(Require.Id(id), ConversationType.Website, ConversationScope.Organization, Require.Id(organizationId),
            Require.Name(visitorName, TitleMaxLength, "conversation_title"), null, Require.Id(visitorUserId), Require.Utc(nowUtc))
        {
            WidgetId = Require.Id(widgetId),
            SupportStatus = Domain.Conversations.SupportStatus.Open,
        };

    public static Conversation CreateChannel(
        Guid id, Guid organizationId, Guid workspaceId, string name, ChannelVisibility visibility, Guid createdByUserId, DateTimeOffset nowUtc,
        bool partnerRoom = false)
    {
        var title = Require.Name(name, ChannelNameMaxLength, "channel_name");
        return new(Require.Id(id), ConversationType.Channel, ConversationScope.Organization, Require.Id(organizationId), title, null,
            Require.Id(createdByUserId), Require.Utc(nowUtc))
        {
            WorkspaceId = Require.Id(workspaceId),
            Visibility = partnerRoom ? ChannelVisibility.Private : Require.Defined(visibility),
            IsPartnerRoom = partnerRoom,
            HostUserId = partnerRoom ? createdByUserId : null,
            ChannelKey = ChannelKeyFor(workspaceId, title),
        };
    }

    public static string ChannelKeyFor(Guid workspaceId, string name) => $"{workspaceId:N}:{name.Trim().ToUpperInvariant()}";

    public void SetVisibility(ChannelVisibility visibility)
    {
        RequireChannel();
        if (IsPartnerRoom && visibility != ChannelVisibility.Private)
        {
            throw new DomainRuleException("partner_room_private", "A partner room is always private.");
        }

        Visibility = Require.Defined(visibility);
    }

    public void RequireChannel()
    {
        if (!IsChannel)
        {
            throw new DomainRuleException("not_a_channel", "This operation is only available for channels.");
        }
    }

    public void RequireWebsite()
    {
        if (Type != ConversationType.Website)
        {
            throw new DomainRuleException("not_a_support_conversation", "This operation is only available for website conversations.");
        }
    }

    /// <summary>Assigns the support conversation (null: unassigned). True when it changed.</summary>
    public bool Assign(Guid? userId)
    {
        RequireWebsite();
        if (AssignedToUserId == userId)
        {
            return false;
        }

        AssignedToUserId = userId;
        return true;
    }

    /// <summary>Closes or reopens the support conversation. True when it changed.</summary>
    public bool SetSupportStatus(SupportStatus status)
    {
        RequireWebsite();
        if (SupportStatus == Require.Defined(status))
        {
            return false;
        }

        SupportStatus = status;
        return true;
    }

    /// <summary>Keeps a website conversation's title in line with the visitor's (verified) name.</summary>
    public void RenameVisitor(string visitorName)
    {
        if (Type == ConversationType.Website)
        {
            Title = Require.Name(visitorName, TitleMaxLength, "conversation_title");
        }
    }

    public static Conversation CreateDirect(Guid id, ConversationScope scope, Guid? organizationId, Guid userA, Guid userB, DateTimeOffset nowUtc)
    {
        if (Require.Id(userA) == Require.Id(userB))
        {
            throw new DomainRuleException("cannot_target_self", "A direct conversation needs two different people.");
        }

        return new(Require.Id(id), ConversationType.Direct, Require.Defined(scope), ScopeOrganization(scope, organizationId), null,
            DirectKeyFor(scope, organizationId, userA, userB), userA, Require.Utc(nowUtc));
    }

    public static Conversation CreateGroup(Guid id, ConversationScope scope, Guid? organizationId, string title, Guid createdByUserId, DateTimeOffset nowUtc) =>
        new(Require.Id(id), ConversationType.Group, Require.Defined(scope), ScopeOrganization(scope, organizationId),
            Require.Name(title, TitleMaxLength, "conversation_title"), null, Require.Id(createdByUserId), Require.Utc(nowUtc));

    /// <summary>Order-independent key: one direct conversation per pair of people per scope (ADR-021).</summary>
    public static string DirectKeyFor(ConversationScope scope, Guid? organizationId, Guid userA, Guid userB)
    {
        var (low, high) = userA.CompareTo(userB) < 0 ? (userA, userB) : (userB, userA);
        var owner = scope == ConversationScope.Organization ? $"org:{organizationId:N}" : "personal";
        return $"{owner}:{low:N}:{high:N}";
    }

    /// <summary>Takes the next history position and records activity.</summary>
    public long NextSequence(DateTimeOffset nowUtc)
    {
        LastSequence++;
        LastActivityAtUtc = Require.Utc(nowUtc);
        return LastSequence;
    }

    public void Rename(string title)
    {
        if (IsChannel)
        {
            Title = Require.Name(title, ChannelNameMaxLength, "channel_name");
            ChannelKey = ChannelKeyFor(WorkspaceId!.Value, Title);
            return;
        }

        RequireGroup();
        Title = Require.Name(title, TitleMaxLength, "conversation_title");
    }

    public void Describe(string? description)
    {
        if (!IsChannel)
        {
            RequireGroup();
        }

        var trimmed = description?.Trim() ?? string.Empty;
        if (trimmed.Length > DescriptionMaxLength)
        {
            throw new DomainRuleException("conversation_description_too_long", $"The description may contain at most {DescriptionMaxLength} characters.");
        }

        Description = trimmed.Length == 0 ? null : trimmed;
    }

    public void RequireGroup()
    {
        if (Type != ConversationType.Group)
        {
            throw new DomainRuleException("not_a_group", "This operation is only available for group conversations.");
        }
    }

    private static Guid? ScopeOrganization(ConversationScope scope, Guid? organizationId) => scope switch
    {
        ConversationScope.Organization when organizationId is { } id && id != Guid.Empty => id,
        ConversationScope.Personal when organizationId is null => null,
        _ => throw new DomainRuleException("conversation_scope_invalid", "Organization conversations need an organization; personal ones must not have one."),
    };
}

/// <summary>
/// A user's participation. Unique per conversation/user; leaving or removal keeps the row and
/// ends access, and rejoining reactivates it with a new history start. History is visible from
/// <see cref="VisibleFromSequence"/> (the entry that recorded the join) onwards.
/// <see cref="LastReadSequence"/> only moves forward.
/// </summary>
public sealed class ConversationParticipant
{
    private ConversationParticipant(Guid id, Guid conversationId, Guid userId, ParticipantRole role, long visibleFromSequence, DateTimeOffset joinedAtUtc)
    {
        Id = id;
        ConversationId = conversationId;
        UserId = userId;
        Role = role;
        Status = ParticipantStatus.Active;
        JoinedAtUtc = joinedAtUtc;
        VisibleFromSequence = visibleFromSequence;
        LastReadSequence = visibleFromSequence - 1;
        LastDeliveredSequence = visibleFromSequence - 1;
    }

    public Guid Id { get; private set; }

    /// <summary>
    /// Delivery watermark (ADR-023): the highest position one of the participant's devices
    /// acknowledged. Moves forward only, never past the conversation's last position, and is at
    /// least the read position.
    /// </summary>
    public long LastDeliveredSequence { get; private set; }

    public Guid ConversationId { get; private set; }

    public Guid UserId { get; private set; }

    public ParticipantRole Role { get; private set; }

    public ParticipantStatus Status { get; private set; }

    public DateTimeOffset JoinedAtUtc { get; private set; }

    public DateTimeOffset? LeftAtUtc { get; private set; }

    public long VisibleFromSequence { get; private set; }

    public long LastReadSequence { get; private set; }

    /// <summary>
    /// What the person is notified about in this conversation (Phase 17, ADR-031): every message,
    /// only messages that mention them, or nothing. Mentions break through "only mentions"; "nothing"
    /// silences them too.
    /// </summary>
    public NotificationLevel NotificationLevel { get; private set; } = NotificationLevel.All;

    /// <summary>Not notified about every message (the former "muted").</summary>
    public bool Muted => NotificationLevel != NotificationLevel.All;

    /// <summary>
    /// Notifications (Phase 15): the highest position the person was already told about by email,
    /// so an unread message is emailed once. Moves forward only.
    /// </summary>
    public long LastNotifiedSequence { get; private set; }

    public void MarkNotified(long sequence)
    {
        if (sequence > LastNotifiedSequence)
        {
            LastNotifiedSequence = sequence;
        }
    }

    /// <summary>
    /// Activity, "Needs my reply" (Phase 65): messages up to this position were marked done without
    /// a reply. Moves forward only, never past <paramref name="lastSequence"/>.
    /// </summary>
    public long ReplyDoneSequence { get; private set; }

    public bool MarkReplyDone(long sequence, long lastSequence)
    {
        RequireActive();
        var target = Math.Min(sequence, lastSequence);
        if (target <= ReplyDoneSequence)
        {
            return false;
        }

        ReplyDoneSequence = target;
        return true;
    }

    /// <summary>
    /// A website visitor (Phase 10): takes part in an organization conversation without being a
    /// member of the organization. Visitor participation never grants anything else.
    /// </summary>
    public bool IsVisitor { get; private set; }

    /// <summary>
    /// A guest of the organization (Phase 11): takes part in a channel through an active
    /// <see cref="OrganizationGuest"/> record instead of organization membership. Never a manager.
    /// </summary>
    public bool IsGuest { get; private set; }

    /// <summary>
    /// Phase 76: when a guest's access to this room ends; null for everyone else. A guest also needs
    /// an active <see cref="OrganizationGuest"/> record.
    /// </summary>
    public DateTimeOffset? AccessExpiresAtUtc { get; private set; }

    public bool IsActive => Status == ParticipantStatus.Active;

    /// <summary>Takes part, and a guest's access to this room has not expired.</summary>
    public bool IsActiveAt(DateTimeOffset nowUtc) => IsActive && (AccessExpiresAtUtc is not { } end || Require.Utc(nowUtc) < end);

    /// <summary>Phase 76: gives a guest a new end date for this room.</summary>
    public void SetGuestAccess(DateTimeOffset expiresAtUtc)
    {
        RequireActive();
        if (!IsGuest)
        {
            throw new DomainRuleException("guest_not_found", "Only guests have an access period.");
        }

        AccessExpiresAtUtc = Require.Utc(expiresAtUtc);
    }

    public static ConversationParticipant JoinGuest(
        Guid id, Guid conversationId, Guid guestUserId, long visibleFromSequence, DateTimeOffset nowUtc, DateTimeOffset? accessExpiresAtUtc = null) =>
        new(Require.Id(id), Require.Id(conversationId), Require.Id(guestUserId), ParticipantRole.Member, RequireSequence(visibleFromSequence), Require.Utc(nowUtc))
        {
            IsGuest = true,
            AccessExpiresAtUtc = Require.Utc(accessExpiresAtUtc ?? nowUtc + OrganizationGuest.AccessLifetime),
        };

    public static ConversationParticipant Join(Guid id, Guid conversationId, Guid userId, ParticipantRole role, long visibleFromSequence, DateTimeOffset nowUtc) =>
        new(Require.Id(id), Require.Id(conversationId), Require.Id(userId), Require.Defined(role), RequireSequence(visibleFromSequence), Require.Utc(nowUtc));

    public static ConversationParticipant JoinVisitor(Guid id, Guid conversationId, Guid visitorUserId, long visibleFromSequence, DateTimeOffset nowUtc) =>
        new(Require.Id(id), Require.Id(conversationId), Require.Id(visitorUserId), ParticipantRole.Member, RequireSequence(visibleFromSequence), Require.Utc(nowUtc))
        {
            IsVisitor = true,
        };

    public void Rejoin(ParticipantRole role, long visibleFromSequence, DateTimeOffset nowUtc, bool asGuest = false, DateTimeOffset? accessExpiresAtUtc = null)
    {
        if (IsActive)
        {
            throw new DomainRuleException("already_participant", "The user already takes part in this conversation.");
        }

        if (asGuest && role != ParticipantRole.Member)
        {
            throw new DomainRuleException("value_invalid", "Guests are always plain members.");
        }

        IsGuest = asGuest;
        AccessExpiresAtUtc = asGuest ? Require.Utc(accessExpiresAtUtc ?? nowUtc + OrganizationGuest.AccessLifetime) : null;
        Status = ParticipantStatus.Active;
        Role = Require.Defined(role);
        JoinedAtUtc = Require.Utc(nowUtc);
        LeftAtUtc = null;
        VisibleFromSequence = RequireSequence(visibleFromSequence);
        LastReadSequence = visibleFromSequence - 1;
        LastDeliveredSequence = visibleFromSequence - 1;
        NotificationLevel = NotificationLevel.All;
        ArchivedAtUtc = null;
        AutoTranslate = false;
    }

    public void Leave(DateTimeOffset nowUtc) => End(ParticipantStatus.Left, nowUtc);

    public void Remove(DateTimeOffset nowUtc) => End(ParticipantStatus.Removed, nowUtc);

    public void ChangeRole(ParticipantRole role)
    {
        RequireActive();
        if (IsGuest && role != ParticipantRole.Member)
        {
            throw new DomainRuleException("guest_role_fixed", "Guests cannot manage conversations.");
        }

        Role = Require.Defined(role);
    }

    /// <summary>Moves the read position forward, never past <paramref name="lastSequence"/> or before the visible history.</summary>
    public bool MarkRead(long sequence, long lastSequence)
    {
        RequireActive();
        var target = Math.Min(sequence, lastSequence);
        if (target <= LastReadSequence)
        {
            return false;
        }

        LastReadSequence = target;
        LastDeliveredSequence = Math.Max(LastDeliveredSequence, target); // reading implies delivery
        return true;
    }

    /// <summary>Moves the delivery watermark forward (never backwards, never past <paramref name="lastSequence"/>).</summary>
    public bool MarkDelivered(long sequence, long lastSequence)
    {
        RequireActive();
        var target = Math.Min(sequence, lastSequence);
        if (target <= LastDeliveredSequence)
        {
            return false;
        }

        LastDeliveredSequence = target;
        return true;
    }

    public void SetNotificationLevel(NotificationLevel level)
    {
        RequireActive();
        NotificationLevel = Require.Defined(level);
    }

    /// <summary>Phase 89: messages are translated for the person as they read them. Personal: nobody else sees it.</summary>
    public bool AutoTranslate { get; private set; }

    public void SetAutoTranslate(bool automatic)
    {
        RequireActive();
        AutoTranslate = automatic;
    }

    /// <summary>
    /// When the person pinned this conversation to the top of their list (redesign 2026-11), or
    /// null. Personal: nobody else sees it.
    /// </summary>
    public DateTimeOffset? PinnedAtUtc { get; private set; }

    public void SetPinned(bool pinned, DateTimeOffset nowUtc)
    {
        RequireActive();
        PinnedAtUtc = pinned ? PinnedAtUtc ?? Require.Utc(nowUtc) : null;
        if (pinned)
        {
            ArchivedAtUtc = null; // pinning asks for it at the top of the list
        }
    }

    /// <summary>
    /// Phase 77 (ADR-041): when the person put this conversation in their own archive, or null.
    /// Personal: nobody else sees it, and nothing is deleted or made read-only (that is
    /// <see cref="Conversation.ArchivedAtUtc"/>, the archive of a whole channel). A message the
    /// person would be notified about, or one they send themselves, takes it out again.
    /// </summary>
    public DateTimeOffset? ArchivedAtUtc { get; private set; }

    public void SetArchived(bool archived, DateTimeOffset nowUtc)
    {
        RequireActive();
        ArchivedAtUtc = archived ? ArchivedAtUtc ?? Require.Utc(nowUtc) : null;
        if (archived)
        {
            PinnedAtUtc = null;
        }
    }

    /// <summary>Whether a message, mentioning the person or not, should notify them.</summary>
    public bool WantsNotification(bool mentioned) => NotificationLevel switch
    {
        NotificationLevel.All => true,
        NotificationLevel.Mentions => mentioned,
        _ => false,
    };

    public bool Can(ConversationPermission permission) => IsActive && (permission, Role) switch
    {
        (_, ParticipantRole.Owner) => true,
        (ConversationPermission.ManageSettings or ConversationPermission.ManageMembers, ParticipantRole.Administrator) => true,
        _ => false,
    };

    private void End(ParticipantStatus status, DateTimeOffset nowUtc)
    {
        RequireActive();
        Status = status;
        LeftAtUtc = Require.Utc(nowUtc);
    }

    private void RequireActive() => Require.ActiveMembership(IsActive);

    private static long RequireSequence(long sequence) =>
        sequence >= 1 ? sequence : throw new DomainRuleException("value_invalid", "History positions start at 1.");
}

/// <summary>An immutable history entry at a unique (conversation, sequence) position.</summary>
public sealed class ConversationEvent
{
    public const int TextMaxLength = Conversation.DescriptionMaxLength;

    private ConversationEvent(
        Guid id, Guid conversationId, long sequence, ConversationEventKind kind, Guid actorUserId, Guid? subjectUserId, string? text, DateTimeOffset createdAtUtc)
    {
        Id = id;
        ConversationId = conversationId;
        Sequence = sequence;
        Kind = kind;
        ActorUserId = actorUserId;
        SubjectUserId = subjectUserId;
        Text = text;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid ConversationId { get; private set; }

    public long Sequence { get; private set; }

    public ConversationEventKind Kind { get; private set; }

    public Guid ActorUserId { get; private set; }

    public Guid? SubjectUserId { get; private set; }

    /// <summary>New title or description, or the new role name for role changes.</summary>
    public string? Text { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    // ---- Message entries (Phase 6) -----------------------------------------------------------

    /// <summary>Message text (plain text, LF line breaks); null for other kinds and for deleted messages.</summary>
    public string? Body { get; private set; }

    /// <summary>The message this one replies to (same conversation, enforced by a composite foreign key).</summary>
    public Guid? ReplyToEntryId { get; private set; }

    /// <summary>Sender-chosen idempotency key, unique per conversation and sender for ever.</summary>
    public string? ClientMessageId { get; private set; }

    /// <summary>Starts at 1 and increases with every edit or deletion; clients keep the highest version.</summary>
    public int Version { get; private set; } = 1;

    public DateTimeOffset? EditedAtUtc { get; private set; }

    public DateTimeOffset? DeletedAtUtc { get; private set; }

    public Guid? DeletedByUserId { get; private set; }

    public bool IsMessage => Kind == ConversationEventKind.Message;

    public bool IsDeleted => DeletedAtUtc is not null;

    // ---- Threads (Phase 16) ------------------------------------------------------------------

    /// <summary>The message this one answers in a thread (owner decision: side panel); null in the main conversation.</summary>
    public Guid? ThreadRootId { get; private set; }

    /// <summary>A thread reply also shown in the main conversation ("also send to the conversation").</summary>
    public bool ShownInConversation { get; private set; }

    /// <summary>On a thread's first message: how many replies it has (deleted ones not counted).</summary>
    public int ThreadReplyCount { get; private set; }

    public DateTimeOffset? ThreadLastReplyAtUtc { get; private set; }

    public bool IsThreadReply => ThreadRootId is not null;

    /// <summary>Whether the entry belongs in the main timeline (everything except thread replies that are not echoed).</summary>
    public bool InMainTimeline => ThreadRootId is null || ShownInConversation;

    // ---- Imports (Phase 80) ------------------------------------------------------------------

    public const int ImportedFromMaxLength = 16;

    /// <summary>
    /// The product a message was imported from (for example <c>slack</c>); null for messages written
    /// here. Shown with the message: an export file can be edited, so it proves nothing about its author.
    /// </summary>
    public string? ImportedFrom { get; private set; }

    public void MarkImported(string source, DateTimeOffset? editedAtUtc)
    {
        if (!IsMessage || string.IsNullOrWhiteSpace(source) || source.Length > ImportedFromMaxLength)
        {
            throw new DomainRuleException("value_invalid", "Only messages are marked as imported, with a short source name.");
        }

        ImportedFrom = source;
        EditedAtUtc = editedAtUtc is { } edited ? Require.Utc(edited) : null;
    }

    // ---- Translated replies (Phase 90) -------------------------------------------------------

    /// <summary>The language a support reply was translated into before it was sent; <see cref="Body"/> is the translation.</summary>
    public string? TranslatedTo { get; private set; }

    /// <summary>What the agent wrote. For the team only: never part of a message, because customers get the same messages.</summary>
    public string? OriginalBody { get; private set; }

    public void MarkTranslated(string original, string language, int maxLength)
    {
        RequireLiveMessage();
        OriginalBody = NormalizeBody(original, maxLength);
        TranslatedTo = language;
    }

    // ---- Linked documents (Phase 81) ---------------------------------------------------------

    /// <summary>The documents the message links to, as stored; see <see cref="Documents"/>.</summary>
    public string? DocumentsJson { get; private set; }

    public IReadOnlyList<LinkedDocument> Documents => LinkedDocument.Read(DocumentsJson);

    public void LinkDocuments(IReadOnlyList<LinkedDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        RequireLiveMessage();
        if (documents.Count > LinkedDocument.MaxPerMessage)
        {
            throw new DomainRuleException("too_many_documents", $"A message can link to at most {LinkedDocument.MaxPerMessage} documents.");
        }

        DocumentsJson = LinkedDocument.Write(documents);
    }

    // ---- Message tools (Phase 18) ------------------------------------------------------------

    /// <summary>A forwarded copy: who wrote the original (owner decision: credit, no link back).</summary>
    public Guid? ForwardedFromUserId { get; private set; }

    public void MarkForwarded(Guid originalAuthorUserId)
    {
        if (!IsMessage)
        {
            throw new DomainRuleException("value_invalid", "Only messages can be forwarded copies.");
        }

        ForwardedFromUserId = Require.Id(originalAuthorUserId);
    }

    /// <summary>Records that <paramref name="actorUserId"/> pinned <paramref name="message"/> (referred to like a reply, so a deletion shows).</summary>
    public static ConversationEvent RecordPinned(Guid id, Conversation conversation, Guid actorUserId, ConversationEvent message, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(message);
        var entry = Record(id, conversation, ConversationEventKind.Pinned, actorUserId, null, null, nowUtc);
        entry.ReplyToEntryId = message.ConversationId == entry.ConversationId && message.IsMessage
            ? message.Id
            : throw new DomainRuleException("message_not_found", "Only messages of the conversation can be pinned.");
        return entry;
    }

    /// <summary>Makes a newly posted message a reply in <paramref name="root"/>'s thread (one level: no threads in threads).</summary>
    public void PlaceInThread(ConversationEvent root, bool alsoInConversation)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!IsMessage || root.ConversationId != ConversationId || !root.IsMessage || root.IsDeleted || root.IsThreadReply || root.Id == Id)
        {
            throw new DomainRuleException("thread_root_invalid", "Threads start from a message of the same conversation that is not itself a thread reply.");
        }

        ThreadRootId = root.Id;
        ShownInConversation = alsoInConversation;
        root.ThreadReplyCount++;
        root.ThreadLastReplyAtUtc = CreatedAtUtc;
    }

    /// <summary>A reply of this thread was deleted.</summary>
    public void ThreadReplyRemoved() => ThreadReplyCount = Math.Max(0, ThreadReplyCount - 1);

    /// <summary>A deleted reply of this thread was restored (Phase 78).</summary>
    public void ThreadReplyRestored() => ThreadReplyCount++;

    /// <summary>The thread's first message disappeared (retention, removed account): the reply becomes an ordinary message.</summary>
    public void LeaveThread()
    {
        ThreadRootId = null;
        ShownInConversation = false;
    }

    /// <summary>Records the next entry of the conversation, taking its sequence.</summary>
    public static ConversationEvent Record(
        Guid id, Conversation conversation, ConversationEventKind kind, Guid actorUserId, Guid? subjectUserId, string? text, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        if (kind == ConversationEventKind.Message)
        {
            throw new DomainRuleException("value_invalid", "Use Post for messages.");
        }

        if (text is { Length: > TextMaxLength })
        {
            text = text[..TextMaxLength];
        }

        return new(Require.Id(id), conversation.Id, conversation.NextSequence(nowUtc), Require.Defined(kind), Require.Id(actorUserId), subjectUserId, text, Require.Utc(nowUtc));
    }

    /// <summary>Posts a message at the next position. A reply must target a message of the same conversation that is not deleted.</summary>
    public static ConversationEvent Post(
        Guid id, Conversation conversation, Guid authorUserId, string clientMessageId, string body, ConversationEvent? replyTo, int maxLength, DateTimeOffset nowUtc,
        bool allowEmptyBody = false)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        var key = clientMessageId?.Trim() ?? string.Empty;
        if (key.Length is 0 or > ClientMessageIdMaxLength || key.Any(char.IsControl))
        {
            throw new DomainRuleException("client_message_id_invalid", "A client message id of 1-64 characters is required.");
        }

        if (replyTo is not null && (replyTo.ConversationId != conversation.Id || !replyTo.IsMessage || replyTo.IsDeleted))
        {
            throw new DomainRuleException("reply_target_invalid", "Replies must refer to an existing message of the same conversation.");
        }

        var text = NormalizeBody(body, maxLength, allowEmptyBody);
        var entry = new ConversationEvent(Require.Id(id), conversation.Id, conversation.NextSequence(nowUtc), ConversationEventKind.Message,
            Require.Id(authorUserId), null, null, Require.Utc(nowUtc))
        {
            Body = text,
            ClientMessageId = key,
            ReplyToEntryId = replyTo?.Id,
        };
        return entry;
    }

    /// <summary>The author edits their message within <paramref name="window"/> of posting it.</summary>
    public void Edit(Guid userId, string body, TimeSpan window, int maxLength, DateTimeOffset nowUtc, bool allowEmptyBody = false)
    {
        RequireLiveMessage();
        if (userId != ActorUserId)
        {
            throw new DomainRuleException("message_not_editable", "Only the author can edit a message.");
        }

        if (nowUtc - CreatedAtUtc > window)
        {
            throw new DomainRuleException("message_edit_window_expired", "The message can no longer be edited.");
        }

        var text = NormalizeBody(body, maxLength, allowEmptyBody);
        if (text == Body)
        {
            return;
        }

        Body = text;
        EditedAtUtc = Require.Utc(nowUtc);
        Version++;
    }

    /// <summary>Deletes the message, keeping a tombstone at its position. Permission is checked by the caller.</summary>
    public void Delete(Guid byUserId, DateTimeOffset nowUtc)
    {
        RequireLiveMessage();
        Body = null;
        OriginalBody = null;
        TranslatedTo = null;
        DocumentsJson = null;
        DeletedAtUtc = Require.Utc(nowUtc);
        DeletedByUserId = Require.Id(byUserId);
        Version++;
    }

    /// <summary>
    /// Phase 78: brings the deleted message back at its position, with the text kept in
    /// <see cref="DeletedMessage"/>. Permission and the restore window are checked by the caller.
    /// </summary>
    public void Restore(DeletedMessage kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        if (!IsMessage || !IsDeleted || kept.EntryId != Id)
        {
            throw new DomainRuleException("message_not_restorable", "Only a deleted message with its kept text can be restored.");
        }

        Body = kept.Body;
        OriginalBody = kept.OriginalBody;
        TranslatedTo = kept.TranslatedTo;
        DocumentsJson = kept.DocumentsJson;
        DeletedAtUtc = null;
        DeletedByUserId = null;
        Version++;
    }

    /// <summary>Phase 84: the author saved a copy of a linked document as a file of this message. The link stays.</summary>
    public void DocumentCopied(int index, Guid attachmentId)
    {
        RequireLiveMessage();
        var documents = Documents.ToList();
        documents[index] = documents[index] with { CopyId = Require.Id(attachmentId) };
        DocumentsJson = LinkedDocument.Write(documents);
        Version++;
    }

    public const int ClientMessageIdMaxLength = 64;

    /// <summary>Same idempotency key and same content (and reply target): the retry of the original send.</summary>
    public bool IsSameSend(string body, Guid? replyToEntryId, int maxLength, bool allowEmptyBody = false)
    {
        string normalized;
        try
        {
            normalized = NormalizeBody(body, maxLength, allowEmptyBody);
        }
        catch (DomainRuleException)
        {
            return false;
        }

        return IsMessage && !IsDeleted && Body == normalized && ReplyToEntryId == replyToEntryId;
    }

    /// <summary>
    /// Plain text: CRLF/CR become LF, trailing whitespace trimmed, no control characters except LF
    /// and tab. An empty body is allowed only for messages that carry attachments.
    /// </summary>
    public static string NormalizeBody(string? body, int maxLength, bool allowEmpty = false)
    {
        var text = (body ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd();
        text = text.TrimStart('\n');
        if (text.Trim().Length == 0)
        {
            if (allowEmpty)
            {
                return string.Empty;
            }

            throw new DomainRuleException("message_body_required", "A message needs some text.");
        }

        if (text.Length > maxLength)
        {
            throw new DomainRuleException("message_body_too_long", $"A message may contain at most {maxLength} characters.");
        }

        if (text.Any(c => char.IsControl(c) && c is not '\n' and not '\t'))
        {
            throw new DomainRuleException("message_body_invalid", "The message contains invalid characters.");
        }

        return text;
    }

    private void RequireLiveMessage()
    {
        if (!IsMessage || IsDeleted)
        {
            throw new DomainRuleException("message_not_found", "The message does not exist or was deleted.");
        }
    }
}
