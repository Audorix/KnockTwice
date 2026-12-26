namespace Audorix.KnockTwice.Contracts.V1.Ai;

/// <summary>What an organization's AI settings say for one capability (Phase 88). Never contains the key.</summary>
/// <param name="Capability"><c>translation</c> or <c>speech</c>.</param>
/// <param name="Source"><c>off</c>, <c>own</c> or <c>shared</c>.</param>
/// <param name="CanChange">Only owners can.</param>
/// <param name="Provider">For an own provider: <c>OpenAICompatible</c> or <c>Anthropic</c>.</param>
/// <param name="HasKey">A key is saved.</param>
/// <param name="Receiver">Who receives the text; null while it is off or cannot be used.</param>
/// <param name="Offered">The installation's provider, when its administrators offer it.</param>
/// <param name="Error">Why the last request failed.</param>
/// <param name="Usage">The current month first, then earlier months with usage.</param>
/// <param name="SupportCases">Support cases are translated both ways (Phase 90).</param>
/// <param name="MonthlyMinuteLimit">For <c>speech</c>, instead of the limit in tokens.</param>
/// <param name="VoiceNotes">For <c>speech</c>: members may have voice notes turned into text (Phase 92).</param>
public sealed record AiCapabilityResponse(
    string Capability,
    string Source,
    bool CanChange,
    string? Provider,
    string? Endpoint,
    string? Model,
    bool HasKey,
    long? MonthlyTokenLimit,
    AiReceiverResponse? Receiver,
    AiReceiverResponse? Offered,
    string? Error,
    IReadOnlyList<AiUsageResponse> Usage,
    bool SupportCases = false,
    long? MonthlyMinuteLimit = null,
    bool VoiceNotes = false);

/// <param name="Provider"><c>OpenAICompatible</c>, <c>Ollama</c> or <c>Anthropic</c>.</param>
/// <param name="Host">The server that receives the text; null inside the installation's own network.</param>
/// <param name="Local">The text stays in the installation's own network.</param>
public sealed record AiReceiverResponse(string Provider, string? Host, bool Local, bool Shared);

/// <param name="Month">For example <c>2026-12</c> (UTC).</param>
/// <param name="AudioSeconds">For <c>speech</c>, instead of tokens.</param>
public sealed record AiUsageResponse(string Month, long InputTokens, long OutputTokens, long Requests, long AudioSeconds = 0);

/// <param name="Source"><c>own</c> or <c>shared</c>. The next four are for an own provider.</param>
/// <param name="Endpoint">Not needed for <c>Anthropic</c>.</param>
/// <param name="Key">Not needed again for the same provider at the same address.</param>
public sealed record SetAiCapabilityRequest(string? Source, string? Provider, string? Endpoint, string? Model, string? Key, long? MonthlyTokenLimit, long? MonthlyMinuteLimit = null);

/// <summary>An owner's try-out of speech-to-text (Phase 91); null when there is none.</summary>
public sealed record SpeechTrialResponse(AiJobResponse? Trial);

/// <summary>Work that waits for an AI provider.</summary>
/// <param name="State"><c>waiting</c>, <c>running</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="NextAttemptAt">While it waits after a failed attempt.</param>
/// <param name="Error">Why the last attempt failed, or why it was stopped (<c>ai_off</c>).</param>
/// <param name="Text">What was said. Empty when nobody speaks.</param>
public sealed record AiJobResponse(
    Guid Id, string State, int AudioSeconds, int Attempts, int MaxAttempts, DateTimeOffset RequestedAt, DateTimeOffset? NextAttemptAt, DateTimeOffset? FinishedAt, string? Error, string? Text);

public sealed record SetVoiceNotesRequest(bool Allowed);

/// <summary>Whether the caller can have voice notes of a conversation turned into text (Phase 92).</summary>
/// <param name="Reason">When not: an error code such as <c>ai_off</c> or <c>ai_limit_reached</c>, or <c>ai_not_allowed</c>.</param>
/// <param name="Receiver">Who receives the recordings.</param>
public sealed record TranscriptionAvailabilityResponse(bool Available, string? Reason, AiReceiverResponse? Receiver);

/// <summary>A voice note as text (Phase 92).</summary>
/// <param name="State"><c>none</c>, <c>waiting</c>, <c>running</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="Text">When it is done; empty when nobody speaks.</param>
/// <param name="NextAttemptAt">While it waits after a failed attempt.</param>
/// <param name="CanCancel">Only whoever asked can.</param>
public sealed record TranscriptResponse(string State, string? Text, string? Error, DateTimeOffset? NextAttemptAt, bool CanCancel);

/// <summary>Whether messages of a conversation can be translated.</summary>
/// <param name="Reason">When not: an error code such as <c>ai_off</c> or <c>ai_limit_reached</c>, or <c>ai_not_allowed</c>.</param>
/// <param name="Automatic">The caller has the conversation translated as they read it (Phase 89).</param>
/// <param name="Support">Null everywhere else.</param>
public sealed record TranslationAvailabilityResponse(bool Available, string? Reason, AiReceiverResponse? Receiver, bool Automatic = false, SupportTranslationResponse? Support = null);

/// <summary>In a support case of an organization that has cases translated (Phase 90).</summary>
/// <param name="CustomerLanguage">Null until it is recognized or chosen.</param>
public sealed record SupportTranslationResponse(string? CustomerLanguage);

public sealed record SetSupportTranslationRequest(bool Enabled);

public sealed record SetCustomerLanguageRequest(string? Language);

public sealed record TranslateTextRequest(string? Text, string? TargetLanguage);

/// <summary>What the agent wrote before it was translated and sent.</summary>
public sealed record OriginalReplyResponse(Guid MessageId, string Text);

public sealed record SetAutomaticTranslationRequest(bool Automatic);
