using Audorix.KnockTwice.Contracts.V1.Conversations;
using Audorix.KnockTwice.Contracts.V1.Users;

namespace Audorix.KnockTwice.Contracts.V1.Widgets;

/// <summary>A website widget as its organization's managers see it. The signing secret is never included.</summary>
/// <param name="Position"><c>right</c> or <c>left</c>.</param>
/// <param name="DefaultLanguage"><c>auto</c>, <c>en</c> or <c>es</c>.</param>
/// <param name="AllowedOrigins">Exact origins allowed to embed the widget, e.g. <c>https://shop.example.org</c>.</param>
public sealed record WidgetResponse(
    Guid Id,
    Guid OrganizationId,
    string Name,
    string Title,
    string? WelcomeMessage,
    string AccentColor,
    string Position,
    string DefaultLanguage,
    bool AllowAnonymous,
    bool Enabled,
    IReadOnlyList<string> AllowedOrigins,
    IReadOnlyList<UserSummaryResponse> Responders,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    WidgetBusinessHoursResponse? BusinessHours = null,
    IReadOnlyList<WidgetInstallationResponse>? Installations = null,
    string? InboundEmail = null);

/// <summary>
/// Phase 57, install check: the widget loaded on this allowed website (reported by the visitor's
/// browser when the chat loads; refreshed every few minutes). Allowed origins not listed were not seen yet.
/// </summary>
public sealed record WidgetInstallationResponse(string Origin, DateTimeOffset FirstSeenAtUtc, DateTimeOffset LastSeenAtUtc);

/// <summary>
/// Phase 60: one of a signed-in visitor's cases. <paramref name="Title"/> is their first message
/// (shortened); <paramref name="Current"/> is the case the chat shows; <paramref name="CanResume"/> is
/// false for cases resolved longer ago than the resume window (read-only).
/// </summary>
public sealed record VisitorCaseSummaryResponse(
    Guid ConversationId, long? CaseNumber, string Status, string? Title, DateTimeOffset CreatedAtUtc, DateTimeOffset LastActivityAtUtc, bool Current, bool CanResume);

/// <summary>Phase 57: language of the test visitor (<c>en</c> or <c>es</c>).</summary>
public sealed record WidgetTestSessionRequest(string? Language);

/// <summary>One open day (Phase 56). <paramref name="Day"/>: <c>monday</c> … <c>sunday</c>; times <c>HH:mm</c> (<c>24:00</c> closes at midnight).</summary>
public sealed record WidgetBusinessDay(string Day, string Opens, string Closes);

/// <summary>
/// When the widget's team answers (Phase 56). <paramref name="Enabled"/> false: at any time.
/// <paramref name="TimeZone"/>: IANA id such as <c>Europe/Madrid</c>. Days not listed are closed.
/// </summary>
public sealed record WidgetBusinessHoursResponse(bool Enabled, string TimeZone, IReadOnlyList<WidgetBusinessDay> Days);

/// <summary>Phase 56. <paramref name="Enabled"/> false removes the hours (the time zone is kept when given).</summary>
public sealed record WidgetBusinessHoursRequest(bool Enabled, string? TimeZone, IReadOnlyList<WidgetBusinessDay>? Days);

/// <summary>Returned once when a widget is created or its secret replaced. Store the secret on your server only.</summary>
public sealed record WidgetSecretResponse(WidgetResponse Widget, string SigningSecret);

public sealed record CreateWidgetRequest(string? Name);

/// <summary>Null fields stay unchanged.</summary>
public sealed record UpdateWidgetRequest(
    string? Name,
    string? Title,
    string? WelcomeMessage,
    string? AccentColor,
    string? Position,
    string? DefaultLanguage,
    bool? AllowAnonymous,
    IReadOnlyList<string>? AllowedOrigins,
    bool? Enabled,
    IReadOnlyList<Guid>? ResponderIds,
    WidgetBusinessHoursRequest? BusinessHours = null,
    string? InboundEmail = null);

/// <summary>Public widget configuration for the embedded chat. Contains no secrets.</summary>
/// <param name="Open">Phase 56: inside business hours (always true without them).</param>
/// <param name="OpensAtUtc">Phase 56: the next opening while closed.</param>
/// <param name="BrandingRemoved">A branding removal key covers this installation: hide the copyright notice.</param>
public sealed record WidgetConfigResponse(
    Guid Id, string Title, string? WelcomeMessage, string AccentColor, string Position, string DefaultLanguage, bool AllowAnonymous, long MaxFileSize,
    bool Open = true, DateTimeOffset? OpensAtUtc = null, bool BrandingRemoved = false);

/// <summary>
/// The visitor's case (Phase 56). <paramref name="CaseNumber"/>: shown as <c>#1042</c>.
/// <paramref name="Status"/>: <c>open</c>, <c>pending</c> or <c>closed</c>. <paramref name="QueuePosition"/>:
/// while waiting for an agent, 1 for the next to be assigned. <paramref name="ReplyEmail"/>: where the
/// visitor asked to be answered by email.
/// </summary>
public sealed record VisitorCaseResponse(long? CaseNumber, string Status, UserSummaryResponse? AssignedTo, int? QueuePosition, string? ReplyEmail);

/// <summary>Phase 56: an address to be answered at by email; null or empty removes it.</summary>
public sealed record VisitorReplyEmailRequest(string? Email);

/// <summary>Origins allowed to frame the widget (used by the web server for <c>frame-ancestors</c>).</summary>
public sealed record WidgetFramePolicyResponse(IReadOnlyList<string> FrameAncestors);

/// <param name="IdentityToken">A JWT your server signed with the widget's secret (HS256; sub, name, email, aud = widget id, iat, exp). Omit for an anonymous visitor.</param>
/// <param name="ParentOrigin">The origin of the page embedding the widget, as the browser reports it to the frame.</param>
public sealed record VisitorSessionRequest(string? IdentityToken, string? ParentOrigin, string? Language);

/// <summary>A visitor session. Send <paramref name="Token"/> as <c>Authorization: Bearer</c>.</summary>
public sealed record VisitorSessionResponse(string Token, DateTimeOffset ExpiresAtUtc, Guid VisitorId, string DisplayName, bool Identified);

/// <summary>The visitor's conversation: history (ascending), who answers, and the visitor's read position.</summary>
public sealed record VisitorConversationResponse(
    Guid? ConversationId,
    Guid VisitorUserId,
    IReadOnlyList<ConversationEntryResponse> Items,
    string? NextCursor,
    bool HasMore,
    IReadOnlyList<UserSummaryResponse> Responders,
    long LastReadSequence,
    VisitorCaseResponse? Case = null);

public sealed record VisitorMessageRequest(string? ClientMessageId, string? Body, IReadOnlyList<Guid>? AttachmentIds);
