using System.Globalization;

namespace Raffica.Write.Proofing;

/// <summary>Maps a run's language tag (or the UI language) to a shipped dictionary.</summary>
internal static class SpellLanguages
{
    private static readonly string[] s_british = ["GB", "AU", "NZ", "IE", "ZA", "IN"];

    /// <summary>
    /// The dictionary for <paramref name="runLanguage"/> (a BCP 47 tag such as <c>en-GB</c> or <c>de_AT</c>); a null or empty tag
    /// uses <paramref name="ui"/>. <c>en-GB</c>, <c>en-AU</c>, <c>en-NZ</c>, <c>en-IE</c>, <c>en-ZA</c> and <c>en-IN</c> are British, every other English is American,
    /// every German is German; <c>zxx</c> (no linguistic content), another language or an unreadable tag gives null.
    /// </summary>
    public static SpellDictionaryId? For(string? runLanguage, CultureInfo ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var tag = string.IsNullOrWhiteSpace(runLanguage) ? ui.Name : runLanguage;
        return Map(tag.Trim());
    }

    private static SpellDictionaryId? Map(string tag)
    {
        var parts = tag.Split('-', '_');
        var language = parts[0].ToLowerInvariant();
        switch (language)
        {
            case "de":
                return SpellDictionaryId.German;
            case "en":
                for (var i = 1; i < parts.Length; i++)
                {
                    if (parts[i].Length == 1)
                    {
                        break; // a singleton (x, u, t ...) starts an extension or private use: nothing after it is a region
                    }

                    if (parts[i].Length == 2 && Array.Exists(s_british, r => string.Equals(r, parts[i], StringComparison.OrdinalIgnoreCase)))
                    {
                        return SpellDictionaryId.EnglishGb;
                    }
                }

                return SpellDictionaryId.EnglishUs;
            default:
                return null;
        }
    }
}
