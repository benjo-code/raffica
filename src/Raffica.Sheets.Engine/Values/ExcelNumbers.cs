using System.Globalization;

namespace Raffica.Sheets.Engine.Values;

/// <summary>Numbers as Excel compares and writes them: 15 digits count.</summary>
internal static class ExcelNumbers
{
    private const int Digits = 15;

    /// <summary>The longest plain form of a number in a text; a longer one is written with an exponent.</summary>
    private const int LongestPlain = 20;

    /// <summary>The longest text that is looked at for a number.</summary>
    private const int LongestNumber = 64;

    /// <summary>The day number of <see cref="DateOnly"/> for the serial number 0. Holds from March 1900 on: before it Excel counts a day that never was.</summary>
    private static readonly int s_epoch = new DateOnly(1899, 12, 30).DayNumber;
    private static readonly DateOnly s_firstDate = new(1900, 3, 1);

    /// <summary>How many days later the 1904 system begins.</summary>
    private const int Days1904 = 1462;

    public static int Compare(double a, double b)
    {
        // Numbers that differ by more than the last digit need no rounding.
        var most = Math.Max(Math.Abs(a), Math.Abs(b));
        return a.Equals(b) || Math.Abs(a - b) > most * 1e-13 ? a.CompareTo(b) : Rounded(a).CompareTo(Rounded(b));
    }

    /// <summary>The number with 15 digits, and 0 for -0.</summary>
    public static double Rounded(double value)
    {
        if (value == Math.Truncate(value) && Math.Abs(value) < 1e15)
        {
            return value == 0 ? 0 : value;
        }

        Span<char> text = stackalloc char[32];
        return value.TryFormat(text, out var length, "E14", CultureInfo.InvariantCulture)
            && double.TryParse(text[..length], NumberStyles.Float, CultureInfo.InvariantCulture, out var rounded) && double.IsFinite(rounded) ? rounded : value;
    }

    public static double SerialOf(DateOnly date, bool date1904) => date.DayNumber - s_epoch - (date1904 ? Days1904 : 0);

    /// <summary>The text a formula makes of a number.</summary>
    public static string TextOf(double value, CultureInfo culture)
    {
        if (value == 0)
        {
            return "0";
        }

        var scientific = Math.Abs(value).ToString("E14", CultureInfo.InvariantCulture);
        var digits = string.Concat(scientific.AsSpan(0, 1), scientific.AsSpan(2, Digits - 1)).TrimEnd('0');
        var exponent = int.Parse(scientific.AsSpan(scientific.IndexOf('E') + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var sign = value < 0 ? "-" : string.Empty;
        var separator = culture.NumberFormat.NumberDecimalSeparator;
        if (exponent < 0 && 1 - exponent + digits.Length <= LongestPlain)
        {
            return sign + "0" + separator + new string('0', -exponent - 1) + digits;
        }

        if (exponent >= 0 && Math.Max(exponent + 1, digits.Length > exponent + 1 ? digits.Length + 1 : 0) <= LongestPlain)
        {
            return digits.Length <= exponent + 1
                ? sign + digits.PadRight(exponent + 1, '0')
                : sign + digits[..(exponent + 1)] + separator + digits[(exponent + 1)..];
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{sign}{digits[0]}{(digits.Length > 1 ? separator : string.Empty)}{digits.AsSpan(1)}E{(exponent < 0 ? '-' : '+')}{Math.Abs(exponent):00}");
    }

    /// <summary>
    /// The number that a text stands for where Excel takes one for a number: a plain number in the form of the culture, a percentage, or a date as
    /// 2026-12-24 or in the short form of the culture. Other forms that Excel knows give false.
    /// </summary>
    public static bool TryRead(string text, CultureInfo culture, bool date1904, out double number)
    {
        number = 0;
        var trimmed = text.AsSpan().Trim(' ');
        if (trimmed.IsEmpty || trimmed.Length > LongestNumber || !(char.IsAsciiDigit(trimmed[^1]) || trimmed[^1] is '%' or '.' or ','))
        {
            return false;
        }

        var isPercent = trimmed[^1] == '%';
        const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (double.TryParse(isPercent ? trimmed[..^1] : trimmed, Styles, culture, out var read) && double.IsFinite(read))
        {
            number = isPercent ? read / 100 : read;
            return true;
        }

        if (!TryReadDate(trimmed, culture, out var date) || date < s_firstDate)
        {
            return false;
        }

        number = SerialOf(date, date1904);
        return true;
    }

    private static bool TryReadDate(ReadOnlySpan<char> text, CultureInfo culture, out DateOnly date)
    {
        if (DateOnly.TryParseExact(text, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        // The one-letter forms take a day or month with two digits too.
        var format = culture.DateTimeFormat;
        return format.Calendar is GregorianCalendar
            && DateOnly.TryParseExact(
                text,
                format.ShortDatePattern.Replace("dd", "d", StringComparison.Ordinal).Replace("MM", "M", StringComparison.Ordinal),
                culture,
                DateTimeStyles.None,
                out date);
    }
}
