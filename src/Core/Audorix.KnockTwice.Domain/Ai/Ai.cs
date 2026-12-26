namespace Audorix.KnockTwice.Domain.Ai;

/// <summary>What AI is used for (Phase 88). Each has its own provider, model, limit and usage.</summary>
public enum AiCapability
{
    Translation = 1,

    /// <summary>Speech to text (Phase 91). Its limit and usage count seconds of audio instead of tokens.</summary>
    Speech = 2,
}

/// <summary>Whose provider an organization uses. Without a setting, a capability is off.</summary>
public enum AiSource
{
    Own = 1,

    /// <summary>The installation's provider, where its administrators offer it.</summary>
    Shared = 2,
}

public static class AiProviderKinds
{
    public const string OpenAiCompatible = "OpenAICompatible";
    public const string Ollama = "Ollama";
    public const string Anthropic = "Anthropic";
}

/// <summary>An organization's decision to use AI for one capability (Phase 88, ADR-052).</summary>
public sealed class AiSetting
{
    public const int EndpointMaxLength = 500;
    public const int ModelMaxLength = 200;
    public const int KeyMaxLength = 1024;
    public const long MinLimit = 1000;
    public const long MaxLimit = 1_000_000_000_000;

    /// <summary>For speech, in minutes.</summary>
    public const long MaxMinutes = 10_000_000;

    private AiSetting(Guid organizationId, AiCapability capability)
    {
        OrganizationId = organizationId;
        Capability = capability;
    }

    public Guid OrganizationId { get; private set; }

    public AiCapability Capability { get; private set; }

    public AiSource Source { get; private set; }

    /// <summary>One of <see cref="AiProviderKinds"/>; null for the installation's provider, like the next three.</summary>
    public string? Provider { get; private set; }

    public string? Endpoint { get; private set; }

    public string? Model { get; private set; }

    public string? ProtectedKey { get; private set; }

    /// <summary>Tokens per calendar month (UTC), sent and received together. For speech: seconds of audio.</summary>
    public long MonthlyTokenLimit { get; private set; }

    /// <summary>Support cases are translated both ways (Phase 90). A decision of its own; stays when the provider changes.</summary>
    public bool SupportCases { get; private set; }

    public void TranslateSupportCases(bool enabled) => SupportCases = enabled;

    /// <summary>For speech: members may have voice notes turned into text (Phase 92). A decision of its own, too.</summary>
    public bool VoiceNotes { get; private set; }

    public void AllowVoiceNotes(bool allowed) => VoiceNotes = allowed;

    /// <summary>Why the last request failed. Changed only in the database.</summary>
    public string? ErrorCode { get; private set; }

    public static AiSetting Create(Guid organizationId, AiCapability capability) => new(organizationId, capability);

    public void UseOwn(string provider, string endpoint, string model, string? protectedKey, long monthlyTokenLimit) =>
        (Source, Provider, Endpoint, Model, ProtectedKey, MonthlyTokenLimit, ErrorCode) = (AiSource.Own, provider, endpoint, model, protectedKey, monthlyTokenLimit, null);

    public void UseShared(long monthlyTokenLimit) =>
        (Source, Provider, Endpoint, Model, ProtectedKey, MonthlyTokenLimit, ErrorCode) = (AiSource.Shared, null, null, null, null, monthlyTokenLimit, null);
}

/// <summary>Tokens an organization used for a capability in one month. Changed only in the database.</summary>
public sealed class AiUsage
{
    private AiUsage(Guid organizationId, AiCapability capability, int month)
    {
        OrganizationId = organizationId;
        Capability = capability;
        Month = month;
    }

    public Guid OrganizationId { get; private set; }

    public AiCapability Capability { get; private set; }

    /// <summary>For example 202612 (UTC).</summary>
    public int Month { get; private set; }

    /// <summary>For speech: seconds of audio.</summary>
    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    /// <summary>Counted before a request is sent and exchanged for the real numbers afterwards.</summary>
    public long ReservedTokens { get; private set; }

    public long Requests { get; private set; }

    /// <summary>The highest share of the limit (80 or 100) owners were emailed about.</summary>
    public int WarnedPercent { get; private set; }

    public static AiUsage Start(Guid organizationId, AiCapability capability, int month) => new(organizationId, capability, month);

    public static int MonthOf(DateTimeOffset time) => (time.UtcDateTime.Year * 100) + time.UtcDateTime.Month;
}
