using Raffica.Sheets.Editing.Fill;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// Moves cells to another place, on their sheet or on another one, with all that follows from it in the whole workbook, as Excel does it (probed, testdata/sheets-copies).
/// <see cref="Make"/> finds out what everything is afterwards and changes nothing; <see cref="Apply"/> does it and cannot be refused any more.
/// </summary>
internal sealed class MovePlan
{
    private const string BuiltIn = "_xlnm.";

    private readonly Workbook _workbook;
    private readonly MovePlaces _places;
    private readonly Tiling _tiling;
    private readonly Worksheet _from;
    private readonly Worksheet _to;
    private readonly FormulaFollower _follower;
    private readonly List<SheetPlan> _sheets = [];
    private FormulaPlan? _carried;
    private List<DefinedName>? _names;

    public MovePlan(Workbook workbook, Shift shift)
    {
        (_workbook, _places) = (workbook, new MovePlaces(shift));
        (_from, _to) = (workbook.Sheets[_places.FromSheet], workbook.Sheets[_places.ToSheet]);
        _tiling = new Tiling(_places.Source, _places.Target);
        _follower = new FormulaFollower(workbook, shift);
    }

    /// <summary>The cells that the others replace.</summary>
    public CellRange Target => _places.Target;

    /// <summary>The sheets that are changed.</summary>
    public IReadOnlyList<int> Sheets => [.. _sheets.Select(plan => plan.Sheet.Index)];

    /// <summary>
    /// The ranges that the calculator has to know of besides the moved cells and those they replace. They are the same before and after the move, so they serve its undo
    /// too.
    /// </summary>
    public IReadOnlyList<(int Sheet, CellRange Range)> Told => [.. _sheets.SelectMany(plan => plan.Formulas.Told.Select(range => (plan.Sheet.Index, range)))];

    /// <summary>Finds out what is to be done, or why it cannot be done.</summary>
    public Reason Make()
    {
        var sheets = _workbook.Sheets.Where(sheet => sheet.Kind == SheetKind.Cells).ToList();
        if (!_from.IsLoaded || !_to.IsLoaded || sheets.Exists(sheet => !sheet.IsLoaded))
        {
            return EditRefusal.SheetNotLoaded;
        }

        if (sheets.Exists(sheet => sheet.HasLostFormulas))
        {
            return EditRefusal.LostFormulas;
        }

        var misplaced = PlaceMerges(_from, out var merges, out var arrived);
        var others = merges;
        if (misplaced == EditRefusal.None && _places.LeavesSheet)
        {
            misplaced = PlaceMerges(_to, out others, out _);
        }

        if (misplaced != EditRefusal.None)
        {
            return misplaced;
        }

        others.AddRange(arrived);
        var tables = sheets.ConvertAll(sheet => new MoveTables(_follower, _places, sheet));
        if (tables.Select(table => table.Check()).FirstOrDefault(each => each.IsRefused) is { IsRefused: true } ofTable)
        {
            return ofTable;
        }

        var (elements, otherElements) = (new MoveElements(_places, _from), new MoveElements(_places, _to));
        var obstacle = _from.FixedParts != MoveObstacle.None ? _from.FixedParts : _to.FixedParts;
        if (obstacle != MoveObstacle.None)
        {
            return obstacle;
        }

        obstacle = elements.Follow(out var kept);
        var otherObstacle = otherElements.Follow(out var otherKept);
        if (obstacle != MoveObstacle.None || otherObstacle != MoveObstacle.None)
        {
            return obstacle != MoveObstacle.None ? obstacle : otherObstacle;
        }

        if (!NameFollower.TryFollow(_workbook, _follower, FiltersThatStay(elements, otherElements), areLost: false, out _names, out var changedNames) || LosesBuiltInName())
        {
            return MoveObstacle.Name;
        }

        // First of all formulas, so that an array formula that would be cut is what is said.
        var formulas = sheets.ConvertAll(sheet => new FormulaPlan(_workbook, sheet, _follower, sheet == _from || sheet == _to ? _places.On(sheet.Index) : null, changedNames));
        _carried = _places.LeavesSheet ? new FormulaPlan(_workbook, _from, _follower, _places.Arrivals(), changedNames, _to) : formulas[sheets.IndexOf(_from)];
        foreach (var plan in _places.LeavesSheet ? formulas.Append(_carried) : formulas)
        {
            if (plan.Make() is { IsRefused: true } refusal)
            {
                return refusal;
            }
        }

        var links = PlaceLinks(out var otherLinks);
        for (var i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            if (!tables[i].TryFollow(out var newTables))
            {
                return MoveObstacle.Table;
            }

            if (!RuleLists.TryFollow(sheet, new MoveRules(_follower, _places, sheet.Index), out var formats, out var validations))
            {
                return MoveObstacle.Rule;
            }

            if (sheet != _from && sheet != _to && ElementFollower.ObstacleOn(sheet, _follower) is var elsewhere and not MoveObstacle.None)
            {
                return elsewhere;
            }

            var lists = new List<Action>();
            if (sheet == _to)
            {
                if (HoldsWhatItCannot(newTables, arrived))
                {
                    return MoveObstacle.Table;
                }

                if (_places.LeavesSheet && CopiedRules.Take(_from, _to, _tiling, new SheetNames(_workbook, _from, _to), formats, validations) is { IsRefused: true } taken)
                {
                    return taken;
                }

                SheetLists.Note(sheet.Merges, others, lists);
                SheetLists.Note(sheet.Hyperlinks, otherLinks, lists);
                SheetLists.Note(sheet.Unknown.Elements, otherKept, lists);
            }
            else if (sheet == _from)
            {
                SheetLists.Note(sheet.Merges, merges, lists);
                SheetLists.Note(sheet.Hyperlinks, links, lists);
                SheetLists.Note(sheet.Unknown.Elements, kept, lists);
            }

            SheetLists.Note(sheet.ConditionalFormats, formats, lists);
            SheetLists.Note(sheet.Validations, validations, lists);
            SheetLists.Note(sheet.Tables, newTables, lists);
            if (sheet == _from || sheet == _to || formulas[i].HasChanges || lists.Count > 0)
            {
                _sheets.Add(new SheetPlan(sheet, formulas[i], lists));
            }
        }

        return EditRefusal.None;
    }

    /// <summary>At most how many cells more the workbook gets, and blocks of cells.</summary>
    public (long Cells, long Blocks) Room()
    {
        var cells = new CopiedCells(_from, _places.Source);
        var stored = cells.Stored().LongCount();
        var count = _to.CellsToPaste(cells, _tiling, PasteParts.All, stored);
        return (Math.Max(0, count - stored), count);
    }

    /// <summary>Makes the move. The names are captured by the caller, as the sheets are.</summary>
    public void Apply()
    {
        _sheets.ForEach(plan => plan.Formulas.BeforeMove());
        var cells = new CopiedCells(_from, _places.Source);
        _from.Vacate(_places.Source);
        _to.PasteCells(cells, _tiling, PasteParts.All, takesValue: _ => true, isLeftOut: _ => false, _carried!.AfterMove, keepsLines: true);
        foreach (var plan in _sheets)
        {
            plan.Lists.ForEach(change => change());
            if (plan.Formulas != _carried)
            {
                plan.Formulas.AfterMove();
            }
        }

        if (_names is not null)
        {
            _workbook.Names.Replace(_names);
        }
    }

    /// <summary>
    /// Finds which merged ranges of a sheet stay and which move. One that would be cut is refused, where Excel takes a range of the target apart. Those that cells are moved
    /// onto go.
    /// </summary>
    private EditRefusal PlaceMerges(Worksheet sheet, out List<CellRange> stayed, out List<CellRange> moved)
    {
        (stayed, moved) = ([], []);
        foreach (var merge in sheet.Merges)
        {
            if (sheet == _from && merge.Overlaps(_places.Source))
            {
                if (!_places.Source.Contains(merge))
                {
                    return EditRefusal.SplitsMerge;
                }

                moved.Add(_places.Moved(merge));
            }
            else if (sheet != _to || !merge.Overlaps(_places.Target))
            {
                stayed.Add(merge);
            }
            else if (!_places.Target.Contains(merge))
            {
                return EditRefusal.SplitsMerge;
            }
        }

        return EditRefusal.None;
    }

    // Excel has no merged cells in a table, and no array formula of several cells in one or in the other.
    private bool HoldsWhatItCannot(List<SheetTable> tables, List<CellRange> merges)
    {
        var arrays = _carried!.CarriedArrays.Where(array => array.First != array.Last).ToList();
        return tables.Exists(table => merges.Exists(table.Range.Overlaps) || arrays.Exists(array => array.Overlaps(table.Range)));
    }

    private List<int> FiltersThatStay(MoveElements elements, MoveElements others)
    {
        List<int> sheets = _places.LeavesSheet || elements.KeepsFilter ? [_from.Index] : [];
        if (_places.LeavesSheet || others.KeepsFilter)
        {
            sheets.Add(_to.Index);
        }

        return sheets;
    }

    /// <summary>Whether a print area or the like would name another sheet, which Excel refuses.</summary>
    private bool LosesBuiltInName() => _places.LeavesSheet && _names is not null
        && _names.Zip(_workbook.Names).Any(pair => pair.First != pair.Second && pair.First.Name.StartsWith(BuiltIn, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Finds the links of both sheets. Where one leads to stays, as in Excel. A link goes with all its cells; one of which a part moves stays, unless whole rows or columns
    /// take their part along, or the part comes to another sheet, which gets a link of its own.
    /// </summary>
    private List<Hyperlink> PlaceLinks(out List<Hyperlink> others)
    {
        var isWhole = _places.AreRows || _places.AreColumns;
        var (links, moved) = (new List<Hyperlink>(), new List<Hyperlink>());
        foreach (var link in _from.Hyperlinks)
        {
            var part = Rectangles.Common(link.Range, _places.Source);
            var isCut = part is not null && part != link.Range;
            if (part is { } cells && (!isCut || isWhole || _places.LeavesSheet))
            {
                moved.Add(link with { Range = _places.Moved(cells) });
            }

            if (part is null || isCut)
            {
                links.AddRange(isCut && isWhole ? Rectangles.Without(link.Range, _places.Source).Select(range => link with { Range = range }) : [link]);
            }
        }

        // Of the target a link goes with all its cells, else where another one comes, and with whole rows or columns.
        others = [];
        foreach (var link in _places.LeavesSheet ? [.. _to.Hyperlinks] : links)
        {
            if (!link.Range.Overlaps(_places.Target))
            {
                others.Add(link);
                continue;
            }

            if (_places.Target.Contains(link.Range))
            {
                continue;
            }

            List<CellRange> left = [link.Range];
            foreach (var cut in isWhole && !_places.LeavesSheet ? [_places.Target] : moved.Select(each => each.Range).Where(link.Range.Overlaps))
            {
                left = [.. left.SelectMany(range => Rectangles.Without(range, cut))];
            }

            others.AddRange(left.Count == 1 && left[0] == link.Range ? [link] : left.Select(range => link with { Range = range }));
        }

        others.AddRange(moved);
        return links;
    }

    private sealed record SheetPlan(Worksheet Sheet, FormulaPlan Formulas, List<Action> Lists);
}
