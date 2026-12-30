using System.Globalization;

namespace Raffica.Sheets.Engine.Values;

// The forms were read from Excel (Docs/sheets-excel-check.md). Not read: dates without a year, with the name of a month or with spaces (MayBeADate).
internal static partial class Coercion
{
    private const int LongestText = 255;
    private const int SignificantDigits = 15;
    private const double LargestNumber = 9.99999999999999e307;
    private const double SmallestNumber = 2.2250738585072014e-308;
    private const int LargestTimePart = 9999;
    private const int LargestFractionPart = 32767;
    private const int LongestFractionPart = 5;
    private const int Days1904 = 1462;

    /// <summary>A year of two digits below this one is of this century.</summary>
    private const int FirstYearOfLastCentury = 30;

    /// <summary>The number that Excel reads a text as: an amount, a fraction, a date, a time, or a date with a time.</summary>
    public static bool TryNumber(string text, CultureInfo culture, bool date1904, out double number)
    {
        number = 0;
        var trimmed = text.AsSpan().Trim(' ');
        return !trimmed.IsEmpty && trimmed.Length <= LongestText && (TryQuantity(trimmed, culture, out number) || TryMoment(trimmed, culture, date1904, out number));
    }

    /// <summary>The same without dates and times: only what is written as a number.</summary>
    public static bool TryQuantity(string text, CultureInfo culture, out double number)
    {
        number = 0;
        var trimmed = text.AsSpan().Trim(' ');
        return !trimmed.IsEmpty && trimmed.Length <= LongestText && TryQuantity(trimmed, culture, out number);
    }

    private static bool TryQuantity(ReadOnlySpan<char> text, CultureInfo culture, out double number) =>
        TryAmount(text, culture, out number) || TryFraction(text, culture.NumberFormat, out number);

    /// <summary>
    /// Whether a text that is no number for <see cref="TryNumber"/> may be a date for Excel: a name of a month of the culture or of English beside a digit,
    /// or two or three numbers with a date separator between them, with or without a time. Wider than what Excel reads: what it is true for gets no value.
    /// </summary>
    public static bool MayBeADate(string text, CultureInfo culture)
    {
        var trimmed = text.AsSpan().Trim(' ');
        if (trimmed.Length > LongestText || !trimmed.ContainsAnyInRange('0', '9'))
        {
            return false;
        }

        if (NamesAMonth(trimmed, culture.DateTimeFormat) || NamesAMonth(trimmed, DateTimeFormatInfo.InvariantInfo) || IsNumbersOfADate(trimmed, culture))
        {
            return true;
        }

        for (var at = 1; at < trimmed.Length - 1; at++)
        {
            if (trimmed[at] != ' ')
            {
                continue;
            }

            var first = trimmed[..at].TrimEnd(' ');
            var second = trimmed[(at + 1)..].TrimStart(' ');
            if ((IsNumbersOfADate(first, culture) && TryTime(second, culture, out _)) || (TryTime(first, culture, out _) && IsNumbersOfADate(second, culture)))
            {
                return true;
            }
        }

        return false;
    }

    // A word that is a name or a short name of a month, or the first three letters or more of a name. "Mrz" is Excel's German short name of March.
    private static bool NamesAMonth(ReadOnlySpan<char> text, DateTimeFormatInfo format)
    {
        var at = 0;
        while (at < text.Length)
        {
            var start = at;
            while (at < text.Length && char.IsLetter(text[at]))
            {
                at++;
            }

            if (at == start)
            {
                at++;
                continue;
            }

            var word = text[start..at];
            if (word.Equals("Mrz", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            for (var month = 0; month < 12; month++)
            {
                if (IsMonth(word, format.MonthNames[month], format.AbbreviatedMonthNames[month])
                    || IsMonth(word, format.MonthGenitiveNames[month], format.AbbreviatedMonthGenitiveNames[month]))
                {
                    return true;
                }
            }
        }

        return false;

        static bool IsMonth(ReadOnlySpan<char> word, string name, string shortName) =>
            word.Equals(shortName.AsSpan().TrimEnd('.'), StringComparison.OrdinalIgnoreCase)
            || (word.Length >= 3 && name.AsSpan().StartsWith(word, StringComparison.OrdinalIgnoreCase));
    }

    // Two or three numbers of up to four digits with "/", "-", "." or the date separator of the culture between them, with spaces or without.
    private static bool IsNumbersOfADate(ReadOnlySpan<char> text, CultureInfo culture)
    {
        var separator = culture.DateTimeFormat.DateSeparator;
        var (at, numbers) = (0, 0);
        while (true)
        {
            var start = at;
            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                at++;
            }

            if (at - start is 0 or > 4)
            {
                return false;
            }

            numbers++;
            if (at == text.Length)
            {
                return numbers is 2 or 3;
            }

            at += text[at..].Length - text[at..].TrimStart(' ').Length;
            if (text[at..].StartsWith(separator, StringComparison.Ordinal))
            {
                at += separator.Length;
            }
            else if (at < text.Length && text[at] is '/' or '-' or '.')
            {
                at++;
            }
            else
            {
                return false;
            }

            at += text[at..].Length - text[at..].TrimStart(' ').Length;
        }
    }

    /// <summary>A number with what may stand around it: a sign or parentheses, the currency of the culture and a percent sign.</summary>
    private static bool TryAmount(ReadOnlySpan<char> text, CultureInfo culture, out double number)
    {
        number = 0;
        bool negative = false, signed = false, percent = false, currency = false;
        if (text[0] == '(')
        {
            if (text[^1] != ')')
            {
                return false;
            }

            negative = signed = true;
            text = text[1..^1].Trim(' ');
        }

        var symbol = culture.NumberFormat.CurrencySymbol;
        while (!text.IsEmpty)
        {
            if (!signed && text[0] is '+' or '-')
            {
                (signed, negative) = (true, text[0] == '-');
                text = text[1..].TrimStart(' ');
            }
            else if (!currency && !percent && text.StartsWith(symbol, StringComparison.Ordinal))
            {
                currency = true;
                text = text[symbol.Length..].TrimStart(' ');
            }
            else if (!currency && !percent && text[0] == '%')
            {
                percent = true;
                text = text[1..].TrimStart(' ');
            }
            else if (!currency && !percent && text[^1] == '%')
            {
                percent = true;
                text = text[..^1].TrimEnd(' ');
            }
            else if (!currency && !percent && text.EndsWith(symbol, StringComparison.Ordinal))
            {
                currency = true;
                text = text[..^symbol.Length].TrimEnd(' ');
            }
            else
            {
                break;
            }
        }

        if (!TryDecimal(text, culture.NumberFormat, percent, out var read))
        {
            return false;
        }

        number = negative && read != 0 ? -read : read;
        return true;
    }

    /// <summary>
    /// A number without a sign. Every group behind a group separator has three digits or more, and the digits behind the fifteenth count as zero.
    /// </summary>
    private static bool TryDecimal(ReadOnlySpan<char> text, NumberFormatInfo format, bool isPercent, out double number)
    {
        number = 0;

        // Room for the exponent of a percentage.
        Span<char> plain = stackalloc char[LongestText + 16];
        var (at, length, significant, digits) = (0, 0, 0, 0);
        var (run, grouped) = (0, false);
        while (at < text.Length)
        {
            if (char.IsAsciiDigit(text[at]))
            {
                Digit(text[at++], plain);
                run++;
            }
            else if (text[at..].StartsWith(format.NumberGroupSeparator, StringComparison.Ordinal))
            {
                if (run == 0 || (grouped && run < 3))
                {
                    return false;
                }

                (grouped, run) = (true, 0);
                at += format.NumberGroupSeparator.Length;
            }
            else
            {
                break;
            }
        }

        if (grouped && run < 3)
        {
            return false;
        }

        if (text[at..].StartsWith(format.NumberDecimalSeparator, StringComparison.Ordinal))
        {
            plain[length++] = '.';
            at += format.NumberDecimalSeparator.Length;
            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                Digit(text[at++], plain);
            }
        }

        if (digits == 0)
        {
            return false;
        }

        var mantissa = length;
        if (at < text.Length && text[at] is 'e' or 'E')
        {
            plain[length++] = text[at++];
            if (at < text.Length && text[at] is '+' or '-')
            {
                plain[length++] = text[at++];
            }

            if (at == text.Length)
            {
                return false;
            }

            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                plain[length++] = text[at++];
            }
        }

        if (at != text.Length
            || !double.TryParse(plain[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            || number > LargestNumber
            || (significant > 0 && number < SmallestNumber))
        {
            return false;
        }

        // "1,1%" is 0.011 in Excel, which 1.1 / 100 is not (probed). An exponent that cannot be read belongs to a 0.
        if (isPercent && significant > 0)
        {
            var exponent = mantissa == length ? 0 : int.Parse(plain[(mantissa + 1)..length], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            plain[mantissa] = 'E';
            (exponent - 2).TryFormat(plain[(mantissa + 1)..], out var written, default, CultureInfo.InvariantCulture);
            number = double.Parse(plain[..(mantissa + 1 + written)], NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        return true;

        void Digit(char digit, Span<char> into)
        {
            digits++;
            significant += significant > 0 || digit != '0' ? 1 : 0;
            into[length++] = significant > SignificantDigits ? '0' : digit;
        }
    }

    /// <summary>A whole number, one space and a fraction, as "-1 1/2". The whole number may have group separators.</summary>
    private static bool TryFraction(ReadOnlySpan<char> text, NumberFormatInfo format, out double number)
    {
        number = 0;
        var negative = text[0] == '-';
        if (text[0] is '+' or '-')
        {
            text = text[1..];
        }

        var space = text.IndexOf(' ');
        var slash = text.IndexOf('/');
        if (space < 0 || slash < space)
        {
            return false;
        }

        var wholeText = text[..space];
        if (wholeText.IndexOf(format.NumberDecimalSeparator, StringComparison.Ordinal) >= 0
            || wholeText.ContainsAny('e', 'E')
            || !TryDecimal(wholeText, format, false, out var whole)
            || !TryFractionPart(text[(space + 1)..slash], out var numerator)
            || !TryFractionPart(text[(slash + 1)..], out var denominator)
            || denominator == 0)
        {
            return false;
        }

        number = whole + ((double)numerator / denominator);
        number = negative ? -number : number;
        return true;
    }

    private static bool TryFractionPart(ReadOnlySpan<char> text, out int value)
    {
        value = 0;
        return text.Length <= LongestFractionPart && TryDigits(text, out value) && value <= LargestFractionPart;
    }

    private static bool TryDigits(ReadOnlySpan<char> text, out int value) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>A date, a time, or both with spaces between them in either order.</summary>
    private static bool TryMoment(ReadOnlySpan<char> text, CultureInfo culture, bool date1904, out double number)
    {
        if (TryDate(text, culture, date1904, out number) || TryTime(text, culture, out number))
        {
            return true;
        }

        for (var at = 1; at < text.Length - 1; at++)
        {
            if (text[at] != ' ')
            {
                continue;
            }

            var first = text[..at].TrimEnd(' ');
            var second = text[(at + 1)..].TrimStart(' ');
            if ((TryDate(first, culture, date1904, out var day) && TryTime(second, culture, out var time))
                || (TryTime(first, culture, out time) && TryDate(second, culture, date1904, out day)))
            {
                number = day + time;
                return true;
            }
        }

        return false;
    }

    /// <summary>Year, month and day as ISO 8601 writes them, or in the order of the short date of the culture.</summary>
    private static bool TryDate(ReadOnlySpan<char> text, CultureInfo culture, bool date1904, out double serial)
    {
        serial = 0;
        var format = culture.DateTimeFormat;
        Span<int> values = stackalloc int[3];
        Span<int> lengths = stackalloc int[3];
        var at = 0;
        for (var part = 0; part < 3; part++)
        {
            if (part > 0)
            {
                if (at < text.Length && text[at] is '/' or '-')
                {
                    at++;
                }
                else if (text[at..].StartsWith(format.DateSeparator, StringComparison.Ordinal))
                {
                    at += format.DateSeparator.Length;
                }
                else
                {
                    return false;
                }
            }

            var start = at;
            while (at < text.Length && char.IsAsciiDigit(text[at]) && at - start < 4)
            {
                values[part] = (values[part] * 10) + (text[at++] - '0');
            }

            lengths[part] = at - start;
            if (lengths[part] == 0)
            {
                return false;
            }
        }

        if (at != text.Length)
        {
            return false;
        }

        var (year, month, day) = (0, 1, 2);
        if (lengths[0] != 4)
        {
            var pattern = format.ShortDatePattern;
            var (y, m, d) = (pattern.IndexOf('y', StringComparison.Ordinal), pattern.IndexOf('M', StringComparison.Ordinal), pattern.IndexOf('d', StringComparison.Ordinal));
            (year, month, day) = (PlaceOf(y, m, d), PlaceOf(m, y, d), PlaceOf(d, y, m));
        }

        if (lengths[year] is not (2 or 4) || lengths[month] > 2 || lengths[day] > 2)
        {
            return false;
        }

        var fullYear = lengths[year] == 4 ? values[year] : values[year] + (values[year] < FirstYearOfLastCentury ? 2000 : 1900);
        if (!TrySerial(fullYear, values[month], values[day], out serial))
        {
            return false;
        }

        serial -= date1904 ? Days1904 : 0;
        return serial >= 0;

        static int PlaceOf(int position, int other, int another) => (position > other ? 1 : 0) + (position > another ? 1 : 0);
    }

    private static bool TrySerial(int year, int month, int day, out double serial)
    {
        // Excel counts a 29 February 1900, which never was: the days before it are one earlier than the calendar says.
        serial = 60;
        if ((year, month, day) == (1900, 2, 29))
        {
            return true;
        }

        if (year < 1900 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        serial = ExcelNumbers.SerialOf(new DateOnly(year, month, day), date1904: false) - (year == 1900 && month < 3 ? 1 : 0);
        return true;
    }

    /// <summary>
    /// Hours, minutes and seconds as a part of a day, with AM or PM behind a space. Two parts with a fraction are minutes and seconds. One of the three
    /// may be more than its unit holds. Without AM or PM a colon or a decimal mark with nothing behind it may end the time.
    /// </summary>
    private static bool TryTime(ReadOnlySpan<char> text, CultureInfo culture, out double time)
    {
        time = 0;
        bool? afternoon = null;
        var space = text.LastIndexOf(' ');
        if (space > 0)
        {
            var mark = text[(space + 1)..];
            if (mark.Equals("AM", StringComparison.OrdinalIgnoreCase) || mark.Equals("A", StringComparison.OrdinalIgnoreCase))
            {
                afternoon = false;
            }
            else if (mark.Equals("PM", StringComparison.OrdinalIgnoreCase) || mark.Equals("P", StringComparison.OrdinalIgnoreCase))
            {
                afternoon = true;
            }

            text = afternoon is null ? text : text[..space].TrimEnd(' ');
        }

        Span<int> parts = stackalloc int[3];
        var count = 0;
        var fraction = 0.0;
        var hasFraction = false;
        var endsInColon = false;
        while (true)
        {
            if (count == 3)
            {
                return false;
            }

            var colon = text.IndexOf(':');
            var part = (colon < 0 ? text : text[..colon]).Trim(' ');
            var separator = culture.NumberFormat.NumberDecimalSeparator;
            var point = colon < 0 && count > 0 ? part.IndexOf(separator, StringComparison.Ordinal) : -1;
            if (point >= 0)
            {
                var decimals = part[(point + separator.Length)..];
                if (decimals.ContainsAnyExceptInRange('0', '9') || (decimals.IsEmpty && afternoon is not null))
                {
                    return false;
                }

                for (var at = decimals.Length - 1; at >= 0; at--)
                {
                    fraction = (fraction + (decimals[at] - '0')) / 10;
                }

                hasFraction = !decimals.IsEmpty;
                part = part[..point];
            }

            if (!TryDigits(part, out parts[count]) || parts[count] > LargestTimePart)
            {
                return false;
            }

            count++;
            if (colon < 0)
            {
                break;
            }

            text = text[(colon + 1)..];
            if (text.IsEmpty)
            {
                // "12:" is twelve o'clock, "1:2:" two minutes past one.
                if (afternoon is not null)
                {
                    return false;
                }

                endsInColon = true;
                break;
            }
        }

        if (count == 1 && afternoon is null && !endsInColon)
        {
            return false;
        }

        var (hours, minutes, seconds) = hasFraction && count == 2 ? (0, parts[0], parts[1]) : (parts[0], parts[1], parts[2]);
        if ((hours > 23 ? 1 : 0) + (minutes > 59 ? 1 : 0) + (seconds > 59 ? 1 : 0) > 1)
        {
            return false;
        }

        if (afternoon is { } isAfternoon)
        {
            if (hours > 12)
            {
                return false;
            }

            hours = (hours % 12) + (isAfternoon ? 12 : 0);
        }

        time = ((hours * 3600) + (minutes * 60) + seconds + fraction) / 86400;
        return true;
    }
}
