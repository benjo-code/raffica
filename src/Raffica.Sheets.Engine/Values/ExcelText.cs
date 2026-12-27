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

    /// <summary>
    /// The order of two texts without regard to case. Hyphens and apostrophes count only between texts that are equal without them, and the text with
    /// more of them comes later.
    /// </summary>
    public static int Compare(string a, string b, CultureInfo culture)
    {
        (a, b) = (Fold(a), Fold(b));
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var (left, right) = (WithoutMarks(a), WithoutMarks(b));
        var order = culture.CompareInfo.Compare(left, right, CompareOptions.IgnoreCase);
        order = order != 0 ? order : (a.Length - left.Length).CompareTo(b.Length - right.Length);
        return order != 0 ? order : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static string WithoutMarks(string text) => text.AsSpan().ContainsAny('-', '\'')
        ? text.Replace("-", string.Empty, StringComparison.Ordinal).Replace("'", string.Empty, StringComparison.Ordinal)
        : text;
}
