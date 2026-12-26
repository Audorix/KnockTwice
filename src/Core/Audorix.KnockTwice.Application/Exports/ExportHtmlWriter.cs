using System.Globalization;
using System.Net;
using System.Text;
using Audorix.KnockTwice.Application.Conversations;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Exports;

/// <summary>
/// The readable page of an export: one file without scripts or outside content. Everything people
/// wrote is encoded as text; a content policy in the page blocks the rest.
/// </summary>
internal sealed class ExportHtmlWriter(Stream target, ConversationExport export, ConversationType type) : IAsyncDisposable
{
    private const string Styles = """
        body{font:16px/1.5 system-ui,sans-serif;max-width:46rem;margin:2rem auto;padding:0 1rem;color:#1c2430;background:#fff}
        header{border-bottom:1px solid #d5dbe3;margin-bottom:1rem}
        h2{font-size:.9rem;color:#566373;text-align:center;margin:1.5rem 0 .5rem}
        article{margin:.75rem 0;padding:.6rem .8rem;background:#f3f6f9;border-radius:.6rem}
        article.reply{margin-left:2rem}
        .meta,.event{color:#566373;font-size:.85rem}
        .event{text-align:center}
        .text{white-space:pre-wrap;overflow-wrap:anywhere;margin:.25rem 0}
        blockquote{margin:.25rem 0;padding-left:.6rem;border-left:3px solid #b6c1ce;color:#566373}
        ul{margin:.25rem 0;padding-left:1.2rem}
        @media (prefers-color-scheme:dark){body{background:#1b2129;color:#e6ebf1}article{background:#262e38}.meta,.event,h2,blockquote{color:#a4b0bd}a{color:#5cc8bd}}
        """;

    private readonly StreamWriter _out = new(target, new UTF8Encoding(false), 16384, leaveOpen: true);
    private readonly bool _es = export.Language == "es";
    private readonly CultureInfo _culture = CultureInfo.GetCultureInfo(export.Language == "es" ? "es" : "en-US");
    private readonly TimeZoneInfo _zone = TimeZoneInfo.TryFindSystemTimeZoneById(export.TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
    private DateOnly? _day;

    public async Task BeginAsync(string title, string exporter, DateTimeOffset now)
    {
        var heading = title.Length == 0 ? T("Conversation", "Conversación") : title;
        var range = (export.FromTicks, export.ToTicks) switch
        {
            (null, null) => T("Everything up to the export", "Todo hasta la exportación"),
            ({ } f, null) => T("From ", "Desde ") + Time(f),
            (null, { } t) => T("Before ", "Antes de ") + Time(t),
            ({ } f, { } t) => $"{Time(f)} – {Time(t)}",
        };
        await _out.WriteAsync($$"""
            <!DOCTYPE html>
            <html lang="{{export.Language}}">
            <head>
            <meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{E(heading)}}</title>
            <style>
            {{Styles}}
            </style>
            </head>
            <body>
            <header>
            <h1>{{E(heading)}}</h1>
            <p class="meta">{{E(range)}}<br>{{E(T("Exported by ", "Exportado por ") + exporter + " · " + Time(now.UtcTicks))}}<br>{{E(T("Times are in ", "Las horas están en ") + _zone.Id)}}</p>
            </header>
            <main>

            """).ConfigureAwait(false);
    }

    public async Task WriteAsync(HistoryEntryView view, IReadOnlyList<ExportedFile> files)
    {
        var e = view.Entry;
        var local = TimeZoneInfo.ConvertTime(e.CreatedAtUtc, _zone);
        var day = DateOnly.FromDateTime(local.DateTime);
        if (_day != day)
        {
            _day = day;
            await _out.WriteLineAsync($"<h2>{E(day.ToString("D", _culture))}</h2>").ConfigureAwait(false);
        }

        var clock = E(local.ToString("t", _culture));
        if (!e.IsMessage)
        {
            await _out.WriteLineAsync($"<p class=\"event\">{E(Describe(view))} · {clock}</p>").ConfigureAwait(false);
            return;
        }

        await _out.WriteLineAsync(e.IsThreadReply ? "<article class=\"reply\">" : "<article>").ConfigureAwait(false);
        var marks = (e.IsThreadReply ? " · " + T("reply in a thread", "respuesta en un hilo") : string.Empty)
            + (e.ImportedFrom is not null ? " · " + T("imported", "importado") : string.Empty)
            + (e.EditedAtUtc is not null && !e.IsDeleted ? " · " + T("edited", "editado") : string.Empty);
        await _out.WriteLineAsync($"<div class=\"meta\"><strong>{E(Name(view.Actor?.DisplayName))}</strong> · {clock}{E(marks)}</div>").ConfigureAwait(false);
        if (view.ForwardedFrom is { } from)
        {
            await _out.WriteLineAsync($"<div class=\"meta\">{E(T("Forwarded from ", "Reenviado de ") + from.DisplayName)}</div>").ConfigureAwait(false);
        }

        if (view.ReplyTo is { } reply)
        {
            var quote = reply.Deleted ? T("Deleted message", "Mensaje eliminado") : reply.Excerpt ?? string.Empty;
            await _out.WriteLineAsync($"<blockquote>{E(Name(reply.Author?.DisplayName))}: {E(quote)}</blockquote>").ConfigureAwait(false);
        }

        if (e.IsDeleted)
        {
            await _out.WriteLineAsync($"<p class=\"text\"><em>{E(T("This message was deleted.", "Este mensaje se eliminó."))}</em></p>").ConfigureAwait(false);
        }
        else if (!string.IsNullOrEmpty(e.Body))
        {
            await _out.WriteLineAsync($"<p class=\"text\">{E(e.Body)}</p>").ConfigureAwait(false);
            if (e.OriginalBody is { } original)
            {
                await _out.WriteLineAsync($"<div class=\"meta\">{E(T("Sent as a translation. Written as:", "Enviado traducido. Escrito como:"))}</div><p class=\"text\">{E(original)}</p>").ConfigureAwait(false);
            }
        }

        if (files.Count > 0)
        {
            await _out.WriteLineAsync("<ul>").ConfigureAwait(false);
            foreach (var file in files)
            {
                var line = file.Path is { } path
                    ? $"<a href=\"{E(string.Join('/', path.Split('/').Select(Uri.EscapeDataString)))}\">{E(file.Name)}</a>"
                    : $"{E(file.Name)} <span class=\"meta\">({E(Reason(file.NotIncluded))})</span>";
                await _out.WriteLineAsync($"<li>{line}</li>").ConfigureAwait(false);
            }

            await _out.WriteLineAsync("</ul>").ConfigureAwait(false);
        }

        foreach (var document in e.Documents)
        {
            // Only https addresses are stored; the page itself loads nothing from them.
            await _out.WriteLineAsync($"<p class=\"text\">🔗 <a href=\"{E(document.Url)}\" rel=\"noreferrer noopener\">{E(document.Name)}</a></p>").ConfigureAwait(false);
        }

        if (view.Reactions is { Count: > 0 } reactions)
        {
            await _out.WriteLineAsync($"<div class=\"meta\">{E(string.Join("  ", reactions.Select(r => $"{r.Emoji} {r.UserIds.Count}")))}</div>").ConfigureAwait(false);
        }

        await _out.WriteLineAsync("</article>").ConfigureAwait(false);
    }

    public async Task EndAsync()
    {
        if (_day is null)
        {
            await _out.WriteLineAsync($"<p class=\"event\">{E(T("There is nothing in this period.", "No hay nada en este período."))}</p>").ConfigureAwait(false);
        }

        await _out.WriteLineAsync("</main>\n</body>\n</html>").ConfigureAwait(false);
        await _out.FlushAsync().ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _out.DisposeAsync();

    /// <summary>The same history lines as in the app, in the export's language.</summary>
    private string Describe(HistoryEntryView view)
    {
        var a = Name(view.Actor?.DisplayName);
        var s = Name(view.Subject?.DisplayName);
        var text = view.Entry.Text ?? string.Empty;
        var self = view.Entry.SubjectUserId == view.Entry.ActorUserId;
        return view.Entry.Kind switch
        {
            ConversationEventKind.Created when type is ConversationType.Group or ConversationType.Channel => T($"{a} created “{text}”", $"{a} creó «{text}»"),
            ConversationEventKind.Created => T($"{a} started the conversation", $"{a} inició la conversación"),
            ConversationEventKind.MemberAdded => self ? T($"{a} joined", $"{a} se unió") : T($"{a} added {s}", $"{a} agregó a {s}"),
            ConversationEventKind.MemberRemoved => T($"{a} removed {s}", $"{a} quitó a {s}"),
            ConversationEventKind.MemberLeft => text == "access_expired" ? T($"{a}'s access ended", $"El acceso de {a} terminó") : T($"{a} left", $"{a} salió"),
            ConversationEventKind.Renamed => T($"{a} renamed the conversation to “{text}”", $"{a} cambió el nombre a «{text}»"),
            ConversationEventKind.DescriptionChanged => T($"{a} changed the description", $"{a} cambió la descripción"),
            ConversationEventKind.RoleChanged => T($"{a} changed the role of {s}: {text}", $"{a} cambió el rol de {s}: {text}"),
            ConversationEventKind.Assigned => view.Entry.SubjectUserId is null ? T($"{a} removed the assignment", $"{a} quitó la asignación") : T($"Assigned to {s}", $"Asignada a {s}"),
            ConversationEventKind.StatusChanged => T($"{a} changed the status: {text}", $"{a} cambió el estado: {text}"),
            ConversationEventKind.VisibilityChanged => text == "private" ? T($"{a} made the channel private", $"{a} hizo privado el canal") : T($"{a} made the channel public", $"{a} hizo público el canal"),
            ConversationEventKind.Pinned => T($"{a} pinned a message", $"{a} fijó un mensaje"),
            ConversationEventKind.Archived => text == "restored" ? T($"{a} restored the channel", $"{a} restauró el canal") : T($"{a} archived the channel", $"{a} archivó el canal"),
            ConversationEventKind.HostChanged => T($"{s} is now the host", $"{s} es ahora responsable"),
            ConversationEventKind.Imported => T($"{a} imported this channel", $"{a} importó este canal"),
            ConversationEventKind.Exported => T($"{a} exported this conversation", $"{a} exportó esta conversación"),
            _ => view.Entry.Kind.ToString(),
        };
    }

    private string Reason(string? reason) => reason switch
    {
        "size_limit" => T("left out: size limit", "omitido: límite de tamaño"),
        "unavailable" => T("no longer available", "ya no está disponible"),
        _ => T("file not included", "archivo no incluido"),
    };

    private string Name(string? name) => name ?? T("Someone", "Alguien");

    private string Time(long ticks) => TimeZoneInfo.ConvertTime(new DateTimeOffset(ticks, TimeSpan.Zero), _zone).ToString("g", _culture);

    private string T(string english, string spanish) => _es ? spanish : english;

    private static string E(string text) => WebUtility.HtmlEncode(text);
}
