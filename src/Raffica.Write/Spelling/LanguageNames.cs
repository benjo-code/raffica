using System.Globalization;
using System.Text;

namespace Raffica.Write.Spelling;

/// <summary>
/// How the language tag of a run (<c>w:lang</c>, which a file can fill with anything) is shown: cleaned of control characters and cut to a length a status line can carry, and, when it names a language the system knows, written as the name of that language in the UI language.
/// </summary>
internal static class LanguageNames
{
    /// <summary>The most characters of a tag that are shown; a longer tag ends in an ellipsis.</summary>
    public const int MaxShown = 32;

    /// <summary>The tag as it may be shown: no control, format or surrogate character, trimmed, at most <see cref="MaxShown"/> characters and an ellipsis after them when it was longer. Empty when nothing is left.</summary>
    public static string Clean(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(tag.Length, MaxShown + 1));
        var cut = false;
        foreach (var c in tag)
        {
            if (char.IsControl(c) || char.IsSurrogate(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse)
            {
                continue;
            }

            if (builder.Length == MaxShown)
            {
                cut = true;
                break;
            }

            builder.Append(c);
        }

        var cleaned = builder.ToString().Trim();
        return cut ? cleaned + "\u2026" : cleaned;
    }

    /// <summary>The name of the language of <paramref name="tag"/> in <paramref name="ui"/> (its primary subtag: "French" or "Französisch"), the cleaned tag when the system does not know it, or "Unknown language" when nothing of the tag can be shown. Never throws. UI thread (it sets the thread's UI culture for the length of the look-up).</summary>
    public static string Name(string? tag, CultureInfo ui)
    {
        var shown = Clean(tag);
        if (shown.Length == 0)
        {
            return WriteStrings.SpellLanguageUnknown;
        }

        var primary = shown.Split('-', '_')[0];
        if (primary.Length is < 2 or > 8 || !primary.All(char.IsAsciiLetter))
        {
            return shown;
        }

        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = ui;
            var name = CultureInfo.GetCultureInfo(primary).DisplayName;
            return string.IsNullOrWhiteSpace(name) || string.Equals(name, primary, StringComparison.OrdinalIgnoreCase) ? shown : name;
        }
        catch (Exception ex) when (ex is CultureNotFoundException or ArgumentException)
        {
            return shown;
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
