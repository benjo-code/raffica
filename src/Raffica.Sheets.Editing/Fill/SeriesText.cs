using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Values;

namespace Raffica.Sheets.Editing.Fill;

/// <summary>What a text can be continued by.</summary>
/// <param name="Key">What stays the same: texts with the same key can continue each other.</param>
/// <param name="Value">What goes on.</param>
/// <param name="Modulus">After how many it begins again: 0 for one that goes on. That of a number in a text is so high that only a very high one comes back to 0.</param>
/// <param name="Digits">The digits of a number with a zero in front, else 0.</param>
/// <param name="Write">The text for another value, with at least so many digits.</param>
internal sealed record SeriesReading(string Key, long Value, long Modulus, int Digits, Func<long, int, string> Write);

/// <summary>
/// Reads the texts that a fill continues as Excel does: names of days and months, quarters, and a text with a number at one of its ends (probed,
/// testdata/sheets-series).
/// </summary>
internal static class SeriesText
{
    private const long LargestLeading = 65_535;
    private const long LargestTrailing = 4_294_967_295;
    private const int LeadingDigits = 5;
    private const int Quarters = 4;

    private static readonly string[] s_quarterWords = ["Q", "QUARTAL"];
    private static readonly NameList[] s_german = ListsOf(DateNames.Of("de-DE")!);
    private static readonly NameList[] s_english = ListsOf(DateNames.Of("en-US")!);

    /// <summary>The ways to continue a text, the one that counts most first.</summary>
    public static List<SeriesReading> Read(string text, bool germanFirst)
    {
        var readings = new List<SeriesReading>();
        AddNames(readings, text, germanFirst ? s_german : s_english);
        AddNames(readings, text, germanFirst ? s_english : s_german);
        if (!TryLeading(readings, text))
        {
            AddTrailing(readings, text);
        }

        return readings;
    }

    private static void AddNames(List<SeriesReading> readings, string text, NameList[] lists)
    {
        var start = Spaces(text);
        var name = text.AsSpan(start).TrimEnd(' ');
        name = name.EndsWith('.') ? name[..^1] : name;
        if (name.IsEmpty || name.Length > NameList.LongestName)
        {
            return;
        }

        var (written, key) = (name.ToString(), PlainOf(name.ToString()));
        foreach (var list in lists)
        {
            var place = Array.IndexOf(list.Keys, key);
            if (place >= 0)
            {
                readings.Add(new SeriesReading(list.Id, place, list.Names.Length, 0, (value, _) => text[..start] + InCaseOf(written, list.Names[value])));
            }
        }
    }

    /// <summary>A number at the beginning with something behind a space, or with a full stop alone.</summary>
    private static bool TryLeading(List<SeriesReading> readings, string text)
    {
        var start = Spaces(text);
        var end = start;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        var hasStop = end < text.Length && text[end] == '.';
        var rest = text[(hasStop ? end + 1 : end)..];
        var what = rest.Trim(' ');
        if (end == start || end - start > LeadingDigits || !(rest.StartsWith(' ') && what.Length > 0) && !(hasStop && what.Length == 0)
            || long.Parse(text.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture) is var value && value > LargestLeading)
        {
            return false;
        }

        string Write(long number, int digits) => text[..start] + number.ToString(CultureInfo.InvariantCulture) + text[end..];

        // The last full stop of the text belongs to the number as well as to what is behind it.
        var key = PlainOf(what.EndsWith('.') ? what[..^1] : what);
        if (value is >= 1 and <= Quarters)
        {
            if (Array.IndexOf(s_quarterWords, key) >= 0)
            {
                readings.Add(new SeriesReading((hasStop ? "quarter. " : "quarter ") + key, value - 1, Quarters, 0, (quarter, digits) => Write(quarter + 1, digits)));
            }
            else if (YearOf(rest) is { } year)
            {
                AddQuarterOfYear(readings, text[..start], (int)value, text[end..^year.Length], year);
            }
        }

        readings.Add(new SeriesReading((hasStop ? "leading. " : "leading ") + key, value, LargestLeading + 1, 0, Write));
        return true;
    }

    /// <summary>The year behind "Q" or "Quartal": two digits, or four of a year from 1900 to 2099.</summary>
    private static string? YearOf(string rest)
    {
        var end = rest.Length;
        while (end > 0 && char.IsAsciiDigit(rest[end - 1]))
        {
            end--;
        }

        if (!s_quarterWords.Contains(rest[..end].Trim(' '), StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var year = rest[end..];
        return year.Length is 2 or 4 && (year.Length == 2 || year.StartsWith("19", StringComparison.Ordinal) || year.StartsWith("20", StringComparison.Ordinal)) ? year : null;
    }

    private static void AddQuarterOfYear(List<SeriesReading> readings, string before, int quarter, string between, string year)
    {
        var isShort = year.Length == 2;
        var first = (long.Parse(year, NumberStyles.None, CultureInfo.InvariantCulture) * Quarters) + quarter - 1;
        readings.Add(new SeriesReading(isShort ? "quarter of short year" : "quarter of year", first, isShort ? 100 * Quarters : 0, 0, (value, _) =>
        {
            var (years, rest) = (Math.DivRem(value, Quarters, out var quarters), quarters);
            (years, rest) = rest < 0 ? (years - 1, rest + Quarters) : (years, rest);
            return before + (rest + 1).ToString(CultureInfo.InvariantCulture) + between + years.ToString(isShort ? "00" : "0", CultureInfo.InvariantCulture);
        }));
    }

    /// <summary>A number at the end, without a sign: what is in front of it stays, a hyphen too.</summary>
    private static void AddTrailing(List<SeriesReading> readings, string text)
    {
        var end = text.AsSpan().TrimEnd(' ').Length;
        var start = end;
        while (start > 0 && char.IsAsciiDigit(text[start - 1]))
        {
            start--;
        }

        if (start == end || !long.TryParse(text.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > LargestTrailing)
        {
            return;
        }

        var before = text[..start];
        var word = before.Trim(' ');
        word = word.Length > 0 && word[^1] is '.' or '-' ? word[..^1] : word;
        var (key, padded) = (PlainOf(word), text[start] == '0' && end - start > 1 ? end - start : 0);
        string Write(long number, int digits) => before + number.ToString("D" + Math.Max(digits, 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (end - start == 1 && value is >= 1 and <= Quarters && Array.IndexOf(s_quarterWords, key) >= 0)
        {
            readings.Add(new SeriesReading("quarter at the end " + key, value - 1, Quarters, 0, (quarter, digits) => Write(quarter + 1, digits)));
        }

        readings.Add(new SeriesReading("trailing " + key, value, LargestTrailing + 1, padded, Write));
    }

    private static int Spaces(string text) => text.Length - text.AsSpan().TrimStart(' ').Length;

    /// <summary>A name as the first one was written: small, in capitals, or as the list has it.</summary>
    private static string InCaseOf(string written, string name) =>
        char.IsLower(written[0]) ? name.ToLowerInvariant()
        : written.Length > 1 && char.IsUpper(written[0]) && char.IsUpper(written[1]) ? name.ToUpperInvariant()
        : name;

    /// <summary>A text without case and accents.</summary>
    private static string PlainOf(string text)
    {
        var folded = ExcelText.Fold(text);
        if (!Ascii.IsValid(folded))
        {
            try
            {
                folded = folded.Normalize(NormalizationForm.FormD);
            }
            catch (ArgumentException)
            {
                // Half of a surrogate pair: such a text is equal to itself only.
            }

            folded = string.Concat(folded.Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark));
        }

        // The Turkish i without a dot is the same as the other one here.
        return folded.Replace('\u0131', 'i').ToUpperInvariant();
    }

    // The names of a language: the long ones count before the short ones.
    private static NameList[] ListsOf(DateNames names) =>
    [
        NameList.Of("days " + names.Days[0], names.Days), NameList.Of("months " + names.Months[0], names.Months),
        NameList.Of("short days " + names.ShortDays[0], names.ShortDays), NameList.Of("short months " + names.ShortMonths[2], names.ShortMonths),
    ];

    private sealed record NameList(string Id, string[] Names, string[] Keys)
    {
        public const int LongestName = 16;

        public static NameList Of(string id, string[] names) => new(id, names, [.. names.Select(PlainOf)]);
    }
}
