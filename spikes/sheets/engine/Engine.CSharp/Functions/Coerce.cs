using System.Globalization;
using Engine.Common;

namespace Engine.CSharp.Functions;

/// <summary>Excel's coercion and comparison rules for scalars.</summary>
public static class Coerce
{
    static readonly DateTime s_epoch = new(1899, 12, 30);

    /// <summary>A value as a number: empty is 0, a logical 1 or 0, a text only when it reads as a number (or an ISO date or a percentage).</summary>
    public static bool ToNumber(in CellValue v, out double d, out ErrorKind err)
    {
        err = ErrorKind.None;
        switch (v.Kind)
        {
            case CellKind.Number: d = v.Number; return true;
            case CellKind.Bool: d = v.Number != 0 ? 1 : 0; return true;
            case CellKind.Empty: d = 0; return true;
            case CellKind.Error: d = 0; err = v.Error; return false;
            default:
                if (TryParseNumber(v.Text!, out d)) return true;
                err = ErrorKind.Value;
                return false;
        }
    }

    public static bool TryParseNumber(string s, out double d)
    {
        var t = s.AsSpan().Trim(' ');
        d = 0;
        if (t.Length == 0) return false;
        bool percent = false;
        if (t[^1] == '%') { percent = true; t = t[..^1].TrimEnd(' '); }
        if (double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out d)
            && !t.Contains(',') )
        {
            if (percent) d /= 100;
            return true;
        }
        if (!percent && t.Length == 10 && t[4] == '-' && t[7] == '-'
            && DateTime.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            d = Serial(dt);
            return true;
        }
        return false;
    }

    /// <summary>A value as text: numbers in Excel's General form (15 significant digits), logicals TRUE and FALSE.</summary>
    public static bool ToText(in CellValue v, out string s, out ErrorKind err)
    {
        err = ErrorKind.None;
        switch (v.Kind)
        {
            case CellKind.Text: s = v.Text!; return true;
            case CellKind.Number: s = General(v.Number); return true;
            case CellKind.Bool: s = v.Number != 0 ? "TRUE" : "FALSE"; return true;
            case CellKind.Empty: s = ""; return true;
            default: s = ""; err = v.Error; return false;
        }
    }

    public static string General(double d)
    {
        if (d == 0) return "0";
        if (Math.Abs(d) < 1e15 && d == Math.Floor(d)) return d.ToString("F0", CultureInfo.InvariantCulture);
        var s = d.ToString("G15", CultureInfo.InvariantCulture);
        if (s.Contains('E'))
        {
            // .NET writes 1E-07 and 1.5E+20, as Excel does; Excel shows a decimal for exponents down to -9 when it fits
            double a = Math.Abs(d);
            if (a >= 1e-9 && a < 1)
            {
                var f = d.ToString("0.###############", CultureInfo.InvariantCulture);
                if (f.Replace("-", "").Replace(".", "").TrimStart('0').Length <= 15) return f;
            }
        }
        return s;
    }

    public static bool ToBool(in CellValue v, out bool b, out ErrorKind err)
    {
        err = ErrorKind.None;
        switch (v.Kind)
        {
            case CellKind.Bool: case CellKind.Number: b = v.Number != 0; return true;
            case CellKind.Empty: b = false; return true;
            case CellKind.Error: b = false; err = v.Error; return false;
            default:
                if (v.Text!.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) { b = true; return true; }
                if (v.Text!.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) { b = false; return true; }
                b = false; err = ErrorKind.Value; return false;
        }
    }

    static int Rank(CellKind k) => k switch { CellKind.Number => 0, CellKind.Text => 1, CellKind.Bool => 2, _ => 3 };

    /// <summary>Excel's comparison of two non-error scalars: numbers below texts below logicals; an empty cell takes the other side's type (0, "", FALSE); texts ignore case.</summary>
    public static int Compare(in CellValue a, in CellValue b)
    {
        var x = a; var y = b;
        if (x.Kind == CellKind.Empty && y.Kind == CellKind.Empty) return 0;
        if (x.Kind == CellKind.Empty) x = Zero(y.Kind);
        if (y.Kind == CellKind.Empty) y = Zero(x.Kind);
        int rx = Rank(x.Kind), ry = Rank(y.Kind);
        if (rx != ry) return rx.CompareTo(ry);
        return x.Kind switch
        {
            CellKind.Text => Text(x.Text!, y.Text!),
            _ => x.Number.CompareTo(y.Number),
        };
    }

    static CellValue Zero(CellKind k) => k switch
    {
        CellKind.Text => CellValue.Str(""),
        CellKind.Bool => CellValue.Bool(false),
        _ => CellValue.Num(0),
    };

    /// <summary>Text order and equality as the spike implements them: case-insensitive, by code unit (Excel's collation differs for punctuation and accents).</summary>
    public static int Text(string a, string b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

    public static bool TextEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Equality as the lookup functions use it: same type, numbers exact, texts ignoring case.</summary>
    public static bool LookupEquals(in CellValue needle, in CellValue item)
    {
        if (needle.Kind != item.Kind) return false;
        return needle.Kind switch
        {
            CellKind.Number or CellKind.Bool => needle.Number == item.Number,
            CellKind.Text => TextEquals(needle.Text!, item.Text!),
            CellKind.Error => needle.Error == item.Error,
            _ => true,
        };
    }

    public static double Serial(DateTime dt) => (dt - s_epoch).TotalDays;

    /// <summary>Excel's serial date (1900 system) to a date; serial 60 is Excel's 29 February 1900 and reads as 1 March.</summary>
    public static bool FromSerial(double serial, out DateTime dt)
    {
        dt = default;
        if (serial < 0 || serial >= 2958466) return false;
        double day = Math.Floor(serial);
        // serial 1 is 1 January 1900; Excel counts a 29 February 1900 (serial 60) that never was
        var d = day < 60 ? new DateTime(1899, 12, 31).AddDays(day) : day == 60 ? new DateTime(1900, 2, 28) : s_epoch.AddDays(day);
        dt = d.AddMilliseconds(Math.Round((serial - day) * 86_400_000));
        return true;
    }

    /// <summary>Excel's wildcards: * any run, ? one character, ~ escapes; case-insensitive.</summary>
    public static bool HasWildcards(string s) => s.AsSpan().IndexOfAny("*?~") >= 0;

    public static bool WildcardMatch(string pattern, string text)
    {
        // iterative matching with back-tracking to the last '*'
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length)
            {
                char pc = pattern[p];
                if (pc == '*') { star = p++; mark = t; continue; }
                if (pc == '~' && p + 1 < pattern.Length && pattern[p + 1] is '*' or '?' or '~')
                {
                    if (char.ToUpperInvariant(pattern[p + 1]) == char.ToUpperInvariant(text[t])) { p += 2; t++; continue; }
                }
                else if (pc == '?' || char.ToUpperInvariant(pc) == char.ToUpperInvariant(text[t])) { p++; t++; continue; }
            }
            if (star < 0) return false;
            p = star + 1;
            t = ++mark;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}
