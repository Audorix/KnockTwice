using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Audorix.KnockTwice.Application.Importing;

/// <summary>The file is not a readable Slack export; <see cref="Code"/> says why.</summary>
public sealed class ImportFileException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed record SlackPerson(string Id, string Name, string? Email);

public sealed record SlackChannel(string Id, string Name, bool Private, bool Archived, string? Description, DateTimeOffset? CreatedAtUtc, IReadOnlyList<string> Members);

/// <param name="Position">The time in microseconds; unique and rising within a channel.</param>
/// <param name="AuthorKey">A Slack user id, or <c>bot:…</c> for apps.</param>
/// <param name="Files">Names of attached files: Slack exports hold only links to them.</param>
public sealed record SlackMessage(
    long Position, string AuthorKey, string AuthorName, string Text, long? ThreadPosition, bool Broadcast, long? EditedPosition,
    IReadOnlyList<string> Files, int Reactions);

/// <param name="Reason"><c>system</c>, <c>deleted</c>, <c>empty</c>, <c>no_author</c>, <c>invalid</c>, <c>duplicate</c>, <c>file</c> or <c>unreadable</c>.</param>
public sealed record SlackSkip(DateTimeOffset? At, string Reason, string? Detail);

/// <summary>Either a message to import or a record that is left out.</summary>
public sealed record SlackRecord(SlackMessage? Message, SlackSkip? Skipped);

/// <summary>
/// Reads the ZIP a Slack workspace owner downloads. The dry run and the import use the same reader,
/// so the report says exactly what the import does. Nothing is unpacked to disk and sizes are
/// limited, because the file comes from outside.
/// </summary>
public sealed class SlackExport : IDisposable
{
    public const int MaxMessageLength = 20000;
    private const long MaxFileLength = 128L * 1024 * 1024;
    private const int MaxEntries = 500_000;
    private const long MaxTotalLength = 20L * 1024 * 1024 * 1024;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 128, AllowTrailingCommas = true };

    private readonly ZipArchive _zip;
    private readonly Dictionary<string, List<ZipArchiveEntry>> _days;

    private SlackExport(ZipArchive zip)
    {
        _zip = zip;
        _days = zip.Entries
            .Where(e => e.FullName.Count(c => c == '/') == 1 && e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.FullName[..e.FullName.IndexOf('/', StringComparison.Ordinal)], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.Name, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, SlackPerson> People { get; private set; } = new Dictionary<string, SlackPerson>();

    public IReadOnlyList<SlackChannel> Channels { get; private set; } = [];

    /// <summary>Direct and group messages in the file; they are never imported.</summary>
    public int DirectConversations { get; private set; }

    public static async Task<SlackExport> OpenAsync(Stream file, CancellationToken cancellationToken)
    {
        ZipArchive? zip = null;
        try
        {
            zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count > MaxEntries || zip.Entries.Sum(e => (decimal)e.Length) > MaxTotalLength)
            {
                throw new ImportFileException("import_too_many_files");
            }

            var export = new SlackExport(zip);
            var users = await export.ReadAsync("users.json", required: true, cancellationToken).ConfigureAwait(false);
            var channels = await export.ReadAsync("channels.json", required: true, cancellationToken).ConfigureAwait(false);
            var groups = await export.ReadAsync("groups.json", required: false, cancellationToken).ConfigureAwait(false);
            export.People = users.Select(Person).OfType<SlackPerson>().DistinctBy(p => p.Id).ToDictionary(p => p.Id, StringComparer.Ordinal);
            export.Channels = channels.Select(c => Channel(c, false)).Concat(groups.Select(g => Channel(g, true))).OfType<SlackChannel>().DistinctBy(c => c.Id).ToList();
            export.DirectConversations = (await export.ReadAsync("dms.json", required: false, cancellationToken).ConfigureAwait(false)).Count
                + (await export.ReadAsync("mpims.json", required: false, cancellationToken).ConfigureAwait(false)).Count;
            return export;
        }
        catch (InvalidDataException)
        {
            zip?.Dispose();
            throw new ImportFileException("import_not_slack_export");
        }
        catch
        {
            zip?.Dispose();
            throw;
        }
    }

    /// <summary>The channel's records in time order, one day file at a time.</summary>
    public async IAsyncEnumerable<SlackRecord> ReadChannelAsync(
        SlackChannel channel, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        long last = 0;
        var latest = (DateTimeOffset.UtcNow.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;
        foreach (var day in _days.GetValueOrDefault(channel.Name) ?? [])
        {
            IReadOnlyList<JsonElement>? items = null;
            try
            {
                items = await ReadAsync(day, cancellationToken).ConfigureAwait(false);
            }
            catch (ImportFileException)
            {
                // One damaged day does not stop the rest; the report names it.
            }

            if (items is null)
            {
                yield return new SlackRecord(null, new SlackSkip(null, "unreadable", day.FullName));
                continue;
            }

            foreach (var (item, position) in items.Select(i => (i, Position: Position(Text(i, "ts")))).OrderBy(i => i.Position ?? 0))
            {
                var at = position is { } p ? At(p) : (DateTimeOffset?)null;
                if (position is null || position > latest)
                {
                    yield return new SlackRecord(null, new SlackSkip(null, "invalid", Text(item, "ts")));
                    continue;
                }

                if (position <= last)
                {
                    yield return new SlackRecord(null, new SlackSkip(at, "duplicate", null));
                    continue;
                }

                last = position.Value;
                var record = Read(item, position.Value);
                yield return record;
                foreach (var file in record.Message?.Files ?? [])
                {
                    yield return new SlackRecord(null, new SlackSkip(at, "file", file));
                }
            }
        }
    }

    public static DateTimeOffset At(long position) => DateTimeOffset.UnixEpoch.AddTicks(position * 10);

    public void Dispose() => _zip.Dispose();

    private SlackRecord Read(JsonElement item, long position)
    {
        SlackRecord Skip(string reason, string? detail = null) => new(null, new SlackSkip(At(position), reason, detail));

        var subtype = Text(item, "subtype");
        if (subtype == "tombstone")
        {
            return Skip("deleted");
        }

        if (Text(item, "type") is not (null or "message") || subtype is not (null or "thread_broadcast" or "me_message" or "bot_message" or "file_share")
            || (item.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.True))
        {
            return Skip("system", subtype);
        }

        var profile = Object(item, "user_profile");
        var bot = Object(item, "bot_profile");
        string key;
        string? name;
        if (Text(item, "user") is { } user)
        {
            key = Clean(user, 80);
            name = People.GetValueOrDefault(user)?.Name ?? Text(profile, "display_name") ?? Text(profile, "real_name") ?? Text(item, "username") ?? Text(bot, "name");
        }
        else
        {
            name = Text(item, "username") ?? Text(bot, "name");
            if ((Text(item, "bot_id") ?? name) is not { } id)
            {
                return Skip("no_author");
            }

            key = "bot:" + Clean(id, 80);
        }

        var files = List(item, "files").Select(f => Text(f, "name") ?? Text(f, "title") ?? "file").Select(n => Clean(n, 200)).ToList();
        var text = SlackText.ToMarkdown(Text(item, "text") ?? string.Empty, id => People.GetValueOrDefault(id)?.Name).Trim();
        if (text.Length == 0)
        {
            text = string.Join('\n', List(item, "attachments")
                .Select(a => Text(a, "fallback") ?? Text(a, "text") ?? Text(a, "title")).OfType<string>()
                .Select(a => SlackText.ToMarkdown(a, id => People.GetValueOrDefault(id)?.Name).Trim())).Trim();
        }

        text = string.Join('\n', files.Select(f => "📎 " + f).Prepend(text).Where(t => t.Length > 0));
        text = new string(text.Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray());
        if (text.Trim().Length == 0)
        {
            return Skip("empty");
        }

        var thread = Position(Text(item, "thread_ts"));
        return new SlackRecord(new SlackMessage(position, key, Clean(name ?? key, 80), text, thread == position ? null : thread, subtype == "thread_broadcast",
            Position(Text(Object(item, "edited"), "ts")), files, List(item, "reactions").Count), null);
    }

    private static SlackPerson? Person(JsonElement item)
    {
        if (Text(item, "id") is not { } id)
        {
            return null;
        }

        var profile = Object(item, "profile");
        var name = Text(profile, "display_name") ?? Text(profile, "real_name") ?? Text(item, "real_name") ?? Text(item, "name") ?? id;
        return new SlackPerson(id, Clean(name, 80), Text(profile, "email"));
    }

    private static SlackChannel? Channel(JsonElement item, bool isPrivate)
    {
        if (Text(item, "id") is not { Length: <= 40 } id || Text(item, "name") is not { } name)
        {
            return null;
        }

        var created = item.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt64(out var seconds) && seconds is > 0 and < 4102444800
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : (DateTimeOffset?)null;
        var description = Text(Object(item, "purpose"), "value") ?? Text(Object(item, "topic"), "value");
        return new SlackChannel(id, name, isPrivate, item.TryGetProperty("is_archived", out var a) && a.ValueKind == JsonValueKind.True,
            description, created, Strings(item, "members"));
    }

    private async Task<IReadOnlyList<JsonElement>> ReadAsync(string name, bool required, CancellationToken cancellationToken)
    {
        var entry = _zip.GetEntry(name);
        return entry is null
            ? required ? throw new ImportFileException("import_not_slack_export") : []
            : await ReadAsync(entry, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<JsonElement>> ReadAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > MaxFileLength)
        {
            throw new ImportFileException("import_file_unreadable");
        }

        try
        {
            // The declared size can be wrong: count what really comes out.
            using var content = new MemoryStream();
            var source = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var _ = source.ConfigureAwait(false);
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (content.Length + read > MaxFileLength)
                {
                    throw new ImportFileException("import_file_unreadable");
                }

                content.Write(buffer, 0, read);
            }

            content.Position = 0;
            using var document = JsonDocument.Parse(content, Options);
            return document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Select(i => i.Clone()).ToList()
                : throw new ImportFileException("import_file_unreadable");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new ImportFileException("import_file_unreadable");
        }
    }

    /// <summary>"1616161616.000200" in microseconds; exact, unlike a floating point number.</summary>
    private static long? Position(string? ts)
    {
        var parts = ts?.Split('.');
        return parts is { Length: 1 or 2 } && parts[0].Length is > 0 and <= 11 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? parts.Length == 1 ? seconds * 1_000_000
                : parts[1].Length is > 0 and <= 6 && long.TryParse(parts[1].PadRight(6, '0'), NumberStyles.None, CultureInfo.InvariantCulture, out var micros)
                    ? (seconds * 1_000_000) + micros
                    : null
            : null;
    }

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString() is { } text && text.Trim().Length > 0 ? text : null;

    private static JsonElement Object(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static List<JsonElement> List(JsonElement item, string name) =>
        Object(item, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).ToList() : [];

    private static List<string> Strings(JsonElement item, string name) =>
        Object(item, name) is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!).ToList()
            : [];

    private static string Clean(string value, int maxLength)
    {
        var text = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        text = text.Length > maxLength ? text[..maxLength].Trim() : text;
        return text.Length == 0 ? "?" : text;
    }
}
