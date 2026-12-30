using System.Xml.Linq;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// What a move does to the places in the elements that the model only keeps, on the sheet that cells leave and the one they come to, as Excel does it (probed,
/// testdata/sheets-copies). What belongs to cells goes with them on their sheet; it cannot be given to another one, so such a move is refused. An element that is not known
/// here may hold places too, so it refuses the move.
/// </summary>
internal sealed class MoveElements(MovePlaces places, Worksheet sheet)
{
    private readonly bool _isFrom = sheet.Index == places.FromSheet;
    private readonly bool _isTo = sheet.Index == places.ToSheet;

    /// <summary>Whether the filter of the sheet stays where it is, and with it the name that Excel has for its range.</summary>
    public bool KeepsFilter { get; private set; }

    /// <summary>Finds the elements afterwards, the same objects for those that stay as they are, or what cannot be followed.</summary>
    public MoveObstacle Follow(out List<UnknownElement> elements)
    {
        elements = [];
        foreach (var element in sheet.Unknown.Elements)
        {
            if (!KeptXml.TryParse(element.Xml, out var root) || root.Name.Namespace != KeptXml.Main)
            {
                return ElementFollower.ObstacleOf(element);
            }

            switch (Follow(root))
            {
                case Followed.Refused:
                    return ElementFollower.ObstacleOf(element);
                case Followed.Kept:
                    elements.Add(KeptXml.TextOf(root) is var xml && xml != element.Xml ? element with { Xml = xml } : element);
                    break;
                default:
                    break;
            }
        }

        return MoveObstacle.None;
    }

    /// <summary>Moves a filter with all its cells. False when rows that it hides stay behind.</summary>
    public static bool TryMoveFilter(XElement filter, MovePlaces places) =>
        (places.Rows == 0 || places.AreRows || !filter.Elements(KeptXml.Main + "filterColumn").Any()) && KeptXml.TryMove(filter.Attribute("ref"), places)
        && filter.Elements(KeptXml.Main + "sortState").All(sort => TryMoveOrder(sort, places));

    /// <summary>Moves the order that cells were sorted in, with all these cells.</summary>
    public static bool TryMoveOrder(XElement sort, MovePlaces places) =>
        KeptXml.TryMove(sort.Attribute("ref"), places) && sort.Elements().Where(each => each.Name.LocalName == "sortCondition").All(each => KeptXml.TryMove(each.Attribute("ref"), places));

    private Followed Follow(XElement root)
    {
        var name = root.Name.LocalName;
        if (ElementFollower.s_withoutPlaces.Contains(name))
        {
            return Followed.Kept;
        }

        if (ExtensionRules.MayHavePlaces(root))
        {
            return Followed.Refused;
        }

        return name switch
        {
            "extLst" => Followed.Kept,
            "protectedRanges" => ElementFollower.Ranges(root, "protectedRange", ranges => GoesAway(ranges) ? null : Moved(ranges, takesAlong: true)),
            "ignoredErrors" => ElementFollower.Ranges(root, "ignoredError", ranges => Moved(ranges, takesAlong: false)),
            "scenarios" => Scenarios(root),
            "autoFilter" => Filter(root),
            "sortState" => Order(root),
            "rowBreaks" => Breaks(root, isMoved: places.AreRows && !places.AreColumns, places.Source.First.Row, places.Source.Rows, places.Rows),
            "colBreaks" => Breaks(root, isMoved: places.AreColumns && !places.AreRows, places.Source.First.Col, places.Source.Columns, places.Columns),
            _ => Followed.Refused,
        };
    }

    private bool GoesAway(List<CellRange> ranges) => _isFrom && places.LeavesSheet && ranges.Exists(places.Source.Overlaps);

    private List<CellRange> Moved(List<CellRange> ranges, bool takesAlong)
    {
        if (!ranges.Exists(range => (_isFrom && range.Overlaps(places.Source)) || (_isTo && range.Overlaps(places.Target))))
        {
            return ranges;
        }

        var (stayed, moved) = (new List<CellRange>(), new List<CellRange>());
        foreach (var range in ranges)
        {
            if (places.Move(sheet.Index, range, stayed, cutsTarget: true) is { } now && takesAlong)
            {
                moved.Add(now);
            }
        }

        return Rectangles.Joined([.. stayed, .. moved]);
    }

    private Followed Scenarios(XElement root)
    {
        if (root.Attribute("sqref") is { } results)
        {
            if (!KeptXml.TryRanges(results, out var ranges) || GoesAway(ranges))
            {
                return Followed.Refused;
            }

            if (_isFrom && ranges.Exists(places.Source.Overlaps))
            {
                // Ranges of results are not cut.
                if (ranges.Exists(range => range.Overlaps(places.Source) && !places.Source.Contains(range)))
                {
                    return Followed.Refused;
                }

                results.Value = KeptXml.TextOf(ranges.Select(range => places.Source.Contains(range) ? places.Moved(range) : range));
            }
        }

        var cells = root.Descendants(KeptXml.Main + "inputCells").Select(cell => CellRef.TryParse(cell.Attribute("r")?.Value, out var at) ? new CellRange(at, at) : MovePlaces.WholeSheet);
        return GoesAway([.. cells]) ? Followed.Refused : ElementFollower.Inputs(root, places.On(sheet.Index));
    }

    private Followed Filter(XElement filter)
    {
        if (!KeptXml.TryRange(filter.Attribute("ref"), out var range))
        {
            return Followed.Refused;
        }

        if (!_isFrom || !places.Source.Contains(range))
        {
            KeepsFilter = true;
            return Followed.Kept;
        }

        return !places.LeavesSheet && TryMoveFilter(filter, places) ? Followed.Kept : Followed.Refused;
    }

    /// <summary>The order a sheet was sorted in last. It only fills a dialog, and stays where it is unless all its cells move.</summary>
    private Followed Order(XElement sort) =>
        !KeptXml.TryRange(sort.Attribute("ref"), out var range) || (_isFrom && !places.LeavesSheet && places.Source.Contains(range) && !TryMoveOrder(sort, places))
            ? Followed.Refused : Followed.Kept;

    /// <summary>Page breaks, which only whole rows or columns take along on their sheet. Each says the line behind it, and not two the same.</summary>
    private Followed Breaks(XElement root, bool isMoved, int first, int count, int by)
    {
        if (!isMoved || places.LeavesSheet)
        {
            return Followed.Kept;
        }

        var breaks = new List<(XElement Element, int Line)>();
        foreach (var each in root.Elements(KeptXml.Main + "brk"))
        {
            var (hasLine, line) = ElementFollower.Number(each, "id");
            if (!hasLine)
            {
                return Followed.Refused;
            }

            breaks.Add((each, line));
        }

        var seen = new HashSet<int>();
        foreach (var (element, line) in breaks)
        {
            var isCarried = line >= first && line < first + count;
            var to = isCarried ? line + by : line;
            if (to <= 0 || (!isCarried && line >= first + by && line < first + by + count) || !seen.Add(to))
            {
                element.Remove();
            }
            else if (isCarried)
            {
                element.SetAttributeValue("id", to);
            }
        }

        return ElementFollower.CountBreaks(root);
    }
}
