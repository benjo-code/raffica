using System.Globalization;
using System.Text;
using System.Xml;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Entry;

/// <summary>
/// Whether a file can hold the references of a formula as they were typed. The engine reads those to tables, to several sheets and to other workbooks without looking
/// at them, and some would be lost: Excel makes #REF! of "Table1[@Qty]" in a file, and does not open one that names a link it does not have (probed 2026-12-28).
/// </summary>
internal static class TypedReferences
{
    private static readonly string[] s_tableParts = ["#All", "#Data", "#Headers", "#Totals", "#This Row"];

    /// <summary>Whether a formula that was read can be written as it is.</summary>
    /// <param name="fileText">The formula in the form of the file, without "=".</param>
    /// <param name="workbook">The workbook it is for.</param>
    public static bool CanBeWritten(string fileText, Workbook workbook) =>
        Lexer.Read(fileText).TrueForAll(token => token.Unsupported switch
        {
            NotSupported.None => true,
            NotSupported.ExternalReference => HasLink(fileText.AsSpan(token.Start, token.Length), workbook),
            NotSupported.StructuredReference => HasColumns(fileText.Substring(token.Start, token.Length), workbook),
            NotSupported.SheetSpan => HasSheets(fileText.Substring(token.Start, token.Length), workbook),
            _ => false,
        });

    /// <summary>A file names another workbook by the number of its link, and itself by 0.</summary>
    private static bool HasLink(ReadOnlySpan<char> reference, Workbook workbook)
    {
        var (open, close) = (reference.IndexOf('['), reference.IndexOf(']'));
        return close > open && int.TryParse(reference[(open + 1)..close], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && (number == 0 || number <= CountLinks(workbook));
    }

    private static int CountLinks(Workbook workbook)
    {
        if (workbook.Unknown.Elements.FirstOrDefault(element => element.LocalName == "externalReferences") is not { } links)
        {
            return 0;
        }

        try
        {
            using var reader = UnknownXml.Open(links);
            var count = 0;
            while (reader.Read())
            {
                count += reader is { NodeType: XmlNodeType.Element, Depth: 1, LocalName: "externalReference" } ? 1 : 0;
            }

            return count;
        }
        catch (XmlException)
        {
            return 0;
        }
    }

    /// <summary>"First:Last!A1" or "'First sheet:Last sheet'!A1".</summary>
    private static bool HasSheets(string reference, Workbook workbook)
    {
        var sheets = reference[..reference.LastIndexOf('!')];
        sheets = sheets.StartsWith('\'') ? sheets[1..^1].Replace("''", "'", StringComparison.Ordinal) : sheets;
        return Array.TrueForAll(sheets.Split(':'), name => workbook.Sheets.Any(sheet => sheet.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>"Table[]", "Table[part]" or "Table[[part],[part]:[part]]", where a part is a column of the table or one of the names with "#".</summary>
    private static bool HasColumns(string reference, Workbook workbook)
    {
        var open = reference.IndexOf('[', StringComparison.Ordinal);
        var table = workbook.Sheets.SelectMany(sheet => sheet.Tables).FirstOrDefault(each => each.Name.AsSpan().Equals(reference.AsSpan(0, open), StringComparison.OrdinalIgnoreCase));
        if (table is null)
        {
            return false;
        }

        var inside = reference.AsSpan(open + 1, reference.Length - open - 2);
        if (inside.IsEmpty || !inside.StartsWith("["))
        {
            return inside.IsEmpty || IsPart(inside, table);
        }

        while (true)
        {
            var end = EndOfPart(inside);
            if (end < 0 || !IsPart(inside[1..end], table))
            {
                return false;
            }

            inside = inside[(end + 1)..];
            if (inside.IsEmpty)
            {
                return true;
            }

            if (inside.Length < 2 || inside[0] is not (',' or ':') || inside[1] != '[')
            {
                return false;
            }

            inside = inside[1..];
        }
    }

    /// <summary>The place of the "]" that closes the "[" at the start, -1 for none; an apostrophe says that the next character is one of the name.</summary>
    private static int EndOfPart(ReadOnlySpan<char> text)
    {
        for (var i = 1; i < text.Length; i++)
        {
            if (text[i] == ']')
            {
                return i;
            }

            i += text[i] == '\'' ? 1 : 0;
        }

        return -1;
    }

    private static bool IsPart(ReadOnlySpan<char> part, SheetTable table)
    {
        if (part.StartsWith("#"))
        {
            return s_tableParts.Contains(part.ToString(), StringComparer.OrdinalIgnoreCase);
        }

        // "@" is typed for the row of the formula. In a name it has an apostrophe.
        if (part.StartsWith("@"))
        {
            return false;
        }

        var name = new StringBuilder(part.Length);
        for (var i = 0; i < part.Length; i++)
        {
            i += part[i] == '\'' && i + 1 < part.Length ? 1 : 0;
            name.Append(part[i]);
        }

        return table.Columns.Contains(name.ToString(), StringComparer.OrdinalIgnoreCase);
    }
}
