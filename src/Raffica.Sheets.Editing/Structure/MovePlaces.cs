using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Structure;

/// <summary>Where a move takes its cells, on the same sheet or to another one. They replace what is there.</summary>
internal sealed class MovePlaces
{
    public static readonly CellRange WholeSheet = new(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1));

    public MovePlaces(Shift shift)
    {
        (Source, FromSheet, ToSheet) = (shift.Area, shift.Sheet, shift.ToSheet == SheetId.None ? shift.Sheet : shift.ToSheet);
        (Rows, Columns) = (shift.To.Row - Source.First.Row, shift.To.Col - Source.First.Col);
        Target = Moved(Source);
    }

    public SheetId FromSheet { get; }

    public SheetId ToSheet { get; }

    public CellRange Source { get; }

    public CellRange Target { get; }

    /// <summary>How far the cells go.</summary>
    public int Rows { get; }

    public int Columns { get; }

    public bool LeavesSheet => ToSheet != FromSheet;

    /// <summary>Whether whole rows move, or whole columns, with what they have of their own.</summary>
    public bool AreRows => Source.Columns == CellRef.MaxColumns;

    public bool AreColumns => Source.Rows == CellRef.MaxRows;

    public CellRef Moved(CellRef at) => new(at.Row + Rows, at.Col + Columns);

    public CellRange Moved(CellRange range) => new(Moved(range.First), Moved(range.Last));

    /// <summary>What a sheet has of some cells afterwards: those that stay, and those that come from itself.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="range">The cells.</param>
    /// <param name="stayed">Those that are where they were.</param>
    /// <param name="cutsTarget">Whether the ones that others are moved to go.</param>
    /// <returns>Those that have moved on this sheet, null without any.</returns>
    public CellRange? Move(SheetId sheet, CellRange range, List<CellRange> stayed, bool cutsTarget)
    {
        IEnumerable<CellRange> left = sheet == FromSheet ? Rectangles.Without(range, Source) : [range];
        stayed.AddRange(cutsTarget && sheet == ToSheet ? left.SelectMany(part => Rectangles.Without(part, Target)) : left);
        return sheet == FromSheet && !LeavesSheet && Rectangles.Common(range, Source) is { } part ? Moved(part) : null;
    }

    /// <summary>The places of the cells of a sheet, of those that come from another one left out.</summary>
    public ICellPlaces On(SheetId sheet) => new Here(this, sheet);

    /// <summary>The places on the other sheet of the cells that move there.</summary>
    public ICellPlaces Arrivals() => new There(this);

    private sealed class Here(MovePlaces places, SheetId sheet) : ICellPlaces
    {
        private readonly bool _isFrom = sheet == places.FromSheet;
        private readonly bool _isTo = sheet == places.ToSheet;

        public CellRange Cells => WholeSheet;

        public bool IsKnown(CellRef at) => (_isFrom && places.Source.Contains(at)) || (_isTo && places.Target.Contains(at));

        public bool IsCarried(CellRef at) => _isFrom && places.Source.Contains(at);

        public bool TryMove(CellRef at, out CellRef to)
        {
            var isCarried = IsCarried(at);
            to = isCarried ? places.Moved(at) : at;
            return isCarried ? _isTo : !_isTo || !places.Target.Contains(at);
        }

        public void Move(CellRange range, List<CellRange> pieces)
        {
            if (places.Move(sheet, range, pieces, cutsTarget: true) is { } moved)
            {
                pieces.Add(moved);
            }
        }

        // As in Excel the first cell can go alone, or be written over with a part of the others, but these not without it.
        public bool CanCut(CellRange spill) =>
            _isFrom && spill.Overlaps(places.Source) ? places.Source.Contains(spill.First) : places.Target.Contains(spill.First);
    }

    private sealed class There(MovePlaces places) : ICellPlaces
    {
        public CellRange Cells => places.Source;

        public bool IsKnown(CellRef at) => true;

        public bool IsCarried(CellRef at) => true;

        public bool TryMove(CellRef at, out CellRef to)
        {
            to = places.Moved(at);
            return places.Source.Contains(at);
        }

        public void Move(CellRange range, List<CellRange> pieces)
        {
            if (Rectangles.Common(range, places.Source) is { } part)
            {
                pieces.Add(places.Moved(part));
            }
        }

        public bool CanCut(CellRange spill) => places.Source.Contains(spill.First);
    }
}
