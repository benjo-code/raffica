using System.Buffers;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>
/// The ranges of a file as Excel reads them (probed 2026-12-23): besides "A1:B2" also whole columns ("A:B"), whole rows ("1:2") and dollar signs, in either order of
/// the corners. A whole column or row becomes the full rectangle, "A1:B1048576", which means the same to Excel and is what it writes itself.
/// </summary>
internal static class RangeText
{
    private static readonly SearchValues<char> s_letters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz");

    public static bool TryParse(ReadOnlySpan<char> text, out CellRange range)
    {
        if (CellRange.TryParse(text, out range))
        {
            return true;
        }

        var colon = text.IndexOf(':');
        if (!TryParseCorner(colon < 0 ? text : text[..colon], out var row, out var col))
        {
            return false;
        }

        var (otherRow, otherCol) = (row, col);
        if (colon < 0 ? row is null || col is null : !TryParseCorner(text[(colon + 1)..], out otherRow, out otherCol))
        {
            return false;
        }

        // Both corners have the same parts: a cell, a column or a row.
        if (row is null != otherRow is null || col is null != otherCol is null)
        {
            return false;
        }

        range = new CellRange(
            new CellRef(Math.Min(row ?? 0, otherRow ?? 0), Math.Min(col ?? 0, otherCol ?? 0)),
            new CellRef(Math.Max(row ?? 0, otherRow ?? CellRef.MaxRows - 1), Math.Max(col ?? 0, otherCol ?? CellRef.MaxColumns - 1)));
        return true;
    }

    // A column, a row or both, each with a dollar sign or without; what is missing is null.
    private static bool TryParseCorner(ReadOnlySpan<char> text, out int? row, out int? col)
    {
        (row, col) = (null, null);
        var rest = WithoutDollar(text);
        var letters = rest.IndexOfAnyExcept(s_letters);
        letters = letters < 0 ? rest.Length : letters;
        if (letters > 0)
        {
            // The parts are read as references of their own, "B1" and "A7", which checks them.
            if (letters > 3 || !CellRef.TryParse(string.Concat(rest[..letters], "1"), out var column))
            {
                return false;
            }

            col = column.Col;
            if (letters == rest.Length)
            {
                return true;
            }

            rest = WithoutDollar(rest[letters..]);
        }

        if (rest.Length > 7 || !CellRef.TryParse(string.Concat("A", rest), out var line))
        {
            return false;
        }

        row = line.Row;
        return true;
    }

    private static ReadOnlySpan<char> WithoutDollar(ReadOnlySpan<char> text) => text.StartsWith("$") ? text[1..] : text;
}
