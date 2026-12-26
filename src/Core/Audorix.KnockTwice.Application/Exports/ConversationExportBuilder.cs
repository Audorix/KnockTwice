using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Application.Users;
using Audorix.KnockTwice.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Application.Exports;

/// <summary>
/// Builds the ZIP of one export (Phase 79): <c>conversation.json</c>, <c>conversation.html</c> and,
/// when asked for, <c>files/</c>. It reads with the rights of the person who asked, at the time of
/// building: only from their join, never the text or files of deleted messages. History is read in
/// pages and written to temporary files, so a long conversation does not fill the memory.
/// </summary>
public sealed class ConversationExportBuilder(
    IConversationExportStore store,
    ConversationService conversations,
    AttachmentService attachments,
    IUserDirectory directory,
    IAttachmentStorageProviderRegistry storage,
    IOptionsSnapshot<ExportSettings> settings,
    TimeProvider time)
{
    private const int PageSize = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // a file, never part of a page
    };

    public async Task<ExportResult> BuildAsync(ConversationExport export, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(export);
        var (conversation, me) = await conversations.RequireAccessAsync(export.UserId, export.ConversationId, cancellationToken).ConfigureAwait(false);
        var detail = await conversations.GetAsync(export.UserId, export.ConversationId, cancellationToken).ConfigureAwait(false);
        var title = conversation.Title ?? detail.Summary.Counterpart?.DisplayName ?? string.Empty;
        var exporter = (await directory.GetSummariesAsync([export.UserId], cancellationToken).ConfigureAwait(false)).GetValueOrDefault(export.UserId);

        var package = Temporary();
        await using var _1 = package.ConfigureAwait(false);
        var jsonFile = Temporary();
        await using var _2 = jsonFile.ConfigureAwait(false);
        var htmlFile = Temporary();
        await using var _3 = htmlFile.ConfigureAwait(false);

        int messages = 0, files = 0, skipped = 0;
        long fileBytes = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            var html = new ExportHtmlWriter(htmlFile, export, conversation.Type);
            await using var _4 = html.ConfigureAwait(false);
            var json = new Utf8JsonWriter(jsonFile, new JsonWriterOptions { Indented = true, Encoder = Json.Encoder });
            await using var _5 = json.ConfigureAwait(false);
            json.WriteStartObject();
            json.WriteString("format", "knocktwice.conversation-export");
            json.WriteNumber("version", 1);
            json.WriteString("exportedAtUtc", time.GetUtcNow().UtcDateTime);
            Write(json, "exportedBy", Person(exporter, export.UserId));
            Write(json, "conversation", new { id = conversation.Id, type = Snake(conversation.Type), title, conversation.Description });
            Write(json, "range", new { fromUtc = Utc(export.FromTicks), toUtc = Utc(export.ToTicks) });
            json.WriteBoolean("includesFiles", export.IncludeFiles);
            Write(json, "participants", detail.Participants.Select(p => new { id = p.User.Id, name = p.User.DisplayName, role = Snake(p.Participant.Role) }));
            json.WriteStartArray("entries");
            await html.BeginAsync(title, exporter?.DisplayName ?? string.Empty, time.GetUtcNow()).ConfigureAwait(false);

            var position = me.VisibleFromSequence - 1;
            while (true)
            {
                var page = await store.ListEntriesAsync(export.ConversationId, position, export.UpToSequence, export.FromTicks, export.ToTicks, PageSize, cancellationToken)
                    .ConfigureAwait(false);
                if (page.Count == 0)
                {
                    break;
                }

                position = page[^1].Sequence;
                var views = await conversations.DescribeAsync(page, cancellationToken).ConfigureAwait(false);
                var people = await directory.GetSummariesAsync(
                    views.SelectMany(v => v.Reactions ?? []).SelectMany(r => r.UserIds).Distinct().ToList(), cancellationToken).ConfigureAwait(false);
                foreach (var view in views)
                {
                    var exportedFiles = new List<ExportedFile>();
                    foreach (var file in view.Attachments ?? [])
                    {
                        string? path = null;
                        string? reason = null;
                        if (!export.IncludeFiles)
                        {
                            reason = "not_requested";
                        }
                        else if (fileBytes + file.Size > settings.Value.MaxFileBytes)
                        {
                            reason = "size_limit";
                            skipped++;
                        }
                        else if (await CopyFileAsync(zip, export.UserId, file, files + 1, cancellationToken).ConfigureAwait(false) is { } copied)
                        {
                            path = copied;
                            files++;
                            fileBytes += file.Size;
                        }
                        else
                        {
                            reason = "unavailable";
                            skipped++;
                        }

                        exportedFiles.Add(new ExportedFile(file.Id, file.FileName, file.ContentType, file.Size, path, reason));
                    }

                    if (view.Entry.IsMessage)
                    {
                        messages++;
                    }

                    JsonSerializer.Serialize(json, Entry(view, exportedFiles, people), Json);
                    await html.WriteAsync(view, exportedFiles).ConfigureAwait(false);
                }

                await json.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            json.WriteEndArray();
            json.WriteEndObject();
            await json.FlushAsync(cancellationToken).ConfigureAwait(false);
            await html.EndAsync().ConfigureAwait(false);
            await AddAsync(zip, "conversation.html", htmlFile, cancellationToken).ConfigureAwait(false);
            await AddAsync(zip, "conversation.json", jsonFile, cancellationToken).ConfigureAwait(false);
        }

        package.Position = 0;
        await storage.Resolve(export.StorageProvider).PutAsync(export.StorageKey, package, package.Length, "application/zip", cancellationToken).ConfigureAwait(false);
        return new ExportResult(package.Length, messages, files, skipped);
    }

    /// <summary>The path in the ZIP, or null when the file cannot be read any more (for example deleted a moment ago).</summary>
    private async Task<string?> CopyFileAsync(ZipArchive zip, Guid userId, AttachmentView file, int number, CancellationToken cancellationToken)
    {
        AttachmentContent content;
        try
        {
            content = await attachments.OpenAsync(userId, file.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (ResourceNotFoundException)
        {
            return null;
        }

        await using var _ = content.Content.ConfigureAwait(false);
        var path = $"files/{number:D4}-{SafeName(file.FileName)}";

        // Pictures, audio, video and documents are compressed already.
        var target = zip.CreateEntry(path, CompressionLevel.NoCompression).Open();
        await using var _2 = target.ConfigureAwait(false);
        await content.Content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>A name every system can unpack, and that can never point outside the folder.</summary>
    public static string SafeName(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var name = new string(fileName.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? '_' : c).ToArray()).Trim(' ', '.');
        if (name.Length > 100)
        {
            var extension = Path.GetExtension(name);
            extension = extension.Length > 10 ? string.Empty : extension;
            name = name[..(100 - extension.Length)] + extension;
        }

        return name.Length == 0 ? "file" : name;
    }

    private static async Task AddAsync(ZipArchive zip, string name, FileStream source, CancellationToken cancellationToken)
    {
        source.Position = 0;
        var target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        await using var _ = target.ConfigureAwait(false);
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
    }

    private static object Entry(HistoryEntryView view, List<ExportedFile> files, IReadOnlyDictionary<Guid, UserSummary> people)
    {
        var e = view.Entry;
        return new
        {
            e.Id,
            e.Sequence,
            kind = Snake(e.Kind),
            sentAtUtc = e.CreatedAtUtc.UtcDateTime,
            author = Person(view.Actor, e.ActorUserId),
            subject = e.SubjectUserId is { } s ? Person(view.Subject, s) : null,
            e.Text,
            e.Body,
            e.TranslatedTo,
            original = e.OriginalBody,
            editedAtUtc = e.EditedAtUtc?.UtcDateTime,
            deletedAtUtc = e.DeletedAtUtc?.UtcDateTime,
            threadRootId = e.ThreadRootId,
            replyTo = view.ReplyTo is { } r ? new { r.Id, author = r.Author?.DisplayName, r.Excerpt, r.Deleted } : null,
            forwardedFrom = view.ForwardedFrom?.DisplayName,
            e.ImportedFrom,
            documents = e.DocumentsJson is null ? null : e.Documents.Select(d => new { d.Provider, d.Name, d.ContentType, d.Url }),
            mentions = view.Mentions is { } m ? new { m.UserIds, m.Everyone, m.Here } : null,
            reactions = view.Reactions?.Select(x => new { x.Emoji, people = x.UserIds.Select(id => Person(people.GetValueOrDefault(id), id)) }),
            files = files.Count == 0 ? null : files,
        };
    }

    private static object Person(UserSummary? person, Guid id) => new { id, name = person?.DisplayName };

    private static void Write(Utf8JsonWriter json, string name, object value)
    {
        json.WritePropertyName(name);
        JsonSerializer.Serialize(json, value, Json);
    }

    internal static string Snake<T>(T value)
        where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    private static DateTime? Utc(long? ticks) => ticks is { } t ? new DateTime(t, DateTimeKind.Utc) : null;

    private static FileStream Temporary() =>
        new(Path.Combine(Path.GetTempPath(), "chatx-export-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);
}

/// <param name="Path">Where it is in the ZIP; null when it was left out.</param>
/// <param name="NotIncluded"><c>not_requested</c>, <c>size_limit</c> or <c>unavailable</c>.</param>
public sealed record ExportedFile(Guid Id, string Name, string ContentType, long Size, string? Path, string? NotIncluded);
