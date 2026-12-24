using System.Globalization;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>What [$-409] and the like ask of a date in their section.</summary>
/// <param name="IsNamed">Whether a language is named at all.</param>
/// <param name="Names">Its names; null for the ones of the culture.</param>
/// <param name="HasNames">False for a language whose names are not known.</param>
/// <param name="IsGregorian">False for another calendar.</param>
/// <param name="System">The date or time form of the system, which takes the place of the section.</param>
internal readonly record struct SectionLanguage(bool IsNamed, DateNames? Names, bool HasNames, bool IsGregorian, SystemForm System)
{
    private const int DefaultCalendar = 0;
    private const int GregorianCalendar = 1;

    /// <summary>No language is named.</summary>
    public static SectionLanguage None { get; } = new(false, null, true, true, SystemForm.None);

    /// <param name="text">What stands behind the dash: a language number of Windows with the digits and the calendar before it, or a tag.</param>
    public static SectionLanguage Of(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return None;
        }

        if (text.Equals("x-sysdate", StringComparison.OrdinalIgnoreCase))
        {
            return None with { System = SystemForm.LongDate };
        }

        if (text.Equals("x-systime", StringComparison.OrdinalIgnoreCase))
        {
            return None with { System = SystemForm.Time };
        }

        // "de" and "da" are numbers as well, but Excel takes them for the languages.
        if (DateNames.Of(text.ToString()) is { } tagged)
        {
            return new SectionLanguage(true, tagged, true, true, SystemForm.None);
        }

        if (!uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id))
        {
            return new SectionLanguage(true, null, false, true, SystemForm.None);
        }

        var language = (int)(id & 0xFFFF);
        var isGregorian = ((id >> 16) & 0xFF) is DefaultCalendar or GregorianCalendar;
        return language switch
        {
            0 => None with { IsGregorian = isGregorian },
            0x400 => new SectionLanguage(true, null, true, isGregorian, SystemForm.None), // the language of the user
            0xF800 => None with { IsGregorian = isGregorian, System = SystemForm.LongDate },
            0xF400 => None with { IsGregorian = isGregorian, System = SystemForm.Time },
            _ => DateNames.Of(language) is { } names
                ? new SectionLanguage(true, names, true, isGregorian, SystemForm.None)
                : new SectionLanguage(true, null, false, isGregorian, SystemForm.None),
        };
    }
}
