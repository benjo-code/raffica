using System.Globalization;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>
/// A number of zero or more as Excel sees it: at most 15 decimal digits d1 d2 d3 ... that stand for 0.d1d2d3... times ten to the power
/// of <see cref="Point"/>, with no zero at either end. Rounding works on these digits, so 1.005 is 1.01 with two decimals.
/// </summary>
internal readonly struct DecimalDigits
{
    private const int Precision = 15;

    private static readonly ulong[] s_powers = PowersOfTen();

    private readonly ulong _digits;

    private DecimalDigits(ulong digits, int count, int point)
    {
        while (digits != 0 && digits % 10 == 0)
        {
            digits /= 10;
            count--;
        }

        _digits = digits;
        Count = digits == 0 ? 0 : count;
        Point = digits == 0 ? 0 : point;
    }

    /// <summary>The digits up to the last that is not zero; none for zero.</summary>
    public int Count { get; }

    /// <summary>The digits before the decimal point; zero or less for a number below one.</summary>
    public int Point { get; }

    public bool IsZero => _digits == 0;

    /// <summary>Whether there is no digit but zeros behind the decimal point.</summary>
    public bool IsWhole => Count <= Point;

    /// <summary>The digits before the decimal point that are shown; none for a number below one.</summary>
    public int IntegerDigits => Math.Max(Point, 0);

    public static DecimalDigits Of(double value)
    {
        if (value == 0)
        {
            return default;
        }

        // d.dddddddddddddddd, then E, a sign and the exponent: two digits more than Excel has. A number exactly between two of 15 digits goes
        // down in Excel; whether it is one is seen only with more digits, so that rare case is read again.
        Span<char> text = stackalloc char[48];
        value.TryFormat(text, out var length, "E16", CultureInfo.InvariantCulture);
        if (text.Slice(Precision + 1, 2) is "50")
        {
            value.TryFormat(text, out length, "E30", CultureInfo.InvariantCulture);
        }

        text = text[..length];
        var exponentAt = text.IndexOf('E');
        var digits = (ulong)(text[0] - '0');
        foreach (var c in text.Slice(2, Precision - 1))
        {
            digits = (digits * 10) + (ulong)(c - '0');
        }

        var point = int.Parse(text[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) + 1;
        var rest = text[(Precision + 1)..exponentAt];
        if (rest[0] > '5' || (rest[0] == '5' && rest[1..].ContainsAnyExcept('0')))
        {
            digits++;
        }

        return digits == s_powers[Precision] ? new DecimalDigits(1, 1, point + 1) : new DecimalDigits(digits, Precision, point);
    }

    /// <summary>The number times ten to a power.</summary>
    public DecimalDigits Shifted(int power) => new(_digits, Count, Point + power);

    /// <summary>The number with so many decimals, a half rounded away from zero.</summary>
    public DecimalDigits Rounded(int decimals)
    {
        var keep = Point + decimals;
        if (keep >= Count)
        {
            return this;
        }

        if (keep < 0)
        {
            return default;
        }

        var divisor = s_powers[Count - keep];
        var kept = (_digits + (divisor / 2)) / divisor;
        return kept == s_powers[keep] ? new DecimalDigits(1, 1, Point + 1) : new DecimalDigits(kept, keep, Point);
    }

    public double ToDouble() => _digits * Math.Pow(10, Point - Count);

    /// <summary>The digit at a power of ten: 0 for the ones, -1 for the tenths.</summary>
    public int DigitAt(int power)
    {
        var index = Point - 1 - power;
        return index < 0 || index >= Count ? 0 : (int)(_digits / s_powers[Count - 1 - index] % 10);
    }

    private static ulong[] PowersOfTen()
    {
        var powers = new ulong[Precision + 1];
        powers[0] = 1;
        for (var i = 1; i < powers.Length; i++)
        {
            powers[i] = powers[i - 1] * 10;
        }

        return powers;
    }
}
