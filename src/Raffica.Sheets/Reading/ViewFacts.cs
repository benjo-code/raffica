using System.Collections.ObjectModel;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <summary>Why the value of a cell is not the one it should be.</summary>
internal enum CellMark
{
    /// <summary>It is still to be calculated.</summary>
    Waiting,

    /// <summary>It cannot be calculated and something it reads has changed, or it reads such a value.</summary>
    Stale,

    /// <summary>It reads itself.</summary>
    Circular,
}

/// <summary>What is known of the cells in view and one page around them that the cells themselves do not say.</summary>
/// <param name="Area">The cells this is about, and beside them the frozen rows and columns there. Of a cell outside nothing is known.</param>
/// <param name="Marks">The cells whose value is not the one it should be. All others of the area are what they should be, as far as Sheets can tell.</param>
internal sealed record ViewFacts(CellRange Area, IReadOnlyDictionary<CellRef, CellMark> Marks)
{
    /// <summary>With more cells than this there is no page around the view: at a small zoom the view is large enough by itself.</summary>
    private const long MostWithPages = 100_000;

    private static readonly CellRef s_last = new(CellRef.MaxRows - 1, CellRef.MaxColumns - 1);

    /// <summary>Nothing is known: the area holds no cell.</summary>
    public static ViewFacts None { get; } = new(new CellRange(new CellRef(-1, -1), new CellRef(-1, -1)), ReadOnlyDictionary<CellRef, CellMark>.Empty);

    /// <summary>Every cell of the sheet is what it should be.</summary>
    public static ViewFacts AllCurrent { get; } = new(new CellRange(default, s_last), ReadOnlyDictionary<CellRef, CellMark>.Empty);

    /// <summary>What the engine has said of the colour rules that need it, null as long as it has said nothing. It has an area of its own.</summary>
    public RuleAnswers? Answers { get; init; }

    /// <summary>Whether there is nothing to say of any cell of the sheet.</summary>
    public bool IsAllCurrent => Marks.Count == 0 && Area == AllCurrent.Area;

    /// <summary>Whether a cell without a mark is what it should be: it is in the area, or frozen beside it (<see cref="Parts"/>).</summary>
    /// <param name="frozen">The frozen rows and columns of the sheet from the first cell to the one behind the last.</param>
    public bool Tells(CellRef cell, (CellRef From, CellRef To) frozen)
    {
        return Area.First.Row >= 0
            && Covers(cell.Row, Area.First.Row, Area.Last.Row, frozen.From.Row, frozen.To.Row)
            && Covers(cell.Col, Area.First.Col, Area.Last.Col, frozen.From.Col, frozen.To.Col);

        static bool Covers(int at, int first, int last, int frozenFrom, int frozenTo) => (at >= first && at <= last) || (at >= frozenFrom && at < frozenTo);
    }

    /// <summary>The part of a range that is on a sheet, the first cell when there is none.</summary>
    public static CellRange OnSheet(CellRange range)
    {
        var first = new CellRef(Math.Clamp(range.First.Row, 0, s_last.Row), Math.Clamp(range.First.Col, 0, s_last.Col));
        return new CellRange(first, new CellRef(Math.Clamp(range.Last.Row, first.Row, s_last.Row), Math.Clamp(range.Last.Col, first.Col, s_last.Col)));
    }

    /// <summary>A view and one page around it.</summary>
    public static CellRange Around(CellRange view)
    {
        var (rows, columns) = (view.Last.Row - view.First.Row + 1, view.Last.Col - view.First.Col + 1);
        return 9L * rows * columns > MostWithPages ? view : Grown(view, rows, columns);
    }

    /// <summary>Whether an area is large enough for a view, so that somebody who scrolls does not come to its edge at once.</summary>
    public static bool IsEnough(CellRange area, CellRange view) =>
        area.Contains(view)
        && (Around(view) == view || area.Contains(Grown(view, (view.Last.Row - view.First.Row + 1) / 2, (view.Last.Col - view.First.Col + 1) / 2)));

    private static CellRange Grown(CellRange view, int rows, int columns) =>
        OnSheet(new CellRange(new CellRef(view.First.Row - rows, view.First.Col - columns), new CellRef(view.Last.Row + rows, view.Last.Col + columns)));

    /// <summary>Asks the calculator about a view and one page around it.</summary>
    /// <param name="view">A range of the sheet (<see cref="OnSheet"/>).</param>
    /// <param name="frozen">The frozen rows and columns of the sheet from the first cell to the one behind the last.</param>
    /// <param name="allWait">Whether every formula waits, whatever the calculator can say of it.</param>
    public static ViewFacts Of(Calculator calculator, SheetId sheet, CellRange view, (CellRef From, CellRef To) frozen, bool allWait)
    {
        var area = Around(view);
        var marks = new Dictionary<CellRef, CellMark>();
        foreach (var part in Parts(area, frozen))
        {
            foreach (var (cell, state) in calculator.NotCurrentIn(sheet, part, allWait))
            {
                marks[cell] = state switch
                {
                    CellState.Waiting => CellMark.Waiting,
                    CellState.Cycle => CellMark.Circular,
                    _ => CellMark.Stale,
                };
            }
        }

        return new ViewFacts(area, marks);
    }

    /// <summary>A range and what is frozen beside it: the frozen rows of its columns, the frozen columns of its rows, and the corner between them.</summary>
    public static IReadOnlyList<CellRange> Parts(CellRange range, (CellRef From, CellRef To) frozen)
    {
        var parts = new List<CellRange> { range };
        var (hasRows, hasColumns) = (frozen.To.Row > frozen.From.Row, frozen.To.Col > frozen.From.Col);
        if (hasRows)
        {
            parts.Add(new CellRange(new CellRef(frozen.From.Row, range.First.Col), new CellRef(frozen.To.Row - 1, range.Last.Col)));
        }

        if (hasColumns)
        {
            parts.Add(new CellRange(new CellRef(range.First.Row, frozen.From.Col), new CellRef(range.Last.Row, frozen.To.Col - 1)));
        }

        if (hasRows && hasColumns)
        {
            parts.Add(new CellRange(frozen.From, new CellRef(frozen.To.Row - 1, frozen.To.Col - 1)));
        }

        parts.RemoveAll(part => part != range && range.Contains(part));
        return parts;
    }

    /// <summary>Whether both say the same of the same cells.</summary>
    public bool IsSame(ViewFacts other) =>
        ReferenceEquals(this, other)
        || (Area == other.Area && ReferenceEquals(Answers, other.Answers) && Marks.Count == other.Marks.Count && Marks.All(mark => other.Marks.TryGetValue(mark.Key, out var known) && known == mark.Value));
}
