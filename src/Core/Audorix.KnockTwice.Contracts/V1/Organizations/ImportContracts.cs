namespace Audorix.KnockTwice.Contracts.V1.Organizations;

/// <param name="MaxFileBytes">Largest export file; 0 = importing is turned off.</param>
/// <param name="MessageRetentionDays">Messages older than this are deleted by the installation's retention (0 = kept); older imported ones too.</param>
public sealed record ImportsResponse(long MaxFileBytes, int MessageRetentionDays, IReadOnlyList<ImportResponse> Items);

/// <param name="Status"><c>checking</c>, <c>checked</c>, <c>importing</c>, <c>completed</c> or <c>failed</c>.</param>
/// <param name="CanRetry">A failed import that can continue where it stopped.</param>
/// <param name="ExpiresAtUtc">When an import that is not started or failed is erased.</param>
public sealed record ImportResponse(
    Guid Id, string Source, string FileName, long Size, string Status, string? ErrorCode, bool CanRetry, int DoneMessages, int TotalMessages,
    DateTimeOffset CreatedAtUtc, DateTimeOffset? CompletedAtUtc, DateTimeOffset? ExpiresAtUtc, ImportReportResponse? Report);

/// <param name="Unmatched">Names of authors who are not members here (at most 1,000).</param>
/// <param name="Skipped">Records left out, except joins and similar (at most 1,000; the counts per channel are complete).</param>
public sealed record ImportReportResponse(
    int People, int MatchedPeople, IReadOnlyList<string> Unmatched, int DirectConversations, IReadOnlyList<ImportChannelResponse> Channels,
    IReadOnlyList<ImportSkippedResponse> Skipped);

/// <param name="Skipped">Records left out, by reason: <c>system</c>, <c>deleted</c>, <c>empty</c>, <c>no_author</c>, <c>invalid</c>, <c>duplicate</c>, <c>file</c>, <c>unreadable</c>.</param>
/// <param name="State"><c>new</c>, <c>partial</c> (a retry continues it) or <c>imported</c>.</param>
/// <param name="ConversationId">The channel here, once it is complete.</param>
public sealed record ImportChannelResponse(
    string Id, string Name, bool Private, bool Archived, int Messages, DateTimeOffset? From, DateTimeOffset? To, int Reactions, IReadOnlyDictionary<string, int> Skipped,
    bool Selected, string State, Guid? ConversationId);

public sealed record ImportSkippedResponse(string Channel, DateTimeOffset? At, string Reason, string? Detail);

public sealed record StartImportRequest(Guid WorkspaceId, IReadOnlyList<string>? ChannelIds);
