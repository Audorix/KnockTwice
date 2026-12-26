using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Audorix.KnockTwice.Application.Translation;

/// <summary>
/// Keeps code, links and mentioned people out of a translation (Phases 88 and 89): they are replaced by numbered marks before
/// the text is sent, and put back afterwards, so that no model can change them.
/// </summary>
public sealed partial class ProtectedText
{
    private readonly IReadOnlyList<string> _parts;

    private ProtectedText(string text, IReadOnlyList<string> parts) => (Text, _parts) = (text, parts);

    /// <summary>With marks instead of code, links and mentions.</summary>
    public string Text { get; }

    /// <summary>Nothing is left to translate when there are no letters outside of them.</summary>
    public bool HasWords => Mark().Replace(Text, string.Empty).Any(char.IsLetter);

    /// <param name="mentioned">The names behind an @ that mention somebody.</param>
    public static ProtectedText From(string text, IReadOnlyCollection<string>? mentioned = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        // Longest first, as the apps do, so that "Ana López" is not taken for "Ana".
        var names = (mentioned ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
        var untouched = names.Count == 0
            ? Untouched()
            : new Regex($@"{Untouched()}|(?<![\p{{L}}\p{{N}}_])@(?:{string.Join('|', names)})(?![\p{{L}}\p{{N}}_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        var parts = new List<string>();
        return new ProtectedText(untouched.Replace(text, match =>
        {
            // Punctuation after a link belongs to the sentence.
            var part = match.Value.StartsWith("http", StringComparison.OrdinalIgnoreCase) || match.Value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'') : match.Value;
            parts.Add(part);
            return string.Create(CultureInfo.InvariantCulture, $"⟦{parts.Count}⟧") + match.Value[part.Length..];
        }), parts);
    }

    /// <summary>Null when a mark is missing or there is one too many: then code or a link would be lost.</summary>
    public string? Restore(string translated)
    {
        ArgumentNullException.ThrowIfNull(translated);
        var seen = new HashSet<int>();
        var result = new StringBuilder();
        var position = 0;
        foreach (Match mark in Mark().Matches(translated))
        {
            if (!int.TryParse(mark.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1 || number > _parts.Count || !seen.Add(number))
            {
                return null;
            }

            result.Append(translated, position, mark.Index - position).Append(_parts[number - 1]);
            position = mark.Index + mark.Length;
        }

        return seen.Count == _parts.Count ? result.Append(translated, position, translated.Length - position).ToString() : null;
    }

    // Blocks of code, code in a line, links, and marks somebody wrote themself.
    [GeneratedRegex(@"```[\s\S]*?(?:```|\z)|`[^`\n]+`|(?:https?://|mailto:)[^\s<>]+|⟦[0-9]+⟧", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Untouched();

    [GeneratedRegex("⟦([0-9]+)⟧", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Mark();
}
