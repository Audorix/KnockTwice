using System.Text;
using System.Text.RegularExpressions;

namespace Audorix.KnockTwice.Application.Importing;

/// <summary>Turns Slack's message markup into the Markdown subset messages use here (ADR-033).</summary>
public static partial class SlackText
{
    /// <param name="nameOf">The display name of a Slack user id, or null.</param>
    public static string ToMarkdown(string text, Func<string, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(nameOf);
        var result = new StringBuilder(text.Length + 16);
        var position = 0;
        foreach (Match code in Code().Matches(text))
        {
            result.Append(Format(text[position..code.Index], nameOf));
            result.Append(Unescape(Token().Replace(code.Value, m => Reference(m.Groups[1].Value, nameOf, inCode: true))));
            position = code.Index + code.Length;
        }

        result.Append(Format(text[position..], nameOf));
        return result.ToString();
    }

    private static string Format(string text, Func<string, string?> nameOf)
    {
        // Links and mentions are set aside first, so that their text is not taken for formatting.
        var references = new List<string>();
        text = Token().Replace(text.Replace("\uE000", string.Empty, StringComparison.Ordinal), m =>
        {
            references.Add(Reference(m.Groups[1].Value, nameOf, inCode: false));
            return $"\uE000{references.Count - 1}\uE000";
        });
        text = Bold().Replace(text, "**$1**");
        text = Strike().Replace(text, "~~$1~~");
        return Unescape(Placeholder().Replace(text, m => references[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)]));
    }

    private static string Reference(string token, Func<string, string?> nameOf, bool inCode)
    {
        var separator = token.IndexOf('|', StringComparison.Ordinal);
        var target = separator < 0 ? token : token[..separator];
        var label = separator < 0 ? null : token[(separator + 1)..];
        switch (target[0])
        {
            case '@':
                return "@" + (nameOf(target[1..]) ?? label?.TrimStart('@') ?? target[1..]);
            case '#':
                return "#" + (string.IsNullOrEmpty(label) ? target[1..] : label.TrimStart('#'));
            case '!':
                return !string.IsNullOrEmpty(label) ? label : "@" + target[1..].Split('^')[0];
        }

        var address = target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? target[7..] : target;
        if (string.IsNullOrEmpty(label) || label == target || label == address || inCode)
        {
            return address;
        }

        return target.StartsWith("http", StringComparison.OrdinalIgnoreCase) && label.IndexOfAny(['[', ']', '\n']) < 0 && target.IndexOfAny([')', ' ']) < 0
            ? $"[{label}]({target})"
            : $"{label} ({address})";
    }

    /// <summary>Slack escapes exactly these three.</summary>
    private static string Unescape(string text) => text
        .Replace("&lt;", "<", StringComparison.Ordinal).Replace("&gt;", ">", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal);

    [GeneratedRegex("```.*?```|`[^`\n]+`", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Code();

    [GeneratedRegex("<([^<>\n]+)>", RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    [GeneratedRegex(@"(?<![\w*])\*(?!\s)([^*\n]+?)(?<!\s)\*(?![\w*])", RegexOptions.CultureInvariant)]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\w~])~(?!\s)([^~\n]+?)(?<!\s)~(?![\w~])", RegexOptions.CultureInvariant)]
    private static partial Regex Strike();

    [GeneratedRegex("\uE000(\\d+)\uE000", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
