using System.Buffers;
using System.Globalization;
using System.Text;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Values;

/// <summary>Texts as Excel compares them.</summary>
internal static class ExcelText
{
    // Letters that are equal to two others, and the soft hyphen, which does not count.
    private static readonly (string Letter, string Same)[] s_same =
    [
        ("\u00DF", "ss"), ("\u1E9E", "ss"), ("\u00E6", "ae"), ("\u00C6", "ae"), ("\u0153", "oe"), ("\u0152", "oe"),
        ("\uFB00", "ff"), ("\uFB01", "fi"), ("\uFB02", "fl"), ("\uFB03", "ffi"), ("\uFB04", "ffl"), ("\u00AD", ""),
    ];

    private static readonly SearchValues<char> s_changed = SearchValues.Create(string.Concat(s_same.Select(s => s.Letter)));

    /// <summary>The text that a formula sees in a cell; null for an error.</summary>
    public static string? Of(in CellValue value, CultureInfo culture) => value.Kind switch
    {
        CellKind.Text => value.Text ?? string.Empty,
        CellKind.Number => ExcelNumbers.TextOf(value.Number, culture),
        CellKind.Bool => value.Number != 0 ? "TRUE" : "FALSE",
        CellKind.Error => null,
        _ => string.Empty,
    };

    /// <summary>A form in which two texts are equal without regard to case (<see cref="StringComparison.OrdinalIgnoreCase"/>) when Excel takes them for equal.</summary>
    public static string Fold(string text)
    {
        if (Ascii.IsValid(text))
        {
            return text;
        }

        if (text.AsSpan().ContainsAny(s_changed))
        {
            foreach (var (letter, same) in s_same)
            {
                text = text.Replace(letter, same, StringComparison.Ordinal);
            }
        }

        try
        {
            return text.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // Half of a surrogate pair.
            return text;
        }
    }

    public static bool AreEqual(string a, string b) => string.Equals(Fold(a), Fold(b), StringComparison.OrdinalIgnoreCase);

    // Apostrophes, hyphens and dashes, in the order in which texts that differ only in them stand.
    private const string Marks = "'\uFF07-\uFF0D\u2212\u2010\u2011\u2012\u2013\u2014\u2015";

    // The signs in Excel's order; all of them come before the digits and letters. A culture orders them otherwise.
    private const string Signs =
        " \u00A0!\"#$%&()*,./:;?@[\\]^_`{|}~\u00A1\u00A6\u00A8\u00AF\u00B4\u00B8\u00BF\u2018\u2019\u201A\u201C\u201D\u201E\u2039\u203A\u00A2\u00A3\u00A4\u00A5\u20AC"
        + "+<=>\u00B1\u00AB\u00BB\u00D7\u00F7\u00A7\u00A9\u00AC\u00AE\u00B0\u00B5\u00B6\u00B7\u2026\u2020\u2021\u2022\u2030\u00BC\u00BD\u00BE";

    private static readonly SearchValues<char> s_marks = SearchValues.Create(Marks);
    private static readonly SearchValues<char> s_signs = SearchValues.Create(Signs);

    /// <summary>
    /// The order of two texts without regard to case. Signs come before digits and letters, in Excel's order. Hyphens, dashes and apostrophes count only
    /// between texts that are equal without them, and the text with more of them comes later.
    /// </summary>
    public static int Compare(string a, string b, CultureInfo culture)
    {
        (a, b) = (Fold(a), Fold(b));
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var (left, right) = (WithoutMarks(a), WithoutMarks(b));
        var order = CompareWithSigns(left, right, culture.CompareInfo);
        order = order != 0 ? order : (a.Length - left.Length).CompareTo(b.Length - right.Length);
        order = order != 0 || a.Length == left.Length ? order : CompareMarks(a, b);
        return order != 0 ? order : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Has the system read how the culture orders texts, which it does with the first comparison and which takes 10 ms and more.</summary>
    public static void Prepare(CultureInfo culture)
    {
        // One comparison for each of the two ways in which it is asked.
        Compare("a", "b", culture);
        Compare("a b", "a c", culture);
    }

    // As the culture orders two texts, but with the signs where Excel has them: first the letters and signs alone, then the accents.
    private static int CompareWithSigns(string a, string b, CompareInfo culture)
    {
        if (!a.AsSpan().ContainsAny(s_signs) && !b.AsSpan().ContainsAny(s_signs))
        {
            return culture.Compare(a, b, CompareOptions.IgnoreCase);
        }

        var (i, j) = (0, 0);
        while (i < a.Length && j < b.Length)
        {
            var (left, right) = (Signs.IndexOf(a[i], StringComparison.Ordinal), Signs.IndexOf(b[j], StringComparison.Ordinal));
            if (left >= 0 || right >= 0)
            {
                if (left != right)
                {
                    // One sign beside a letter or digit comes first.
                    return left < 0 ? 1 : right < 0 ? -1 : left.CompareTo(right);
                }

                (i, j) = (i + 1, j + 1);
                continue;
            }

            var (end, other) = (NextSign(a, i), NextSign(b, j));
            var order = culture.Compare(a.AsSpan(i, end - i), b.AsSpan(j, other - j), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
            if (order != 0)
            {
                return order;
            }

            (i, j) = (end, other);
        }

        var rest = (i < a.Length).CompareTo(j < b.Length);
        return rest != 0 ? rest : culture.Compare(a, b, CompareOptions.IgnoreCase);
    }

    private static int NextSign(string text, int start)
    {
        var next = text.AsSpan(start).IndexOfAny(s_signs);
        return next < 0 ? text.Length : start + next;
    }

    // Of two texts with as many marks, the one whose first differing mark stands later in the list comes later.
    private static int CompareMarks(string a, string b)
    {
        var (i, j) = (a.AsSpan().IndexOfAny(s_marks), b.AsSpan().IndexOfAny(s_marks));
        while (i >= 0 && j >= 0)
        {
            var order = Marks.IndexOf(a[i], StringComparison.Ordinal).CompareTo(Marks.IndexOf(b[j], StringComparison.Ordinal));
            if (order != 0)
            {
                return order;
            }

            (i, j) = (NextMark(a, i + 1), NextMark(b, j + 1));
        }

        return 0;
    }

    private static int NextMark(string text, int start)
    {
        var next = text.AsSpan(start).IndexOfAny(s_marks);
        return next < 0 ? -1 : start + next;
    }

    private static string WithoutMarks(string text)
    {
        if (!text.AsSpan().ContainsAny(s_marks))
        {
            return text;
        }

        var kept = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!s_marks.Contains(c))
            {
                kept.Append(c);
            }
        }

        return kept.ToString();
    }
}
