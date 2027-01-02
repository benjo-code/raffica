using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>
/// The formulas in the cells of one sheet after a shift or a change of the sheets: those that get another text, and the shared and array formulas that go to another place,
/// because these say where they are. It is made before anything is changed.
/// </summary>
internal sealed class FormulaPlan
{
    // Excel can hold more of them, but filled formulas follow each other, and each is compared with these only.
    private const int OpenGroups = 4;

    // More ranges than this are told as one for each column.
    private const int MostRanges = 2_000;

    private readonly Workbook _workbook;
    private readonly Worksheet _sheet;
    private readonly Worksheet _target;
    private readonly IFormulaFollower _follower;
    private readonly ICellPlaces? _places;
    private readonly IReadOnlyCollection<string> _names;
    private readonly List<CellFormula> _formulas = [];
    private readonly List<(CellRef At, int Formula)> _cells = [];
    private readonly List<CellRef> _collapsed = [];
    private readonly List<CellRange> _told = [];

    /// <param name="workbook">The workbook before the shift.</param>
    /// <param name="sheet">The sheet of the formulas.</param>
    /// <param name="follower">What becomes of a formula.</param>
    /// <param name="places">Where the cells of the sheet go, null when they stay.</param>
    /// <param name="names">The defined names that stand for something else now.</param>
    /// <param name="target">The sheet that the cells go to, null when they stay on theirs.</param>
    public FormulaPlan(Workbook workbook, Worksheet sheet, IFormulaFollower follower, ICellPlaces? places, IReadOnlyCollection<string> names, Worksheet? target = null) =>
        (_workbook, _sheet, _follower, _places, _names, _target) = (workbook, sheet, follower, places, names, target ?? sheet);

    /// <summary>Whether the sheet gets other formulas.</summary>
    public bool HasChanges => _cells.Count + _collapsed.Count > 0;

    /// <summary>The ranges that array formulas entered the old way have where a move takes them.</summary>
    public List<CellRange> CarriedArrays { get; } = [];

    /// <summary>
    /// The cells whose formulas mean something else now, or whose results went, as the calculator has to know, but for the ones that the shift can have moved. They are
    /// the same before and after it.
    /// </summary>
    public IReadOnlyList<CellRange> Told => _told;

    /// <summary>Finds out what is to be done, or why it cannot be done.</summary>
    public Reason Make()
    {
        var arrays = new Dictionary<int, CellRange?>();
        if (_places is { } places && PlaceArrays(places, arrays) is { IsRefused: true } refusal)
        {
            return refusal;
        }

        var told = new List<CellRef>();
        var shared = new Dictionary<int, List<(CellRef From, CellRef To)>>();
        foreach (var cell in _sheet.FormulaCells(_places?.Cells ?? MovePlaces.WholeSheet))
        {
            var id = _sheet.Cells.Formula(cell.Row, cell.Col);
            var to = cell;
            var stays = _places is null || _places.TryMove(cell, out to);
            ref readonly var formula = ref _sheet.Formulas.At(id);
            if (formula.More?.Kind == FormulaKind.Shared)
            {
                if (!shared.TryGetValue(id, out var members))
                {
                    shared[id] = members = [];
                }

                // A deleted one counts too: the first of a group may be among them.
                members.Add((cell, stays ? to : new CellRef(-1, -1)));
                continue;
            }

            if (!stays || formula.More?.Kind == FormulaKind.DataTable)
            {
                continue;
            }

            var isArray = formula.More?.Kind == FormulaKind.Array;
            if (!TryFollow(cell, formula.Text, out var text, isArray))
            {
                return MoveObstacle.Formula;
            }

            CellRange? range = isArray ? formula.More!.Range ?? new CellRange(cell, cell) : null;
            var newRange = isArray && arrays.TryGetValue(id, out var moved) ? moved : range;
            var isOther = !ReferenceEquals(text, formula.Text);
            if (isOther || IsAnew(cell) || (isArray && (to != cell || newRange != range)))
            {
                _cells.Add((to, _formulas.Count));
                _formulas.Add(new CellFormula(isArray ? FormulaKind.Array : FormulaKind.Normal, text, to, newRange, formula.More?.OtherAttributes ?? []));
                if (isArray && IsAnew(cell) && !_sheet.IsDynamicArray(cell))
                {
                    CarriedArrays.Add(newRange!.Value);
                }
            }

            if (isOther || ReadsChangedName(formula.Text))
            {
                if (_places is null && range is { } filled && filled.First != filled.Last)
                {
                    // All that it has filled is made again.
                    _told.Add(filled);
                }
                else
                {
                    told.Add(cell);
                }
            }
        }

        foreach (var (id, members) in shared)
        {
            if (!TryPlaceShared(id, members, told))
            {
                return MoveObstacle.Formula;
            }
        }

        Tell(told);
        return EditRefusal.None;
    }

    /// <summary>What has to be done before the cells move: a spilled result that is cut goes, but for its first cell.</summary>
    public void BeforeMove() => _collapsed.ForEach(anchor => _sheet.SetArrayRange(anchor, new CellRange(anchor, anchor)));

    /// <summary>Gives the cells their formulas, at their new places.</summary>
    public void AfterMove() => _target.ReplaceFormulas(_formulas, _cells);

    // The cells of a move are emptied and filled again, those that keep their formulas too.
    private bool IsAnew(CellRef cell) => _places is { } places && places.IsCarried(cell);

    private bool TryFollow(CellRef cell, string text, out string now, bool isArray) =>
        IsAnew(cell) ? _follower.TryFollowMoved(text, out now) : _follower.TryFollow(_sheet.Id, text, out now, isArray);

    /// <summary>
    /// Finds the new ranges of the array formulas, null for one that goes. One that was entered the old way has to stay in one piece; the results of a dynamic one are
    /// made again.
    /// </summary>
    private Reason PlaceArrays(ICellPlaces places, Dictionary<int, CellRange?> arrays)
    {
        TreeCache? trees = null;
        var pieces = new List<CellRange>();
        foreach (var (id, range) in _sheet.ArrayRanges())
        {
            if (_sheet.Formulas.At(id).More!.Kind == FormulaKind.DataTable)
            {
                return MoveObstacle.Formula;
            }

            if (!range.Overlaps(places.Cells))
            {
                continue;
            }

            pieces.Clear();
            places.Move(range, pieces);
            if (pieces.Count == 0 || (pieces.Count == 1 && pieces[0].Rows == range.Rows && pieces[0].Columns == range.Columns))
            {
                arrays[id] = pieces.Count == 0 ? null : pieces[0];
                continue;
            }

            trees ??= new TreeCache(_workbook);
            if (!places.CanCut(range) || !_sheet.IsDynamicArray(range.First) || trees.OfFormula(_sheet.Id, id).NotSupported != NotSupported.None)
            {
                return EditRefusal.PartOfArray;
            }

            _collapsed.Add(range.First);
            _told.Add(range);
            arrays[id] = places.TryMove(range.First, out var to) ? new CellRange(to, to) : null;
        }

        return EditRefusal.None;
    }

    /// <summary>
    /// Makes the shared formulas again where one of its cells moves or reads something else: each stays with others whose formulas are the same, seen from their places.
    /// </summary>
    private bool TryPlaceShared(int id, List<(CellRef From, CellRef To)> members, List<CellRef> told)
    {
        var formula = _sheet.Formulas[id];
        if (_places is null && !_follower.MayRefer(_sheet.Id, formula.Text) && !ReadsChangedName(formula.Text))
        {
            // A table that goes is named in the first text as in all the others.
            return _follower.TryFollow(_sheet.Id, formula.Text, out _);
        }

        var readsName = ReadsChangedName(formula.Text);
        var isTouched = false;
        var texts = new List<(CellRef At, string Text)>(members.Count);
        foreach (var (from, to) in members)
        {
            isTouched |= from != to || IsAnew(from);
            if (to.Row < 0)
            {
                continue;
            }

            var old = _sheet.Formulas.TextAt(id, from);
            if (!TryFollow(from, old, out var text, isArray: false))
            {
                return false;
            }

            var isOther = !ReferenceEquals(old, text);
            isTouched |= isOther;
            texts.Add((to, text));
            if (isOther || readsName)
            {
                told.Add(from);
            }
        }

        if (isTouched)
        {
            Group(texts, formula.OtherAttributes);
        }

        return true;
    }

    private void Group(List<(CellRef At, string Text)> texts, IReadOnlyList<RawAttr> attributes)
    {
        texts.Sort((a, b) => a.At.Row != b.At.Row ? a.At.Row.CompareTo(b.At.Row) : a.At.Col.CompareTo(b.At.Col));
        var (groups, open) = (new List<SharedGroup>(), new List<SharedGroup>());
        foreach (var (at, text) in texts)
        {
            // A reference that is gone is gone for one cell only, and Excel takes no shared formula that names a sheet.
            var isAlone = text.Contains('!');
            var group = isAlone ? null : open.Find(each => each.Takes(at, text));
            if (group is null)
            {
                group = new SharedGroup(at, text);
                groups.Add(group);
                if (!isAlone)
                {
                    open.Insert(0, group);
                    open.RemoveRange(Math.Min(OpenGroups, open.Count), Math.Max(0, open.Count - OpenGroups));
                }
            }

            group.Cells.Add(at);
        }

        foreach (var group in groups)
        {
            var isShared = group.Cells.Count > 1;
            var last = new CellRef(group.Cells.Max(cell => cell.Row), group.Cells.Max(cell => cell.Col));
            group.Cells.ForEach(cell => _cells.Add((cell, _formulas.Count)));
            _formulas.Add(new CellFormula(
                isShared ? FormulaKind.Shared : FormulaKind.Normal, group.Text, group.Anchor, isShared ? new CellRange(group.Anchor, last) : null, attributes));
        }
    }

    private bool ReadsChangedName(string text)
    {
        foreach (var name in _names)
        {
            if (text.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void Tell(List<CellRef> cells)
    {
        if (_places is { } places)
        {
            cells.RemoveAll(places.IsKnown);
        }

        _told.AddRange(RangesOf(cells));
    }

    /// <summary>Ranges with all the cells, which are sorted for it; not many, so that some hold other cells too.</summary>
    internal static List<CellRange> RangesOf(List<CellRef> cells)
    {
        cells.Sort((a, b) => a.Col != b.Col ? a.Col.CompareTo(b.Col) : a.Row.CompareTo(b.Row));
        var ranges = Joined(cells, 1);
        return ranges.Count <= MostRanges ? ranges : Joined(cells, CellRef.MaxRows);
    }

    /// <summary>Ranges of one column with all the cells; those in a range are at most so many rows apart.</summary>
    private static List<CellRange> Joined(List<CellRef> cells, int rows)
    {
        var ranges = new List<CellRange>();
        foreach (var cell in cells)
        {
            if (ranges.Count > 0 && ranges[^1].Last is var last && last.Col == cell.Col && cell.Row - last.Row <= rows)
            {
                ranges[^1] = ranges[^1] with { Last = cell };
            }
            else
            {
                ranges.Add(new CellRange(cell, cell));
            }
        }

        return ranges;
    }

    private sealed class SharedGroup(CellRef anchor, string text)
    {
        public CellRef Anchor { get; } = anchor;

        public string Text { get; } = text;

        public List<CellRef> Cells { get; } = [];

        // The range of a shared formula begins at its first cell, and they come row by row.
        public bool Takes(CellRef at, string other) =>
            at.Col >= Anchor.Col && string.Equals(FormulaShift.Shift(Text, at.Row - Anchor.Row, at.Col - Anchor.Col), other, StringComparison.Ordinal);
    }
}
