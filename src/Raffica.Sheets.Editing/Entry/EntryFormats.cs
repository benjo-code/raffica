using System.Globalization;
using System.Text;
using Raffica.Sheets.Engine.Formats;

namespace Raffica.Sheets.Editing.Entry;

/// <summary>
/// The number formats that may show a number in the form in which it was typed. Whether one does is seen by asking it. There is one only for the forms that Excel sets a
/// format for too: "1,50" has none.
/// </summary>
internal static class EntryFormats
{
    /// <summary>No form that has a format is longer.</summary>
    private const int LongestText = 64;

    /// <summary>The codes for a typed number, the first one that shows it counts.</summary>
    public static IEnumerable<string> For(string typed, CultureInfo culture)
    {
        var symbol = culture.NumberFormat.CurrencySymbol;
        return typed.Length > LongestText ? []
            : typed.EndsWith('%') ? [OfNumber(typed[..^1].TrimEnd(' '), culture) + GapOf(typed[..^1].EndsWith(' ')) + "%"]
            : symbol.Length > 0 && !symbol.Contains('"', StringComparison.Ordinal) && typed.IndexOf(symbol, StringComparison.Ordinal) is >= 0 and var at
                ? OfCurrency(typed, at, symbol, culture)
            : typed.Contains(':', StringComparison.Ordinal) || typed.EndsWith('M') ? OfTime(typed, culture)
            : typed.Contains('E', StringComparison.Ordinal) ? OfScientific(typed, culture)
            : typed.Contains(' ', StringComparison.Ordinal) ? OfFraction(typed, culture)
            : [.. OfDate(typed, culture) is { } date ? (string[])[date] : [], .. OfNumber(typed, culture) is var number && number.StartsWith('#') ? (string[])[number] : []];
    }

    private static string GapOf(bool hasSpace) => hasSpace ? "\\ " : "";

    /// <summary>The digits of a number: group separators and decimals as they were typed.</summary>
    private static string OfNumber(string number, CultureInfo culture)
    {
        var format = culture.NumberFormat;
        var point = number.IndexOf(format.NumberDecimalSeparator, StringComparison.Ordinal);
        var whole = number.Contains(format.NumberGroupSeparator, StringComparison.Ordinal) ? "#,##0" : "0";
        return point < 0 ? whole : whole + Decimals(number.Length - point - format.NumberDecimalSeparator.Length);
    }

    private static string Decimals(int count) => count > 0 ? "." + new string('0', count) : "";

    // Excel's own two codes first: what is typed with a currency has one of them there.
    private static IEnumerable<string> OfCurrency(string typed, int at, string symbol, CultureInfo culture)
    {
        foreach (var id in (int[])[6, 8])
        {
            if (BuiltInFormats.CodeOf(id, culture) is { } code)
            {
                yield return code;
            }
        }

        var (before, after) = (typed[..at], typed[(at + symbol.Length)..]);
        if (after.Length == 0)
        {
            yield return OfNumber(before.TrimEnd(' '), culture) + GapOf(before.EndsWith(' ')) + $"\"{symbol}\"";
        }
        else
        {
            yield return $"\"{symbol}\"" + GapOf(after.StartsWith(' ')) + OfNumber(after.TrimStart(' '), culture);
        }
    }

    // Only with a sign in the exponent: "1E5" is as often the number of a part.
    private static string[] OfScientific(string typed, CultureInfo culture)
    {
        var at = typed.IndexOf('E', StringComparison.Ordinal);
        return [OfNumber(typed[..at], culture) + "E+" + new string('0', Math.Max(1, typed.Length - at - 2))];
    }

    private static string[] OfFraction(string typed, CultureInfo culture)
    {
        var (space, slash) = (typed.IndexOf(' ', StringComparison.Ordinal), typed.IndexOf('/', StringComparison.Ordinal));
        if (slash < space)
        {
            return [];
        }

        var whole = OfNumber(typed[..space], culture);
        return [(whole == "0" && typed[..space].TrimStart('-') != "0" ? "#" : whole) + " " + new string('?', slash - space - 1) + "/" + new string('?', typed.Length - slash - 1)];
    }

    /// <summary>
    /// A date as ISO 8601 writes it, or the short one of the culture, with another number of digits for the day and the month where that is seen. The year has four:
    /// with two the century would not be seen. Null for what has no three numbers.
    /// </summary>
    private static string? OfDate(string typed, CultureInfo culture)
    {
        var separator = typed.FirstOrDefault(c => !char.IsAsciiDigit(c));
        var parts = typed.Split(separator);
        if (parts.Length != 3)
        {
            return null;
        }

        var pattern = BuiltInFormats.CodeOf(14, culture)!;
        if (parts[0].Length == 4 && !(pattern.StartsWith('y') && pattern.Contains(separator, StringComparison.Ordinal)))
        {
            return "yyyy-mm-dd";
        }

        var code = new StringBuilder();
        var (part, isQuoted) = (0, false);
        for (var i = 0; i < pattern.Length;)
        {
            var c = pattern[i];
            isQuoted ^= c == '"';
            if (isQuoted || c is not ('d' or 'm' or 'y'))
            {
                code.Append(c);
                i++;
                continue;
            }

            var start = i;
            while (i < pattern.Length && pattern[i] == c)
            {
                i++;
            }

            code.Append(c, c == 'y' ? 4 : part < parts.Length ? Digits(parts[part], i - start) : i - start);
            part++;
        }

        return code.ToString();
    }

    /// <summary>The digits that a number of a date or time was typed with at least; <paramref name="usual"/> for one that is the same with one and with two.</summary>
    private static int Digits(string typed, int usual) => typed.StartsWith('0') && typed.Length > 1 ? 2 : typed.Length == 1 ? 1 : usual;

    /// <summary>A time, or a date, a space and a time.</summary>
    private static IEnumerable<string> OfTime(string typed, CultureInfo culture)
    {
        var suffix = typed.EndsWith(" AM", StringComparison.Ordinal) || typed.EndsWith(" PM", StringComparison.Ordinal) ? " AM/PM" : "";
        var time = typed[..^(suffix.Length > 0 ? 3 : 0)];
        var day = "";
        if (time.IndexOf(' ', StringComparison.Ordinal) is > 0 and var space)
        {
            if (OfDate(time[..space], culture) is not { } date)
            {
                yield break;
            }

            (day, time) = (date + " ", time[(space + 1)..]);
        }

        var separator = culture.NumberFormat.NumberDecimalSeparator;
        var point = time.IndexOf(separator, StringComparison.Ordinal);
        var decimals = point < 0 ? "" : Decimals(time.Length - point - separator.Length);
        var parts = (point < 0 ? time : time[..point]).Split(':');
        var first = new string('h', Digits(parts[0], 1));
        switch (parts.Length)
        {
            case 1 when suffix.Length > 0:
                yield return day + first + suffix;
                break;
            case 2 when decimals.Length > 0:
                yield return day + "mm:ss" + decimals;
                break;
            case 2 or 3:
                var rest = parts.Length == 2 ? ":mm" : ":mm:ss" + decimals;
                yield return day + first + rest + suffix;
                yield return day + "[h]" + rest + suffix;
                break;
        }
    }
}
