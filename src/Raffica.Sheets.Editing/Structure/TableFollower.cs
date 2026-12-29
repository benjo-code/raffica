using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>The text of a formula afterwards. False when it cannot be followed.</summary>
internal delegate bool FormulaChange(string text, bool isArray, out string now);

/// <summary>
/// Makes the tables of a sheet follow a shift: the range, the columns with new ones for inserted cells, the filter, the order, and the formulas that a table keeps for
/// its columns. The XML of a table says the same as its other properties afterwards, so that a save has nothing to find out.
/// </summary>
internal sealed class TableFollower(Worksheet sheet, FormulaFollower follower, Shift shift)
{
    // Excel takes no longer text for a header.
    internal const int MaxName = 255;

    private readonly ShiftPlaces _places = new(shift);
    private readonly bool _movesHere = sheet.Index == shift.Sheet;
    private readonly ElementFollower _elements = new(follower, sheet.Index, shift);

    /// <summary>The texts of the headers of new columns, at their places after the shift.</summary>
    public List<(CellRef At, string Text)> Headers { get; } = [];

    /// <summary>The formulas of the columns of a table in its new rows, at their places after the shift.</summary>
    public List<(CellRef At, string Text)> Formulas { get; } = [];

    /// <summary>
    /// Says why a shift cannot be made for a table, before anything else is asked, and tells the follower of formulas which tables and columns go: that has to be known
    /// before the first formula is followed.
    /// </summary>
    public EditRefusal Check()
    {
        if (!_movesHere)
        {
            return EditRefusal.None;
        }

        foreach (var table in sheet.Tables.Where(table => table.Range.Overlaps(_places.Region)))
        {
            var range = table.Range;
            var isCovered = _places.AlongRows
                ? _places.Area.First.Col <= range.First.Col && _places.Area.Last.Col >= range.Last.Col
                : _places.Area.First.Row <= range.First.Row && _places.Area.Last.Row >= range.Last.Row;
            if (!isCovered)
            {
                return EditRefusal.SplitsTable;
            }

            if (_places.IsInsert)
            {
                if (_places.Along(range.Last) + _places.Count >= _places.Limit)
                {
                    return EditRefusal.WouldPushCellsOff;
                }

                continue;
            }

            if (_places.Area.Contains(range))
            {
                follower.Lose(table.Name, []);
                continue;
            }

            if (!_places.AlongRows)
            {
                var lost = table.Columns.Where((_, i) => _places.MoveLine(range.First.Col + i) < 0).ToList();
                if (lost.Count > 0)
                {
                    follower.Lose(table.Name, lost);
                }

                continue;
            }

            if (table.HasHeader && _places.Area.Contains(range.First))
            {
                return EditRefusal.TableHeader;
            }

            // Excel keeps an empty row then, so it does not delete what it was asked to.
            var (first, last) = Body(table);
            if (first <= last && _places.First <= first && _places.First + _places.Count > last)
            {
                return EditRefusal.SplitsTable;
            }
        }

        return EditRefusal.None;
    }

    /// <summary>The tables after the shift, the same objects for those that stay as they are. False when one cannot be followed.</summary>
    public bool TryFollow(out List<SheetTable> tables)
    {
        tables = [];
        foreach (var table in sheet.Tables)
        {
            var moves = _movesHere && table.Range.Overlaps(_places.Region);
            if (moves && !_places.IsInsert && _places.Area.Contains(table.Range))
            {
                continue;
            }

            if (!moves && !MayHaveFormulas(table))
            {
                tables.Add(table);
                continue;
            }

            if (!KeptXml.TryParse(table.Xml, out var root) || !TryFormulas(root, (string text, bool isArray, out string now) => follower.TryFollow(sheet.Index, text, out now, isArray)))
            {
                return false;
            }

            var now = table;
            if (moves && !TryPlace(root, ref now))
            {
                return false;
            }

            var xml = KeptXml.TextOf(root);
            tables.Add(xml == table.Xml ? now : now with { Xml = xml });
        }

        return true;
    }

    /// <summary>Whether a table can keep a formula for its columns.</summary>
    internal static bool MayHaveFormulas(SheetTable table) => table.Xml.Contains("Formula>", StringComparison.Ordinal) || table.Xml.Contains("Formula ", StringComparison.Ordinal);

    /// <summary>Follows the formulas that the table keeps for new rows and for the totals.</summary>
    internal static bool TryFormulas(XElement root, FormulaChange change)
    {
        foreach (var formula in Columns(root).Elements().Where(each => each.Name.LocalName is "calculatedColumnFormula" or "totalsRowFormula" && !each.IsEmpty))
        {
            if (!change(formula.Value, IsArray(formula), out var text))
            {
                return false;
            }

            if (text != formula.Value)
            {
                formula.Value = text;
            }
        }

        return true;
    }

    private bool TryPlace(XElement root, ref SheetTable table)
    {
        var (old, columns) = (table, Columns(root).ToList());
        var box = Box.Of(table.Range);
        if (columns.Count != table.Columns.Count || columns.Count != table.Range.Columns || new ShiftRules(shift).OnSource(ref box, isRange: true) != ShiftOutcome.Kept)
        {
            return false;
        }

        var range = new CellRange(new CellRef(box.Rows.First, box.Columns.First), new CellRef(box.Rows.Last, box.Columns.Last));
        var hasTotals = table.HasTotals && _places.MoveLine(table.Range.Last.Row) is var last && (!_places.AlongRows || last >= 0);
        table = table with { Range = range, HasTotals = hasTotals };
        root.SetAttributeValue("ref", range.ToString());
        if (old.HasTotals && !hasTotals)
        {
            root.SetAttributeValue("totalsRowCount", null);
            root.SetAttributeValue("totalsRowShown", "0");
            foreach (var column in columns)
            {
                column.Attributes().Where(a => a.Name.LocalName is "totalsRowFunction" or "totalsRowLabel").Remove();
                column.Elements(KeptXml.Main + "totalsRowFormula").Remove();
            }
        }

        if (root.Element(KeptXml.Main + "sortState") is { } sort)
        {
            switch (_elements.SortState(sort))
            {
                case Followed.Gone:
                    sort.Remove();
                    break;
                case Followed.Refused:
                    return false;
                default:
                    // A row that is inserted right below the header belongs to what is sorted.
                    if (table.HasHeader && KeptXml.TryRange(sort.Attribute("ref"), out var rows) && rows.Last.Row > range.First.Row)
                    {
                        sort.SetAttributeValue("ref", (rows with { First = rows.First with { Row = range.First.Row + 1 } }).ToString());
                    }

                    break;
            }
        }

        if (root.Element(KeptXml.Main + "autoFilter") is { } filter)
        {
            if (_elements.Filter(filter) != Followed.Kept)
            {
                return false;
            }

            // The filter does not take in the row of totals.
            filter.SetAttributeValue("ref", (hasTotals ? range with { Last = range.Last with { Row = range.Last.Row - 1 } } : range).ToString());
        }

        if (!_places.AlongRows)
        {
            return TryColumns(root, columns, old, ref table);
        }

        if (_places.IsInsert && _places.First > old.Range.First.Row)
        {
            return TryRows(columns, old);
        }

        return true;
    }

    /// <summary>Takes deleted columns out and gives inserted ones a name: that of the one on the left with a number.</summary>
    private bool TryColumns(XElement root, List<XElement> columns, SheetTable old, ref SheetTable table)
    {
        var first = old.Range.First.Col;
        var at = _places.First - first;
        if (_places.IsInsert ? at <= 0 : !columns.Where((_, i) => _places.MoveLine(first + i) < 0).Any())
        {
            return true;
        }

        // The columns of these belong to those of a query or of an XML map.
        if (root.Attribute("tableType") is { Value: not "worksheet" })
        {
            return false;
        }

        var names = old.Columns.ToList();
        if (_places.IsInsert)
        {
            var ids = columns.Select(column => int.TryParse(column.Attribute("id")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0).ToList();
            var (used, number, next) = (names.ToHashSet(StringComparer.OrdinalIgnoreCase), 2, ids.Max());
            var left = names[at - 1];
            var before = columns[at - 1];
            for (var i = 0; i < _places.Count; i++)
            {
                string name;
                do
                {
                    name = string.Create(CultureInfo.InvariantCulture, $"{left}{number++}");
                }
                while (!used.Add(name));

                if (name.Length > MaxName)
                {
                    return false;
                }

                var column = new XElement(KeptXml.Main + "tableColumn", new XAttribute("id", ++next), new XAttribute("name", Escaped(name)));
                before.AddAfterSelf(column);
                before = column;
                names.Insert(at + i, name);
                if (old.HasHeader)
                {
                    Headers.Add((old.Range.First with { Col = first + at + i }, name));
                }
            }
        }
        else
        {
            for (var i = columns.Count - 1; i >= 0; i--)
            {
                if (_places.MoveLine(first + i) < 0)
                {
                    columns[i].Remove();
                    names.RemoveAt(i);
                }
            }
        }

        root.Element(KeptXml.Main + "tableColumns")!.SetAttributeValue("count", names.Count);
        table = table with { Columns = names };
        return true;
    }

    /// <summary>
    /// Gives the new rows the formulas of their columns: the one that the table keeps when it is the same for every row, else that of the row above or below.
    /// </summary>
    private bool TryRows(List<XElement> columns, SheetTable old)
    {
        var (first, last) = Body(old);
        if (first > last || _places.First > last + 1)
        {
            return true;
        }

        var beside = _places.First > first ? _places.First - 1 : _places.First;
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i].Element(KeptXml.Main + "calculatedColumnFormula") is not { IsEmpty: false } formula || IsArray(formula))
            {
                continue;
            }

            var place = new CellRef(beside, old.Range.First.Col + i);
            var references = new List<Token>();
            if (!FormulaFollower.TryReferences(formula.Value, references))
            {
                return false;
            }

            var (text, distance) = (formula.Value, (int?)null);
            if (references.Exists(token => IsRelative(token.First) || IsRelative(token.Last)))
            {
                var id = sheet.Cells.Formula(place.Row, place.Col);
                if (id < 0 || sheet.Formulas[id].Kind is not (FormulaKind.Normal or FormulaKind.Shared))
                {
                    continue;
                }

                if (!follower.TryFollow(sheet.Index, sheet.Formulas.TextAt(id, place), out text))
                {
                    return false;
                }

                distance = _places.MoveLine(beside);
            }

            for (var row = _places.First; row < _places.First + _places.Count; row++)
            {
                Formulas.Add((place with { Row = row }, distance is { } source ? FormulaShift.Shift(text, row - source, 0) : text));
            }
        }

        return true;
    }

    internal static IEnumerable<XElement> Columns(XElement root) => root.Elements(KeptXml.Main + "tableColumns").Elements(KeptXml.Main + "tableColumn");

    private static bool IsArray(XElement formula) => formula.Attribute("array")?.Value is "1" or "true";

    private static bool IsRelative(RefPart part) => (part.Row >= 0 && !part.FixedRow) || (part.Col >= 0 && !part.FixedColumn);

    // As a file has it: what XML cannot hold as "_x000a_", and a text that looks like that with its first "_" so.
    internal static string Escaped(string name)
    {
        var text = new System.Text.StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            var looksEscaped = c == '_' && i + 6 < name.Length && name[i + 1] == 'x' && name[i + 6] == '_' && name.Skip(i + 2).Take(4).All(char.IsAsciiHexDigit);
            var isLone = char.IsHighSurrogate(c) ? i + 1 == name.Length || !char.IsLowSurrogate(name[i + 1]) : char.IsLowSurrogate(c) && (i == 0 || !char.IsHighSurrogate(name[i - 1]));
            _ = looksEscaped || isLone || c is < ' ' or '\uFFFE' or '\uFFFF' ? text.Append(CultureInfo.InvariantCulture, $"_x{(int)c:x4}_") : text.Append(c);
        }

        return text.ToString();
    }

    // The rows between the header and the totals.
    private static (int First, int Last) Body(SheetTable table) =>
        (table.Range.First.Row + (table.HasHeader ? 1 : 0), table.Range.Last.Row - (table.HasTotals ? 1 : 0));
}
