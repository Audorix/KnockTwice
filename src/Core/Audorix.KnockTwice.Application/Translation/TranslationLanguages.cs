namespace Audorix.KnockTwice.Application.Translation;

/// <summary>
/// The languages messages can be translated into (Phase 89). A fixed list, because every message is
/// paid for once per language. The web and mobile apps show the same list from
/// <c>web/apps/chat-web/src/shared/translationLanguages.json</c>; a unit test compares the two.
/// </summary>
public static class TranslationLanguages
{
    public static readonly IReadOnlyList<string> All =
    [
        "ar", "bg", "bs", "ca", "cs", "da", "de", "el", "en", "es", "et", "fi", "fr", "he", "hi", "hr", "hu", "id", "it", "ja", "ko",
        "lt", "lv", "mk", "nb", "nl", "pl", "pt", "ro", "ru", "sk", "sl", "sq", "sr", "sv", "th", "tr", "uk", "vi", "zh",
    ];

    /// <summary>The listed tag, or null.</summary>
    public static string? Find(string? value) =>
        value?.Trim() is { } tag ? All.FirstOrDefault(l => string.Equals(l, tag, StringComparison.OrdinalIgnoreCase)) : null;
}
