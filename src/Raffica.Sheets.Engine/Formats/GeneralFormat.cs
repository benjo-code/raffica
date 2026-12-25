namespace Raffica.Sheets.Engine.Formats;

/// <summary>The General form: as many digits as the width holds, and the scientific form where the plain one does not fit.</summary>
internal static class GeneralFormat
{
    /// <summary>The widest form; Excel does not count the sign in it.</summary>
    private const int FullWidth = 11;

    /// <summary>Below this power of ten the plain form is used only when it shows every digit.</summary>
    private const int SmallestPlainPower = -4;

    /// <summary>Writes a number of zero or more without its sign; false when the width does not hold it.</summary>
    public static bool Append(ref TextBuffer text, double value, bool hasSign, int width, string separator)
    {
        var room = width >= FullWidth ? FullWidth : width - (hasSign ? 1 : 0);
        if (room < 1)
        {
            return false;
        }

        var digits = DecimalDigits.Of(value);
        if (digits.IsZero)
        {
            text.Append('0');
            return true;
        }

        if (digits.Point - 1 >= SmallestPlainPower)
        {
            // The digit before the separator and the separator take room as well.
            var plain = digits.Rounded(Math.Max(0, room - Math.Max(digits.Point, 1) - 1));
            if (!plain.IsZero && plain.IntegerDigits <= room)
            {
                AppendPlain(ref text, plain, separator);
                return true;
            }
        }
        else if (digits.Count - digits.Point + 2 <= room)
        {
            AppendPlain(ref text, digits, separator);
            return true;
        }

        if (AppendScientific(ref text, digits, room, separator))
        {
            return true;
        }

        if (digits.Point > 0)
        {
            return false;
        }

        text.Append('0');
        return true;
    }

    /// <summary>Writes every digit without an exponent.</summary>
    public static void AppendPlain(ref TextBuffer text, DecimalDigits digits, string separator)
    {
        for (var power = Math.Max(digits.Point, 1) - 1; power >= 0; power--)
        {
            text.Append((char)('0' + digits.DigitAt(power)));
        }

        AppendDecimals(ref text, digits, 0, separator);
    }

    /// <summary>The digits below a power of ten, behind a separator when there are any.</summary>
    private static void AppendDecimals(ref TextBuffer text, DecimalDigits digits, int power, string separator)
    {
        var last = digits.Point - digits.Count;
        if (last < power)
        {
            text.Append(separator);
        }

        while (--power >= last)
        {
            text.Append((char)('0' + digits.DigitAt(power)));
        }
    }

    /// <summary>Writes the scientific form in at most so many characters; false when they do not hold it.</summary>
    public static bool AppendScientific(ref TextBuffer text, DecimalDigits digits, int room, string separator)
    {
        var rounded = RoundedFor(digits, digits.Point - 1, room);

        // Rounding up may give the next power of ten, whose exponent can be longer.
        var exponent = rounded.Point - 1;
        if (LeastLength(exponent) > room)
        {
            return false;
        }

        text.Append((char)('0' + rounded.DigitAt(exponent)));
        AppendDecimals(ref text, rounded, exponent, separator);
        text.Append('E');
        text.Append(exponent < 0 ? '-' : '+');
        var size = Math.Abs(exponent);
        if (size >= 100)
        {
            text.Append((char)('0' + (size / 100)));
        }

        text.Append((char)('0' + (size / 10 % 10)));
        text.Append((char)('0' + (size % 10)));
        return true;
    }

    private static DecimalDigits RoundedFor(DecimalDigits digits, int exponent, int room) =>
        digits.Rounded(Math.Max(0, room - LeastLength(exponent) - 1) - exponent);

    /// <summary>One digit, the E, the sign and an exponent of at least two digits.</summary>
    private static int LeastLength(int exponent) => Math.Abs(exponent) >= 100 ? 6 : 5;
}
