using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// Another text in the header of a table: the name of the column, which the table and every formula that reads the column have too. <see cref="Make"/> finds out what
/// everything is afterwards and changes nothing; <see cref="Apply"/> does it.
/// </summary>
internal sealed class HeaderRename(Workbook workbook, Worksheet home, SheetTable table, CellRef at, string name)
{
    private readonly int _column = at.Col - table.Range.First.Col;
    private readonly List<SheetId> _sheets = [home.Id];
    private readonly List<Action> _changes = [];
    private readonly List<(SheetId Sheet, CellRange Range)> _told = [];

    /// <summary>The sheets that are changed.</summary>
    public IReadOnlyList<SheetId> Sheets => _sheets;

    /// <summary>The cells whose formulas have another text.</summary>
    public IReadOnlyList<(SheetId Sheet, CellRange Range)> Told => _told;

    /// <summary>The table with a cell in its header, null for none.</summary>
    public static SheetTable? TableAt(Worksheet sheet, CellRef at) =>
        sheet.Tables.FirstOrDefault(table => table.HasHeader && at.Row == table.Range.First.Row && at.Col >= table.Range.First.Col && at.Col <= table.Range.Last.Col);

    /// <summary>Finds out what is to be done, or why it cannot be done.</summary>
    public EditRefusal Make()
    {
        if (!IsName(name) || _column >= table.Columns.Count || table.Columns.Where((other, i) => i != _column && other.Equals(name, StringComparison.OrdinalIgnoreCase)).Any()
            || home.Merges.Any(merge => merge.Contains(at)))
        {
            return EditRefusal.TableHeader;
        }

        var old = table.Columns[_column];
        if (old == name)
        {
            return EditRefusal.None;
        }

        var sheets = workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).ToList();
        if (sheets.Exists(sheet => !sheet.IsLoaded))
        {
            return EditRefusal.SheetNotLoaded;
        }

        if (sheets.Exists(sheet => sheet.HasLostFormulas))
        {
            return EditRefusal.LostFormulas;
        }

        var references = new ColumnReferences(table.Name, old, name);
        return TryNames(references) && sheets.TrueForAll(sheet => TrySheet(sheet, references)) ? EditRefusal.None : EditRefusal.TableHeader;
    }

    public void Apply()
    {
        _changes.ForEach(change => change());
        home.PutValues(at, new[,] { { CellValue.Str(name) } }, _ => false);
    }

    // What a cell can hold and a file can say. A line break is one in Excel too.
    private static bool IsName(string name)
    {
        if (name.Length is 0 or > TableFollower.MaxName)
        {
            return false;
        }

        for (var i = 0; i < name.Length; i++)
        {
            var isPair = char.IsHighSurrogate(name[i]) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]);
            if (!isPair && (char.IsSurrogate(name[i]) || (char.IsControl(name[i]) && name[i] != '\n') || name[i] is '\uFFFE' or '\uFFFF'))
            {
                return false;
            }

            i += isPair ? 1 : 0;
        }

        return true;
    }

    private bool TryNames(ColumnReferences references)
    {
        var names = new List<DefinedName>();
        var isOther = false;
        foreach (var each in workbook.Names)
        {
            if (!references.TryRename(each.Formula, out var text))
            {
                return false;
            }

            isOther |= !ReferenceEquals(text, each.Formula);
            names.Add(ReferenceEquals(text, each.Formula) ? each : each with { Formula = text });
        }

        if (isOther)
        {
            _changes.Add(() => workbook.Names.Replace(names));
        }

        return true;
    }

    private bool TrySheet(Worksheet sheet, ColumnReferences references)
    {
        // Excel takes no reference to a table in a rule, so one that is there says something else than it seems.
        if (sheet.ConditionalFormats.Any(format => format.Rules.Any(rule => rule.Formulas.Any(references.MayBeIn)))
            || sheet.Validations.Any(validation => references.MayBeIn(validation.Formula1 ?? string.Empty) || references.MayBeIn(validation.Formula2 ?? string.Empty))
            || sheet.Unknown.Elements.Any(element => references.MayBeIn(element.Xml)))
        {
            return false;
        }

        var changes = _changes.Count;
        if (!TryTables(sheet, references) || !TryCells(sheet, references))
        {
            return false;
        }

        if (_changes.Count > changes && sheet != home)
        {
            _sheets.Add(sheet.Id);
        }

        return true;
    }

    private bool TryTables(Worksheet sheet, ColumnReferences references)
    {
        var tables = new List<SheetTable>();
        foreach (var each in sheet.Tables)
        {
            var isRenamed = ReferenceEquals(each, table);
            if (!isRenamed && !references.MayBeIn(each.Xml))
            {
                tables.Add(each);
                continue;
            }

            if (!KeptXml.TryParse(each.Xml, out var root) || !TableFollower.TryFormulas(root, (string text, bool _, out string now) => references.TryRename(text, out now)))
            {
                return false;
            }

            var other = each;
            if (isRenamed)
            {
                // The columns of other kinds belong to those of a query or of an XML map.
                var columns = TableFollower.Columns(root).ToList();
                if (columns.Count != table.Columns.Count || root.Attribute("tableType") is { Value: not "worksheet" })
                {
                    return false;
                }

                columns[_column].SetAttributeValue("name", EscapedText.EscapeInTable(name));
                other = table with { Columns = [.. table.Columns.Select((column, i) => i == _column ? name : column)] };
            }

            var xml = KeptXml.TextOf(root);
            tables.Add(xml == each.Xml ? other : other with { Xml = xml });
        }

        SheetLists.Note(sheet.Tables, tables, _changes);
        return true;
    }

    private bool TryCells(Worksheet sheet, ColumnReferences references)
    {
        var (formulas, places) = (new List<CellFormula>(), new Dictionary<int, int>());
        var cells = new List<(CellRef At, int Formula)>();
        foreach (var cell in sheet.FormulaCells(MovePlaces.WholeSheet))
        {
            // A shared one is the same formula for all its cells, and the names of columns are the same for each of them.
            var id = sheet.Cells.Formula(cell.Row, cell.Col);
            if (!places.TryGetValue(id, out var place))
            {
                var formula = sheet.Formulas[id];
                if (!references.TryRename(formula.Text, out var text))
                {
                    return false;
                }

                place = -1;
                if (!ReferenceEquals(text, formula.Text))
                {
                    place = formulas.Count;
                    formulas.Add(formula with { Text = text });
                }

                places[id] = place;
            }

            if (place >= 0)
            {
                cells.Add((cell, place));
            }
        }

        if (cells.Count > 0)
        {
            _changes.Add(() => sheet.ReplaceFormulas(formulas, cells));
            _told.AddRange(FormulaPlan.RangesOf([.. cells.Select(cell => cell.At)]).Select(range => (sheet.Id, range)));
        }

        return true;
    }
}
