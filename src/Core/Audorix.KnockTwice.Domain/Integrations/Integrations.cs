using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Domain.Integrations;

/// <summary>What a service account may read (Phase 85). Nothing can be changed with one.</summary>
[Flags]
public enum ServiceAccountRights
{
    None = 0,

    /// <summary>Support cases: status, people, tags and times.</summary>
    ReadCases = 1,

    /// <summary>The messages of support cases, without private notes.</summary>
    ReadMessages = 2,
}

/// <summary>
/// Access for another system of the organization, without a person's sign-in (Phase 85, ADR-049).
/// Only a hash of its key is stored.
/// </summary>
public sealed class ServiceAccount
{
    public const int NameMaxLength = 80;

    private ServiceAccount(Guid id, Guid organizationId, string name, Guid createdByUserId, long createdAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        Name = name;
        CreatedByUserId = createdByUserId;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Name { get; private set; }

    public ServiceAccountRights Rights { get; private set; }

    /// <summary>SHA-256 of the key, in hexadecimal. The key is random, so it needs no salt.</summary>
    public string KeyHash { get; private set; } = string.Empty;

    /// <summary>The key's last characters, to tell keys apart.</summary>
    public string KeyEnding { get; private set; } = string.Empty;

    public Guid CreatedByUserId { get; private set; }

    public long CreatedAtTicks { get; private set; }

    /// <summary>From then on the key is refused; null = never.</summary>
    public long? ExpiresAtTicks { get; private set; }

    public long? LastUsedAtTicks { get; private set; }

    public static ServiceAccount Create(Guid id, Guid organizationId, string name, ServiceAccountRights rights, Guid userId, DateTimeOffset nowUtc)
    {
        if (!rights.HasFlag(ServiceAccountRights.ReadCases) || (rights & ~(ServiceAccountRights.ReadCases | ServiceAccountRights.ReadMessages)) != 0)
        {
            throw new DomainRuleException("service_account_rights_invalid", "A service account must be allowed to read cases.");
        }

        return new ServiceAccount(id, organizationId, IntegrationName.Check(name, NameMaxLength), userId, nowUtc.UtcTicks) { Rights = rights };
    }

    /// <summary>The previous key stops working at once.</summary>
    public void UseKey(string hash, string ending, DateTimeOffset? expiresAtUtc)
    {
        (KeyHash, KeyEnding, ExpiresAtTicks) = (hash, ending, expiresAtUtc?.UtcTicks);
    }

    public bool IsExpired(DateTimeOffset nowUtc) => ExpiresAtTicks <= nowUtc.UtcTicks;
}

/// <summary>What a webhook can report. Names are part of the public contract.</summary>
public static class WebhookEvents
{
    public const string CaseCreated = "case.created";
    public const string CaseAssigned = "case.assigned";
    public const string CaseStatusChanged = "case.status_changed";
    public const string CasePriorityChanged = "case.priority_changed";
    public const string CaseTagsChanged = "case.tags_changed";
    public const string MessageAdded = "case.message_added";

    /// <summary>Sent by hand to try a webhook; cannot be chosen.</summary>
    public const string Test = "webhook.test";

    public static IReadOnlyList<string> All { get; } = [CaseCreated, CaseAssigned, CaseStatusChanged, CasePriorityChanged, CaseTagsChanged, MessageAdded];
}

/// <summary>An address of another system that receives support events (Phase 85).</summary>
public sealed class Webhook
{
    public const int NameMaxLength = 80;
    public const int AddressMaxLength = 1000;

    private Webhook(Guid id, Guid organizationId, string name, string address, string events, string protectedSecret, Guid createdByUserId, long createdAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        Name = name;
        Address = address;
        Events = events;
        ProtectedSecret = protectedSecret;
        CreatedByUserId = createdByUserId;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Name { get; private set; }

    public string Address { get; private set; }

    /// <summary>Chosen <see cref="WebhookEvents"/>, one per line.</summary>
    public string Events { get; private set; }

    public IReadOnlyList<string> EventList => Events.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Signs deliveries.</summary>
    public string ProtectedSecret { get; private set; }

    /// <summary>After a change of the secret, deliveries are signed with the old one too for a day.</summary>
    public string? ProtectedPreviousSecret { get; private set; }

    public long PreviousSecretUntilTicks { get; private set; }

    /// <summary>Switched off: nothing is recorded or sent.</summary>
    public bool IsActive { get; private set; } = true;

    public Guid CreatedByUserId { get; private set; }

    public long CreatedAtTicks { get; private set; }

    /// <summary>Failed attempts in a row; changed only in the database by the dispatcher.</summary>
    public int Failures { get; private set; }

    /// <summary>Not worked on before this time: a lease, or a pause after a failure.</summary>
    public long NotBeforeTicks { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public static Webhook Create(Guid id, Guid organizationId, string name, string address, IEnumerable<string>? events, string protectedSecret, Guid userId, DateTimeOffset nowUtc) =>
        new(id, organizationId, IntegrationName.Check(name, NameMaxLength), address, Join(events), protectedSecret, userId, nowUtc.UtcTicks);

    public void Change(string name, string address, IEnumerable<string>? events, bool active)
    {
        Name = IntegrationName.Check(name, NameMaxLength);
        Address = address;
        Events = Join(events);
        IsActive = active;
    }

    public void UseSecret(string protectedSecret, DateTimeOffset previousUntilUtc)
    {
        ProtectedPreviousSecret = ProtectedSecret;
        PreviousSecretUntilTicks = previousUntilUtc.UtcTicks;
        ProtectedSecret = protectedSecret;
    }

    private static string Join(IEnumerable<string>? events)
    {
        var chosen = (events ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (chosen.Count == 0 || chosen.Any(e => !WebhookEvents.All.Contains(e)))
        {
            throw new DomainRuleException("webhook_events_invalid", "Choose at least one known event.");
        }

        return string.Join('\n', WebhookEvents.All.Where(chosen.Contains));
    }
}

public enum WebhookDeliveryState
{
    Pending = 1,
    Delivered = 2,

    /// <summary>Given up after the last attempt; can be sent again by hand.</summary>
    Failed = 3,
}

/// <summary>One event for one webhook, with what happened to it. Changed only by conditional updates in the database.</summary>
public sealed class WebhookDelivery
{
    public const int ErrorMaxLength = 64;

    private WebhookDelivery(Guid id, Guid webhookId, Guid eventId, string eventType, string payload, long createdAtTicks)
    {
        Id = id;
        WebhookId = webhookId;
        EventId = eventId;
        EventType = eventType;
        Payload = payload;
        CreatedAtTicks = createdAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid WebhookId { get; private set; }

    /// <summary>The same for every attempt and when sent again, so the receiver can ignore repetitions.</summary>
    public Guid EventId { get; private set; }

    public string EventType { get; private set; }

    /// <summary>The JSON body, exactly as sent.</summary>
    public string Payload { get; private set; }

    public long CreatedAtTicks { get; private set; }

    public WebhookDeliveryState State { get; private set; } = WebhookDeliveryState.Pending;

    /// <summary>Attempts since it was created or last sent again by hand.</summary>
    public int Attempts { get; private set; }

    public long NextAttemptTicks { get; private set; }

    public long GiveUpAtTicks { get; private set; }

    public long? LastAttemptTicks { get; private set; }

    /// <summary>The HTTP status of the last answer; null when there was none.</summary>
    public int? LastStatus { get; private set; }

    public string? LastError { get; private set; }

    public static WebhookDelivery Create(Guid webhookId, Guid eventId, string eventType, string payload, DateTimeOffset nowUtc, TimeSpan window) =>
        new(Guid.CreateVersion7(nowUtc), webhookId, eventId, eventType, payload, nowUtc.UtcTicks)
        {
            NextAttemptTicks = nowUtc.UtcTicks,
            GiveUpAtTicks = (nowUtc + window).UtcTicks,
        };
}

/// <summary>
/// A support event, written in the same transaction as the change it reports, with the case as it was
/// then. The dispatcher turns it into deliveries and removes it.
/// </summary>
public sealed class SupportEventItem
{
    private SupportEventItem(Guid id, Guid organizationId, Guid conversationId, string type, long occurredAtTicks)
    {
        Id = id;
        OrganizationId = organizationId;
        ConversationId = conversationId;
        Type = type;
        OccurredAtTicks = occurredAtTicks;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid ConversationId { get; private set; }

    public string Type { get; private set; }

    public long OccurredAtTicks { get; private set; }

    public SupportStatus Status { get; private set; }

    public SupportPriority Priority { get; private set; }

    public string Tags { get; private set; } = string.Empty;

    public Guid? AssigneeId { get; private set; }

    public Guid? MessageId { get; private set; }

    public bool FromCustomer { get; private set; }

    public static SupportEventItem Record(string type, Conversation conversation, DateTimeOffset nowUtc, ConversationEvent? message = null)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        return new SupportEventItem(Guid.CreateVersion7(nowUtc), conversation.OrganizationId!.Value, conversation.Id, type, nowUtc.UtcTicks)
        {
            Status = conversation.SupportStatus ?? SupportStatus.Open,
            Priority = conversation.SupportPriority,
            Tags = conversation.SupportTags,
            AssigneeId = conversation.AssignedToUserId,
            MessageId = message?.Id,
            FromCustomer = message is not null && message.ActorUserId == conversation.CreatedByUserId,
        };
    }
}

internal static class IntegrationName
{
    public static string Check(string? value, int maxLength)
    {
        var name = string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length > 0 && name.Length <= maxLength && !name.Any(char.IsControl)
            ? name : throw new DomainRuleException("integration_name_invalid", $"Enter a name of at most {maxLength} characters.");
    }
}
