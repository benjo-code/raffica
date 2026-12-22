using System.Globalization;

namespace ReadBench.Csv;

public enum ColumnType : byte { Empty, Text, Number, Date, Bool }

public enum DateStyle : byte { None, Iso, German }

/// <summary>
/// The rule of the import (spec section 2, "values stay as they are"): a column becomes Number, Date or Bool only when every
/// non-empty value of it parses as that type AND prints back to exactly the same text; otherwise it is Text. So a typed cell
/// always shows the characters of the file, and anything that would lose a character stays text: <c>0443</c> (prints 443),
/// <c>1.10</c> (1.1), <c>80-443</c> (no number), <c>1.2.10</c>, a 17-digit id (prints rounded), <c>+5</c> (5), <c>1e3</c>
/// (1000). Empty cells take no part (an all-empty column is Empty). The header (the first record) is never typed.
///
/// Number: an optional '-', digits, at most one decimal mark (the file's detected one; the other mark is a character, so in a
/// comma-decimal file <c>1.5</c> is no number), an optional exponent; printed back as the shortest round-trip form with the
/// decimal mark. Date: <c>yyyy-MM-dd</c> (ISO) or <c>dd.MM.yyyy</c> (German), every value of the column in the same one of
/// the two, a real date from 1900-03-01 (before it Excel's serial numbers have the 1900 leap-year bug); stored as Excel's
/// serial number and shown in its own style. Bool: <c>TRUE</c> or <c>FALSE</c> exactly as Excel prints them.
///
/// A value starting with '=', '+', '-' or '@' never becomes a formula: the import has no formula path at all (a value like
/// <c>-5</c> may still be a number, because it prints back the same).
/// </summary>
public static class ColumnTyper
{
    public const byte NumberFlag = 1, IsoFlag = 2, GermanFlag = 4, BoolFlag = 8, AllFlags = 15, SeenFlag = 0x80;

    static readonly DateOnly Epoch = new(1899, 12, 30);
    static readonly DateOnly FirstDate = new(1900, 3, 1);

    /// <summary>Narrows a column's candidate flags by one value (bytes of an ASCII-compatible encoding, unquoted content).</summary>
    public static byte Observe(byte flags, ReadOnlySpan<byte> value, byte mark)
    {
        if (value.Length == 0) return flags;
        flags |= SeenFlag;
        if ((flags & AllFlags) == 0) return flags;
        if ((flags & NumberFlag) != 0 && !TryNumber(value, mark, out _)) flags &= unchecked((byte)~NumberFlag);
        if ((flags & IsoFlag) != 0 && !TryDate(value, DateStyle.Iso, out _)) flags &= unchecked((byte)~IsoFlag);
        if ((flags & GermanFlag) != 0 && !TryDate(value, DateStyle.German, out _)) flags &= unchecked((byte)~GermanFlag);
        if ((flags & BoolFlag) != 0 && !TryBool(value, out _)) flags &= unchecked((byte)~BoolFlag);
        return flags;
    }

    public static (ColumnType, DateStyle) Decide(byte flags)
    {
        if ((flags & SeenFlag) == 0) return (ColumnType.Empty, DateStyle.None);
        if ((flags & NumberFlag) != 0) return (ColumnType.Number, DateStyle.None);
        if ((flags & IsoFlag) != 0) return (ColumnType.Date, DateStyle.Iso);
        if ((flags & GermanFlag) != 0) return (ColumnType.Date, DateStyle.German);
        if ((flags & BoolFlag) != 0) return (ColumnType.Bool, DateStyle.None);
        return (ColumnType.Text, DateStyle.None);
    }

    public static bool TryNumber(ReadOnlySpan<byte> s, byte mark, out double value)
    {
        value = 0;
        int n = s.Length;
        if (n == 0 || n > 40) return false;
        if (!(s[0] == '-' || (s[0] >= '0' && s[0] <= '9'))) return false;
        Span<byte> tmp = stackalloc byte[40];
        for (int i = 0; i < n; i++)
        {
            byte b = s[i];
            if (b >= '0' && b <= '9' || b == '-' || b == '+' || b == 'E' || b == 'e') tmp[i] = b;
            else if (b == mark) tmp[i] = (byte)'.';
            else return false;
        }
        if (!double.TryParse(tmp[..n], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture, out value)) return false;
        if (!double.IsFinite(value)) return false;
        // More than 15 significant digits is Text, also when the double holds it exactly (a 16-digit id below 2^53): Excel keeps
        // 15 digits, so such a number would change in an XLSX and in Excel's eyes.
        int significant = 0;
        bool leading = true;
        for (int i = 0; i < n; i++)
        {
            byte b = s[i];
            if (b == 'E' || b == 'e') break;
            if (b < '0' || b > '9') continue;
            if (leading && b == '0') continue;
            leading = false;
            significant++;
        }
        if (significant > 15) return false;
        Span<byte> back = stackalloc byte[40];
        if (!value.TryFormat(back, out int w, "R", CultureInfo.InvariantCulture) || w != n) return false;
        for (int i = 0; i < n; i++)
        {
            byte b = back[i] == '.' ? mark : back[i];
            if (b != s[i]) return false;
        }
        return true;
    }

    public static bool TryDate(ReadOnlySpan<byte> s, DateStyle style, out double serial)
    {
        serial = 0;
        if (s.Length != 10) return false;
        int y, m, d;
        if (style == DateStyle.Iso)
        {
            if (s[4] != '-' || s[7] != '-') return false;
            if (!Digits(s[..4], out y) || !Digits(s.Slice(5, 2), out m) || !Digits(s.Slice(8, 2), out d)) return false;
        }
        else
        {
            if (s[2] != '.' || s[5] != '.') return false;
            if (!Digits(s[..2], out d) || !Digits(s.Slice(3, 2), out m) || !Digits(s.Slice(6, 4), out y)) return false;
        }
        if (y < 1900 || m < 1 || m > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return false;
        var date = new DateOnly(y, m, d);
        if (date < FirstDate) return false;
        serial = date.DayNumber - Epoch.DayNumber;
        return true;   // four, two and two digits of a real date print back the same
    }

    public static bool TryBool(ReadOnlySpan<byte> s, out bool value)
    {
        value = s.SequenceEqual("TRUE"u8);
        return value || s.SequenceEqual("FALSE"u8);
    }

    static bool Digits(ReadOnlySpan<byte> s, out int v)
    {
        v = 0;
        foreach (byte b in s)
        {
            if (b < '0' || b > '9') return false;
            v = v * 10 + (b - '0');
        }
        return true;
    }

    /// <summary>The text a typed cell shows: the same characters the file holds (that is what typing requires).</summary>
    public static string Show(ColumnType type, DateStyle style, double number, char mark)
    {
        switch (type)
        {
            case ColumnType.Number:
                {
                    var t = number.ToString("R", CultureInfo.InvariantCulture);
                    return mark == '.' ? t : t.Replace('.', mark);
                }
            case ColumnType.Date:
                {
                    var date = DateOnly.FromDayNumber(Epoch.DayNumber + (int)number);
                    return style == DateStyle.Iso
                        ? date.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture)
                        : date.ToString("dd'.'MM'.'yyyy", CultureInfo.InvariantCulture);
                }
            case ColumnType.Bool: return number != 0 ? "TRUE" : "FALSE";
            default: return "";
        }
    }
}
