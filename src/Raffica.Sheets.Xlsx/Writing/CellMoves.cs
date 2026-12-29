using Raffica.Sheets.Model;

namespace Raffica.Sheets.Xlsx.Writing;

/// <summary>What becomes of something that belongs to a cell.</summary>
internal enum CellFate
{
    /// <summary>It is at a cell, the same or another one.</summary>
    Kept,

    /// <summary>Its cell was deleted.</summary>
    Gone,

    /// <summary>Its cell went to another sheet or off the sheet, or another one was moved onto it: what Excel makes of it then was not asked.</summary>
    Unclear,
}

/// <summary>Where the cells of a workbook went, by the shifts that were made one after the other.</summary>
internal sealed class CellMoves
{
    private const string Lost = "#REF!";

    private readonly List<Step> _steps;
    private readonly CancellationToken _token;

    public CellMoves(IEnumerable<RecordedShift> shifts, CancellationToken token)
    {
        _token = token;
        _steps = [.. shifts.Select(each => new Step(each))];
        Sheets = _steps.SelectMany(step => (int[])[step.Sheet, step.ToSheet]).ToHashSet();
    }

    /// <summary>The sheets on which cells went to other places.</summary>
    public IReadOnlySet<int> Sheets { get; }

    /// <summary>Follows the cell that something of a sheet belongs to.</summary>
    public CellFate Follow(int sheet, ref CellRef cell)
    {
        var at = sheet;
        foreach (var step in _steps)
        {
            if (step.Places is { } places)
            {
                if (step.Sheet == at && !places.TryMove(cell, out cell))
                {
                    return places.IsInsert ? CellFate.Unclear : CellFate.Gone;
                }
            }
            else if (step.Sheet == at && step.Area.Contains(cell))
            {
                (at, cell) = (step.ToSheet, new CellRef(cell.Row - step.Area.First.Row + step.Target.First.Row, cell.Col - step.Area.First.Col + step.Target.First.Col));
            }
            else if (step.ToSheet == at && step.Target.Contains(cell))
            {
                return CellFate.Unclear;
            }
        }

        return at == sheet ? CellFate.Kept : CellFate.Unclear;
    }

    /// <summary>Follows an anchor of a sheet. False when it is not known, or not certain, where it goes.</summary>
    public bool TryFollow(int sheet, ref Anchor anchor)
    {
        foreach (var step in _steps)
        {
            var isKnown = step.Places is { } places
                ? step.Sheet != sheet || anchor.TryFollow(places)
                : !(step.Sheet == sheet && anchor.Cells.Overlaps(step.Area)) && !(step.ToSheet == sheet && anchor.Cells.Overlaps(step.Target));
            if (!isKnown)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A formula of a chart or a shape afterwards, null when it cannot be followed. That is also so for one whose cells are all gone: whether Excel still shows the values
    /// that the chart keeps was not asked.
    /// </summary>
    public string? Follow(string formula)
    {
        var now = formula;
        if (string.IsNullOrWhiteSpace(formula))
        {
            return now;
        }

        foreach (var step in _steps)
        {
            _token.ThrowIfCancellationRequested();
            if (step.Rewrite(now) is not { } next || (!ReferenceEquals(next, now) && Count(next) > Count(now)))
            {
                return null;
            }

            now = next;
        }

        return now;

        static int Count(string text) => text.AsSpan().Count(Lost);
    }

    private sealed class Step
    {
        public Step(RecordedShift recorded)
        {
            var shift = recorded.Shift;
            (Sheet, ToSheet, Area, Rewrite) = (shift.Sheet, shift.Sheet, shift.Area, recorded.Rewrite);
            if (shift.Kind != ShiftKind.Move)
            {
                Places = new ShiftPlaces(shift);
                return;
            }

            ToSheet = shift.ToSheet >= 0 ? shift.ToSheet : shift.Sheet;
            Target = new CellRange(shift.To, new CellRef(shift.To.Row + Area.Rows - 1, shift.To.Col + Area.Columns - 1));
        }

        public int Sheet { get; }

        public int ToSheet { get; }

        public CellRange Area { get; }

        public CellRange Target { get; }

        /// <summary>Null for a move.</summary>
        public ShiftPlaces? Places { get; }

        public Func<string, string?> Rewrite { get; }
    }
}
