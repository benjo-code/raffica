using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>A number as it is typed: every digit that Excel keeps, and dates in the form of the system.</summary>
internal static class EditForm
{
    /// <summary>The plain form is used up to this many characters without the sign, the scientific one beyond.</summary>
    private const int PlainLength = 21;

    /// <summary>Fifteen digits, the separator, the E, a sign and an exponent of three digits.</summary>
    private const int ScientificLength = 21;

    private const int SecondsOfDay = 86_400;

    /// <summary>The first day behind 31 December 9999, the last one there is, counted from 1900.</summary>
    private const int EndOfDays = 2_958_466;

    private static readonly NumberFormat s_time = NumberFormat.Parse("[$-F400]h:mm:ss AM/PM");

    public static string OfNumber(double value, bool isPercent, string separator)
    {
        var text = new TextBuffer(stackalloc char[PlainLength + 4]);
        try
        {
            var digits = DecimalDigits.Of(Math.Abs(value));
            if (digits.IsZero)
            {
                text.Append('0');
            }
            else
            {
                digits = isPercent ? digits.Shifted(2) : digits;
                if (value < 0)
                {
                    text.Append('-');
                }

                // The digit in front of the separator is there also when it is a zero.
                var decimals = Math.Max(0, digits.Count - digits.Point);
                if (Math.Max(digits.Point, 1) + (decimals == 0 ? 0 : decimals + 1) <= PlainLength)
                {
                    GeneralFormat.AppendPlain(ref text, digits, separator);
                }
                else
                {
                    GeneralFormat.AppendScientific(ref text, digits, ScientificLength, separator);
                }
            }

            if (isPercent)
            {
                text.Append('%');
            }

            return text.ToString();
        }
        finally
        {
            text.Dispose();
        }
    }

    /// <summary>
    /// The day, the time or both, to the second; null for a number that is no date. The day 0 stands there only for a format that shows a day, and midnight only for
    /// one that shows a time.
    /// </summary>
    public static string? OfDate(double value, bool showsDay, bool showsTime, in FormatContext context)
    {
        if (value < 0 || value >= EndOfDays)
        {
            return null;
        }

        var seconds = (long)Math.Round(value * SecondsOfDay);
        var (days, time) = Math.DivRem(seconds, SecondsOfDay);
        var clock = showsTime || time != 0 ? TextOf(s_time, (double)time / SecondsOfDay, context) : null;
        if (!showsDay && days == 0)
        {
            return clock;
        }

        // Two spaces, as in Excel.
        return TextOf(NumberFormat.Parse(BuiltInFormats.CodeOf(14, context.Culture)!), days, context) is not { } date ? null
            : clock is null ? date
            : $"{date}  {clock}";
    }

    private static string? TextOf(NumberFormat format, double value, in FormatContext context) =>
        format.Format(CellValue.Num(value), context) is { IsOverflow: false, Text: var text } ? text : null;
}
