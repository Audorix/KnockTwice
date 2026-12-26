using System.Text.Json;

namespace Audorix.KnockTwice.Domain.Conversations;

/// <summary>
/// A document on a company drive that a message links to (Phase 81, ADR-045): name and type as they
/// were when it was linked, and where to open it. The file stays at its source with the source's
/// permissions; the link gives nobody access.
/// </summary>
public sealed record LinkedDocument(string Provider, string DriveId, string ItemId, string Name, string? ContentType, long? Size, string Url, Guid? CopyId = null)
{
    public const int MaxPerMessage = 10;

    internal static string? Write(IReadOnlyList<LinkedDocument> documents) => documents.Count == 0 ? null : JsonSerializer.Serialize(documents);

    internal static IReadOnlyList<LinkedDocument> Read(string? json) => json is null ? [] : JsonSerializer.Deserialize<List<LinkedDocument>>(json) ?? [];
}
