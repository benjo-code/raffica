using System.Globalization;
using System.Xml.Linq;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>What became of something that a shift was applied to.</summary>
internal enum Followed
{
    /// <summary>It is there still, the same or another.</summary>
    Kept,

    /// <summary>All of it was deleted.</summary>
    Gone,

    /// <summary>It cannot be followed.</summary>
    Refused,
}

/// <summary>
/// Makes the places in the elements that the model only keeps follow a shift: filters, sort orders, page breaks, protected ranges, scenarios, ignored errors and the
/// frozen panes. An element that is not known here may hold places too, so it refuses the shift.
/// </summary>
internal sealed class ElementFollower(FormulaFollower follower, SheetId sheet, Shift shift)
{
    // Those that hold no place of a cell. The lists that the model reads leave an element without their items; pictures and charts follow in a save.
    internal static readonly HashSet<string> s_withoutPlaces = new(StringComparer.Ordinal)
    {
        "sheetPr", "sheetFormatPr", "cols", "sheetCalcPr", "sheetProtection", "mergeCells", "phoneticPr", "dataValidations", "hyperlinks", "printOptions", "pageMargins",
        "pageSetup", "headerFooter", "customProperties", "drawing", "legacyDrawing", "legacyDrawingHF", "drawingHF", "picture", "tableParts",
    };

    private readonly ShiftPlaces _places = new(shift);
    private readonly RuleFollower _rules = new(follower, sheet, shift);

    /// <summary>Whether the filter of the sheet went, and with it the name that Excel has for its range.</summary>
    public bool HasLostFilter { get; private set; }

    /// <summary>The element on the sheet of the shift afterwards.</summary>
    public Followed Follow(UnknownElement element, out UnknownElement now)
    {
        now = element;
        if (!KeptXml.TryParse(element.Xml, out var root) || root.Name.Namespace != KeptXml.Main)
        {
            return Followed.Refused;
        }

        var name = root.Name.LocalName;
        if (s_withoutPlaces.Contains(name))
        {
            return Followed.Kept;
        }

        if (ExtensionRules.MayHavePlaces(root))
        {
            return Followed.Refused;
        }

        var followed = name switch
        {
            "extLst" => Followed.Kept,
            "protectedRanges" => Ranges(root, "protectedRange", ranges => _rules.Follow(ranges, takesInserted: true)),
            "ignoredErrors" => Ranges(root, "ignoredError", ranges => _rules.Follow(ranges, takesInserted: false)),
            "scenarios" => Scenarios(root),
            "autoFilter" => SheetFilter(root),
            "sortState" => SheetOrder(root),
            "rowBreaks" => Breaks(root, areRows: true),
            "colBreaks" => Breaks(root, areRows: false),
            _ => Followed.Refused,
        };
        if (followed == Followed.Kept && KeptXml.TextOf(root) is var xml && xml != element.Xml)
        {
            now = element with { Xml = xml };
        }

        return followed;
    }

    /// <summary>What an element that cannot follow is.</summary>
    public static MoveObstacle ObstacleOf(UnknownElement element) => element.LocalName switch
    {
        "controls" or "oleObjects" => MoveObstacle.Controls,
        "autoFilter" or "sortState" => MoveObstacle.Table,
        "conditionalFormatting" => MoveObstacle.Rule,
        "extLst" => MoveObstacle.NewerRules,
        _ => MoveObstacle.Other,
    };

    /// <summary>
    /// Which element of another sheet would not be right any more after a shift: the newer rules and sparklines of Excel, and controls, have formulas that Sheets cannot
    /// write anew.
    /// </summary>
    public static MoveObstacle ObstacleOn(Worksheet sheet, FormulaFollower follower) =>
        sheet.Unknown.Elements.FirstOrDefault(element => !Stays(follower, sheet, element)) is { } element ? ObstacleOf(element) : MoveObstacle.None;

    private static bool Stays(FormulaFollower follower, Worksheet sheet, UnknownElement element) =>
        s_withoutPlaces.Contains(element.LocalName) || (!follower.HasSheetName(element.Xml) && !element.Xml.Contains('&'))
        || (KeptXml.TryParse(element.Xml, out var root)
            && root.DescendantsAndSelf().SelectMany(each => each.Attributes().Select(a => a.Value).Concat(each.HasElements ? [] : [each.Value])).All(text => StaysFormula(follower, sheet.Id, text)));

    /// <summary>
    /// Makes a filter follow: its range, the places of its columns in it, and its order. It goes with the row of its arrows.
    /// </summary>
    public Followed Filter(XElement filter)
    {
        if (!KeptXml.TryRange(filter.Attribute("ref"), out var range))
        {
            return Followed.Refused;
        }

        var box = Box.Of(range);
        if (!_places.IsInsert && _places.AlongRows && _places.Area.Contains(range.First))
        {
            return Followed.Gone;
        }

        if (Placed(ref box, isRange: true) is var followed and not Followed.Kept)
        {
            return followed;
        }

        var now = RangeOf(box);
        filter.SetAttributeValue("ref", now.ToString());
        if (!_places.AlongRows)
        {
            foreach (var column in filter.Elements(KeptXml.Main + "filterColumn").ToList())
            {
                if (!int.TryParse(column.Attribute("colId")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id >= range.Columns)
                {
                    return Followed.Refused;
                }

                var col = _places.MoveLine(range.First.Col + id);
                if (col < 0)
                {
                    column.Remove();
                }
                else
                {
                    column.SetAttributeValue("colId", col - now.First.Col);
                }
            }
        }

        if (filter.Element(KeptXml.Main + "sortState") is { } sort)
        {
            var begins = KeptXml.TryRange(sort.Attribute("ref"), out var rows) && rows.First.Row == range.First.Row + 1;
            var sorted = SortState(sort);
            if (sorted == Followed.Gone)
            {
                sort.Remove();
            }
            else if (sorted == Followed.Refused)
            {
                return sorted;
            }
            else if (begins && KeptXml.TryRange(sort.Attribute("ref"), out rows) && rows.Last.Row > now.First.Row)
            {
                // A row that is inserted right below the arrows belongs to what is sorted.
                sort.SetAttributeValue("ref", (rows with { First = rows.First with { Row = now.First.Row + 1 } }).ToString());
            }
        }

        return Followed.Kept;
    }

    /// <summary>Makes a sort order follow. A column that is gone is left out.</summary>
    public Followed SortState(XElement sort)
    {
        if (!KeptXml.TryRange(sort.Attribute("ref"), out var range))
        {
            return Followed.Refused;
        }

        var box = Box.Of(range);
        if (Placed(ref box, isRange: true) is var followed and not Followed.Kept)
        {
            return followed;
        }

        sort.SetAttributeValue("ref", RangeOf(box).ToString());
        var conditions = sort.Elements().Where(each => each.Name.LocalName == "sortCondition").ToList();
        foreach (var condition in conditions)
        {
            if (!KeptXml.TryRange(condition.Attribute("ref"), out range))
            {
                return Followed.Refused;
            }

            box = Box.Of(range);
            switch (Placed(ref box, isRange: true))
            {
                case Followed.Gone:
                    condition.Remove();
                    break;
                case Followed.Refused:
                    return Followed.Refused;
                default:
                    condition.SetAttributeValue("ref", RangeOf(box).ToString());
                    break;
            }
        }

        return conditions.Count > 0 && conditions.TrueForAll(condition => condition.Parent is null) ? Followed.Gone : Followed.Kept;
    }

    /// <summary>
    /// The view after whole rows or columns came or went: a frozen part keeps its cells, so it grows and shrinks with them. What is selected and where the sheet is
    /// scrolled to stay, as in Excel.
    /// </summary>
    public bool TryView(SheetView view, out SheetView now)
    {
        now = view;
        var lines = _places.AlongRows ? view.FrozenRows : view.FrozenColumns;
        if (!_places.IsWhole || lines == 0)
        {
            return true;
        }

        var from = _places.AlongRows ? view.FrozenFrom.Row : view.FrozenFrom.Col;
        var (newFrom, newLines) = Frozen(from, lines);
        if ((newFrom, newLines) == (from, lines))
        {
            return true;
        }

        var (rows, columns) = _places.AlongRows ? (newLines, view.FrozenColumns) : (view.FrozenRows, newLines);
        XElement? root = null;
        if (view.Xml is not null)
        {
            if (!KeptXml.TryParse(view.Xml, out root))
            {
                return false;
            }

            foreach (var each in root.Elements(KeptXml.Main + "sheetView"))
            {
                MovePane(each);
            }
        }

        now = view with { FrozenRows = rows, FrozenColumns = columns, Xml = root is null ? null : KeptXml.TextOf(root) };
        if (rows + columns == 0)
        {
            now = now with { FrozenFrom = default, ScrollStart = null, ActiveCell = view.Xml is null ? view.ActiveCell : null };
            return true;
        }

        now = now with { FrozenFrom = newLines == 0 ? With(view.FrozenFrom, 0) : With(view.FrozenFrom, newFrom) };
        if (view.ScrollStart is { } start)
        {
            now = now with { ScrollStart = With(start, newLines == 0 ? 0 : newFrom + newLines) };
        }

        return true;
    }

    private static CellRange RangeOf(Box box) => new(new CellRef(box.Rows.First, box.Columns.First), new CellRef(box.Rows.Last, box.Columns.Last));

    private CellRef With(CellRef at, int line) => _places.AlongRows ? at with { Row = line } : at with { Col = line };

    /// <summary>The first frozen line and the number of them after the shift; none when all of them were deleted.</summary>
    private (int From, int Lines) Frozen(int from, int lines)
    {
        var (first, count, end) = (_places.First, _places.Count, from + lines);
        if (_places.IsInsert)
        {
            if (first >= end)
            {
                return (from, lines);
            }

            var newFrom = from > 0 && first <= from ? from + count : from;
            var newEnd = Math.Min(end + count, _places.Limit - 1);
            return newEnd > newFrom ? (newFrom, newEnd - newFrom) : (from, lines);
        }

        var above = Math.Clamp(from - first, 0, count);
        var inside = Math.Clamp(end - first, 0, count) - above;
        return lines == inside ? (0, 0) : (from - above, lines - inside);
    }

    /// <summary>Changes the frozen pane of one view. An unfrozen one is split at a distance on the screen and stays.</summary>
    private void MovePane(XElement view)
    {
        if (view.Element(KeptXml.Main + "pane") is not { } pane || pane.Attribute("state")?.Value is not ("frozen" or "frozenSplit"))
        {
            return;
        }

        var (split, other) = _places.AlongRows ? ("ySplit", "xSplit") : ("xSplit", "ySplit");
        if (!double.TryParse(pane.Attribute(split)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || size is < 1 or > CellRef.MaxRows)
        {
            return;
        }

        var topLeft = CellRef.TryParse(view.Attribute("topLeftCell")?.Value, out var cell) ? cell : default;
        var (from, lines) = (_places.Along(topLeft), (int)size);
        var (newFrom, newLines) = Frozen(from, lines);
        if ((newFrom, newLines) == (from, lines))
        {
            return;
        }

        if (newFrom != from)
        {
            view.SetAttributeValue("topLeftCell", With(topLeft, newFrom).ToString());
        }

        var start = CellRef.TryParse(pane.Attribute("topLeftCell")?.Value, out cell) ? cell : (CellRef?)null;
        if (newLines > 0)
        {
            pane.SetAttributeValue(split, newLines);
            if (start is { } old)
            {
                pane.SetAttributeValue("topLeftCell", With(old, newFrom + newLines).ToString());
            }

            return;
        }

        // Excel refuses a selection in a pane that is not there.
        view.Elements(KeptXml.Main + "selection").Where(each => each.Attribute("pane") is not null).Remove();
        if (pane.Attribute(other) is not { Value: not "0" })
        {
            pane.Remove();
            view.SetAttributeValue("topLeftCell", null);
            return;
        }

        pane.SetAttributeValue(split, null);
        pane.SetAttributeValue("activePane", _places.AlongRows ? "topRight" : "bottomLeft");
        if (start is { } place)
        {
            pane.SetAttributeValue("topLeftCell", With(place, 0).ToString());
        }
    }

    private static bool StaysFormula(FormulaFollower follower, SheetId sheet, string text)
    {
        if (!follower.HasSheetName(text) || !text.Contains('!'))
        {
            return true;
        }

        var references = new List<Token>();
        return follower.TryFollow(sheet, text, out var now) && ReferenceEquals(now, text) && FormulaFollower.TryReferences(text, references)
            && references.TrueForAll(token => IsFixed(token.First) && IsFixed(token.Last));
    }

    private static bool IsFixed(RefPart part) => (part.Row < 0 || part.FixedRow) && (part.Col < 0 || part.FixedColumn);

    private Followed Placed(ref Box box, bool isRange)
    {
        var range = RangeOf(box);
        var before = box;
        var outcome = new ShiftRules(shift).OnSource(ref box, isRange);
        return outcome switch
        {
            ShiftOutcome.Deleted => Followed.Gone,

            // Cells that go through a part of it only would take it apart.
            ShiftOutcome.Unclear => Followed.Refused,
            _ when box == before && !_places.IsWhole && range.Overlaps(_places.Region) && !IsCovered(range) => Followed.Refused,
            _ when box != before && !IsCovered(range) => Followed.Refused,
            _ => Followed.Kept,
        };
    }

    private bool IsCovered(CellRange range) => _places.AlongRows
        ? _places.Area.First.Col <= range.First.Col && _places.Area.Last.Col >= range.Last.Col
        : _places.Area.First.Row <= range.First.Row && _places.Area.Last.Row >= range.Last.Row;

    private Followed SheetFilter(XElement filter)
    {
        // Cells below or beside it can move, but Excel's answer to a filter with other rows in it than its own columns have is to leave it as it is.
        if (!_places.IsWhole && KeptXml.TryRange(filter.Attribute("ref"), out var range) && range.Overlaps(_places.Region))
        {
            return Followed.Refused;
        }

        var followed = Filter(filter);
        HasLostFilter |= followed == Followed.Gone;
        return followed;
    }

    /// <summary>The order a sheet was sorted in last. It only fills a dialog, and stays where it is when a part of it is shifted, as in Excel.</summary>
    private Followed SheetOrder(XElement sort) =>
        !_places.IsWhole && KeptXml.TryRange(sort.Attribute("ref"), out var range) && !IsCovered(range) ? Followed.Kept : SortState(sort);

    /// <summary>Items with some ranges each. One without any goes, and the element with the last of them.</summary>
    internal static Followed Ranges(XElement root, string item, Func<List<CellRange>, List<CellRange>?> change)
    {
        foreach (var each in root.Elements(KeptXml.Main + item).ToList())
        {
            if (!KeptXml.TryRanges(each.Attribute("sqref"), out var ranges))
            {
                return Followed.Refused;
            }

            if (change(ranges) is not { } now)
            {
                return Followed.Refused;
            }

            if (now.Count == 0)
            {
                each.Remove();
            }
            else if (!now.SequenceEqual(ranges))
            {
                each.SetAttributeValue("sqref", KeptXml.TextOf(now));
            }
        }

        return root.Elements(KeptXml.Main + item).Any() ? Followed.Kept : Followed.Gone;
    }

    private Followed Scenarios(XElement root)
    {
        if (Inputs(root, new ShiftedCells(_places)) is var followed and not Followed.Kept)
        {
            return followed;
        }

        if (root.Attribute("sqref") is { } results)
        {
            if (!KeptXml.TryRanges(results, out var ranges))
            {
                return Followed.Refused;
            }

            root.SetAttributeValue("sqref", _rules.Follow(ranges, takesInserted: false) is { Count: > 0 } now ? KeptXml.TextOf(now) : null);
        }

        return Followed.Kept;
    }

    /// <summary>The cells that scenarios put their values into. One without any goes.</summary>
    internal static Followed Inputs(XElement root, ICellPlaces places)
    {
        var before = root.Elements(KeptXml.Main + "scenario").ToList();
        foreach (var scenario in before)
        {
            foreach (var cell in scenario.Elements(KeptXml.Main + "inputCells").ToList())
            {
                if (!CellRef.TryParse(cell.Attribute("r")?.Value, out var at))
                {
                    return Followed.Refused;
                }

                if (places.TryMove(at, out var to))
                {
                    cell.SetAttributeValue("r", to.ToString());
                }
                else
                {
                    cell.Remove();
                }
            }

            var left = scenario.Elements(KeptXml.Main + "inputCells").Count();
            if (left == 0)
            {
                scenario.Remove();
            }
            else if (scenario.Attribute("count") is not null)
            {
                scenario.SetAttributeValue("count", left);
            }
        }

        var after = root.Elements(KeptXml.Main + "scenario").ToList();
        if (after.Count == 0)
        {
            return Followed.Gone;
        }

        // The one that is chosen and the one that was shown last, by their places.
        foreach (var attribute in root.Attributes().Where(a => after.Count < before.Count && a.Name.LocalName is "current" or "show").ToList())
        {
            var chosen = int.TryParse(attribute.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < before.Count ? after.IndexOf(before[index]) : -1;
            attribute.Value = Math.Max(chosen, 0).ToString(CultureInfo.InvariantCulture);
        }

        return Followed.Kept;
    }

    /// <summary>
    /// Page breaks. Each says the line behind it, and the part of the other lines that it goes through, a print area for example. Single cells move only one that goes
    /// through such a part: it stands or falls with the cells behind it.
    /// </summary>
    private Followed Breaks(XElement root, bool areRows)
    {
        var seen = new HashSet<int>();
        foreach (var each in root.Elements(KeptXml.Main + "brk").ToList())
        {
            var (hasLine, line) = Number(each, "id");
            var ((hasMin, min), (hasMax, max)) = (Number(each, "min"), Number(each, "max"));
            if (!hasLine || !hasMin || !hasMax)
            {
                return Followed.Refused;
            }

            if (!_places.IsWhole)
            {
                var other = areRows ? CellRef.MaxColumns : CellRef.MaxRows;
                if ((min == 0 && max >= other - 1) || max < min || max >= other || line >= (areRows ? CellRef.MaxRows : CellRef.MaxColumns))
                {
                    continue;
                }

                var behind = areRows ? new CellRange(new CellRef(line, min), new CellRef(line, max)) : new CellRange(new CellRef(min, line), new CellRef(max, line));
                if (!_places.IsInsert && behind.Overlaps(_places.Area))
                {
                    each.Remove();
                }
                else if (IsCovered(behind) && _places.Along(behind.First) >= _places.First)
                {
                    var by = _places.IsInsert ? _places.Count : -_places.Count;
                    foreach (var (name, value) in ((string, int)[])(areRows == _places.AlongRows ? [("id", line)] : [("min", min), ("max", max)]))
                    {
                        each.SetAttributeValue(name, Math.Min(value + by, _places.Limit - 1));
                    }
                }

                continue;
            }

            if (areRows == _places.AlongRows)
            {
                line = _places.MoveLine(line);
                each.SetAttributeValue("id", line);
            }
            else if (min > 0)
            {
                var to = _places.MoveLine(min);
                line = to < 0 ? -1 : line;
                each.SetAttributeValue("min", to);
                each.SetAttributeValue("max", Math.Clamp(max + to - min, 0, _places.Limit - 1));
            }

            if (line <= 0 || !seen.Add(line))
            {
                each.Remove();
            }
        }

        return CountBreaks(root);
    }

    /// <summary>Says how many page breaks there are. An element without one goes.</summary>
    internal static Followed CountBreaks(XElement root)
    {
        var left = root.Elements(KeptXml.Main + "brk").ToList();
        if (left.Count == 0)
        {
            return Followed.Gone;
        }

        if (root.Attribute("count") is not null)
        {
            root.SetAttributeValue("count", left.Count);
        }

        if (root.Attribute("manualBreakCount") is not null)
        {
            root.SetAttributeValue("manualBreakCount", left.Count(each => each.Attribute("man")?.Value is "1" or "true"));
        }

        return Followed.Kept;
    }

    internal static (bool IsKnown, int Value) Number(XElement element, string name) =>
        element.Attribute(name) is not { } attribute ? (name != "id", 0)
        : (int.TryParse(attribute.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value), value);
}
