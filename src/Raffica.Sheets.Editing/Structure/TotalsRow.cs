using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// Keeps what a table says of its row of totals in step with the cells there: Excel does not open a file in which a column says another text than its cell has, or says
/// nothing of a formula (probed 2026-12-29). A constant that is no text fits only where the column names a function; Excel makes a text of it, which is refused here.
/// </summary>
internal static class TotalsRow
{
    // Excel took 8,192 and refused 16,384. A column that says nothing may have any text in its cell.
    private const int MaxLabel = 8192;

    private static readonly Dictionary<string, string> s_functions = new(StringComparer.Ordinal)
    {
        ["101"] = "average",
        ["102"] = "countNums",
        ["103"] = "count",
        ["104"] = "max",
        ["105"] = "min",
        ["107"] = "stdDev",
        ["109"] = "sum",
        ["110"] = "var",
    };

    /// <summary>The tables whose totals an edit can have to do with: those with one in the ranges, or all when cells have moved.</summary>
    public static List<SheetTable> In(Worksheet sheet, List<CellRange> ranges, bool moves) =>
        [.. sheet.Tables.Where(table => table.HasTotals && (moves || ranges.Exists(CellsOf(table).Overlaps)))];

    /// <summary>The cells of totals that a table cannot say anything right of.</summary>
    public static int Misfits(Worksheet sheet, List<CellRange> ranges, bool moves) => In(sheet, ranges, moves).Sum(table => Follow(sheet, table, ranges, out _));

    /// <summary>The tables with one of their totals in the ranges that cannot be brought in line, because what they say cannot be read.</summary>
    public static int Unreadable(Worksheet sheet, List<CellRange> ranges, bool moves) => In(sheet, ranges, moves: false).Count(table => !TryColumns(table, out _, out _));

    /// <summary>Brings the tables in line with the cells. Gives the cells of which they cannot say anything right.</summary>
    public static int Follow(Worksheet sheet, List<CellRange> ranges, bool moves)
    {
        var asked = In(sheet, ranges, moves);
        if (asked.Count == 0)
        {
            return 0;
        }

        var (misfits, now) = (0, sheet.Tables.ToList());
        foreach (var table in asked)
        {
            misfits += Follow(sheet, table, ranges, out var xml);
            if (xml != table.Xml)
            {
                now[now.IndexOf(table)] = table with { Xml = xml };
            }
        }

        var changes = new List<Action>();
        SheetLists.Note(sheet.Tables, now, changes);
        changes.ForEach(change => change());
        return misfits;
    }

    private static CellRange CellsOf(SheetTable table) => table.Range with { First = table.Range.First with { Row = table.Range.Last.Row } };

    private static int Follow(Worksheet sheet, SheetTable table, List<CellRange> ranges, out string xml)
    {
        xml = table.Xml;
        if (!TryColumns(table, out var root, out var columns))
        {
            // One that the edit does not touch may stay as it is, see Unreadable.
            return 0;
        }

        var misfits = 0;
        for (var i = 0; i < columns.Count; i++)
        {
            var at = new CellRef(table.Range.Last.Row, table.Range.First.Col + i);
            misfits += TryFollow(sheet, table, i, columns[i], at, ranges.Exists(range => range.Contains(at))) ? 0 : 1;
        }

        xml = KeptXml.TextOf(root);
        return misfits;
    }

    private static bool TryColumns(SheetTable table, [NotNullWhen(true)] out XElement? root, out List<XElement> columns)
    {
        columns = KeptXml.TryParse(table.Xml, out root) ? [.. TableFollower.Columns(root)] : [];
        return root is not null && columns.Count == table.Columns.Count;
    }

    private static bool TryFollow(Worksheet sheet, SheetTable table, int column, XElement element, CellRef at, bool isEdited)
    {
        var said = element.Attribute("totalsRowFunction")?.Value is { } name and not "none" ? name : null;
        if (sheet.Cells.Formula(at.Row, at.Col) is >= 0 and var id)
        {
            var kind = sheet.Formulas[id].Kind;
            if (kind == FormulaKind.DataTable || sheet.FormulaText(at) is not { } formula)
            {
                return false;
            }

            if (said != "custom" || isEdited)
            {
                var isArray = kind == FormulaKind.Array;
                var function = isArray ? null : FunctionOf(formula, table.Name, table.Columns[column]);
                Say(element, null, function ?? "custom", function is null ? formula : null, isArray);
            }

            return true;
        }

        // Excel takes any constant where a function is said, so one that was there already stays as it is.
        var fits = said is not null and not "custom";
        var value = sheet.Cells.Get(at.Row, at.Col);
        switch (value.Kind)
        {
            case CellKind.Empty when isEdited || said == "custom":
                Say(element, null, null, null, false);
                return true;
            case CellKind.Text when isEdited || !fits:
                Say(element, value.Text is { Length: > 0 } text && EscapedText.EscapeInTable(text) is { Length: <= MaxLabel } label ? label : null, null, null, false);
                return true;
            case CellKind.Empty or CellKind.Text:
                return true;
            default:
                return fits;
        }
    }

    private static void Say(XElement column, string? label, string? function, string? formula, bool isArray)
    {
        column.SetAttributeValue("totalsRowLabel", label);
        column.SetAttributeValue("totalsRowFunction", function);
        column.Elements(KeptXml.Main + "totalsRowFormula").Remove();
        if (formula is null)
        {
            return;
        }

        var element = new XElement(KeptXml.Main + "totalsRowFormula", isArray ? new XAttribute("array", 1) : null, EscapedText.Escape(formula));
        if (column.Element(KeptXml.Main + "calculatedColumnFormula") is { } before)
        {
            before.AddAfterSelf(element);
        }
        else
        {
            column.AddFirst(element);
        }
    }

    // "SUBTOTAL(109,Table[Column])" is what Excel writes for a function that a user chooses from its list. One that is not recognized is a formula like any other.
    private static string? FunctionOf(string formula, string table, string column)
    {
        const string Start = "SUBTOTAL(";
        var open = Start.Length + 4 + table.Length;
        if (formula.Length <= open + 2 || !formula.StartsWith(Start, StringComparison.OrdinalIgnoreCase) || formula[Start.Length + 3] != ','
            || !s_functions.TryGetValue(formula.Substring(Start.Length, 3), out var function)
            || !formula.AsSpan(open - table.Length, table.Length).Equals(table, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return string.Create(CultureInfo.InvariantCulture, $"[{ColumnReferences.Written(column, hasOwnBrackets: false)}])").AsSpan().Equals(formula.AsSpan(open), StringComparison.OrdinalIgnoreCase)
            ? function
            : null;
    }
}
