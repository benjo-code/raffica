using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>What a shift does to a reference.</summary>
internal enum ShiftOutcome
{
    /// <summary>It stays on its sheet; it may have become larger, smaller or another place.</summary>
    Kept,

    /// <summary>All its cells were moved, and it goes with them.</summary>
    Carried,

    /// <summary>Its cells are gone: "#REF!".</summary>
    Deleted,

    /// <summary>Excel's answer follows no rule that is known.</summary>
    Unclear,
}

/// <summary>The rows or columns of a rectangle, zero-based, both ends inside.</summary>
internal readonly record struct Lines(int First, int Last)
{
    public bool Covers(Lines other) => First <= other.First && Last >= other.Last;

    public bool Overlaps(Lines other) => First <= other.Last && other.First <= Last;

    public bool Has(int line) => line >= First && line <= Last;

    public Lines By(int count) => new(First + count, Last + count);

    /// <summary>What both have, for two that overlap.</summary>
    public Lines Common(Lines other) => new(Math.Max(First, other.First), Math.Min(Last, other.Last));
}

/// <summary>A rectangle of cells. Along its rows is one axis, along its columns the other.</summary>
internal readonly record struct Box(Lines Rows, Lines Columns)
{
    public static Box Of(CellRange range) => new(new Lines(range.First.Row, range.Last.Row), new Lines(range.First.Col, range.Last.Col));

    public bool Covers(Box other) => Rows.Covers(other.Rows) && Columns.Covers(other.Columns);

    public bool Overlaps(Box other) => Rows.Overlaps(other.Rows) && Columns.Overlaps(other.Columns);

    public long Cells => (Rows.Last - Rows.First + 1L) * (Columns.Last - Columns.First + 1L);

    /// <summary>What both have, for two that overlap.</summary>
    public Box Common(Box other) => new(Rows.Common(other.Rows), Columns.Common(other.Columns));

    public Lines Along(bool rows) => rows ? Rows : Columns;

    public Box With(bool rows, Lines lines) => rows ? this with { Rows = lines } : this with { Columns = lines };

    /// <summary>Whether it goes from the first to the last line of the sheet: then no line comes in or goes for it.</summary>
    public bool IsWhole(bool rows) => Along(rows) == new Lines(0, Limit(rows));

    /// <summary>The last row or column of a sheet.</summary>
    public static int Limit(bool rows) => (rows ? CellRef.MaxRows : CellRef.MaxColumns) - 1;
}

/// <summary>
/// Excel's rules for the place of a reference after a shift, probed on 2026-12-28 (Docs/sheets-excel-check.md). They work on rectangles;
/// how a reference is written is the matter of <see cref="ReferenceRewrite"/>.
/// </summary>
internal readonly struct ShiftRules
{
    private readonly bool _isInsert;
    private readonly bool _alongRows;
    private readonly Box _area;
    private readonly Box _target;

    public ShiftRules(Shift shift)
    {
        Kind = shift.Kind;
        _isInsert = Kind is ShiftKind.InsertRows or ShiftKind.InsertColumns or ShiftKind.InsertCellsDown or ShiftKind.InsertCellsRight;
        _alongRows = Kind is ShiftKind.InsertRows or ShiftKind.DeleteRows or ShiftKind.InsertCellsDown or ShiftKind.DeleteCellsUp;
        _area = Box.Of(shift.Area);
        if (Kind is ShiftKind.InsertRows or ShiftKind.DeleteRows or ShiftKind.InsertColumns or ShiftKind.DeleteColumns)
        {
            _area = _area.With(!_alongRows, new Lines(0, Box.Limit(!_alongRows)));
        }

        Rows = shift.To.Row - shift.Area.First.Row;
        Columns = shift.To.Col - shift.Area.First.Col;
        _target = Kind == ShiftKind.Move ? ByOffset(_area) : default;
        LeavesSheet = Kind == ShiftKind.Move && shift.ToSheet != SheetId.None && shift.ToSheet != shift.Sheet;
        IsPossible = IsInSheet(_area) && (Kind != ShiftKind.Move || IsInSheet(_target));
    }

    public ShiftKind Kind { get; }

    /// <summary>Whether whole rows (true) or whole columns (false) come, go or move; null for cells.</summary>
    public bool? WholeRows => _area.IsWhole(rows: false) ? true : _area.IsWhole(rows: true) ? false : null;

    /// <summary>How far a move goes.</summary>
    public int Rows { get; }

    public int Columns { get; }

    /// <summary>Whether the cells move to another sheet.</summary>
    public bool LeavesSheet { get; }

    /// <summary>Whether the area and the place it goes to are inside a sheet.</summary>
    public bool IsPossible { get; }

    /// <summary>What becomes of a reference to the sheet of the area; <paramref name="isRange"/> says whether it is written with two ends.</summary>
    public ShiftOutcome OnSource(ref Box box, bool isRange)
    {
        if (Kind == ShiftKind.Move)
        {
            return Moved(ref box);
        }

        var across = !_alongRows;
        if (!_area.Along(across).Covers(box.Along(across)))
        {
            if (!_isInsert && _area.Along(_alongRows).Covers(box.Along(_alongRows)) && !box.IsWhole(across))
            {
                box = box.With(across, Rest(box.Along(across), _area.Along(across), withEnd: true));
            }

            // Cells that would push a part of a range out of the sheet: Excel changes some of these ranges and leaves others, with no rule that was found.
            return _isInsert && _area.Along(across).Overlaps(box.Along(across)) && IsPushedOut(box.Along(_alongRows)) ? ShiftOutcome.Unclear : ShiftOutcome.Kept;
        }

        if (box.IsWhole(_alongRows))
        {
            return ShiftOutcome.Kept;
        }

        var limit = Box.Limit(_alongRows);
        var lines = box.Along(_alongRows);
        var area = _area.Along(_alongRows);
        if (_isInsert)
        {
            var count = area.Last - area.First + 1;
            var first = lines.First >= area.First ? lines.First + count : lines.First;
            box = box.With(_alongRows, new Lines(first, lines.Last >= area.First ? Math.Min(lines.Last + count, limit) : lines.Last));
            return first > limit ? ShiftOutcome.Deleted : ShiftOutcome.Kept;
        }

        if (area.Covers(lines))
        {
            return ShiftOutcome.Deleted;
        }

        // A range to the end of the sheet still goes to its end.
        var last = isRange && lines.Last == limit ? limit : AfterDelete(lines.Last, area, area.First - 1);
        box = box.With(_alongRows, new Lines(AfterDelete(lines.First, area, area.First), last));
        return ShiftOutcome.Kept;
    }

    /// <summary>What becomes of a reference to the sheet that the cells of another sheet are moved to.</summary>
    public ShiftOutcome OnTarget(ref Box box) => Covered(ref box);

    /// <summary>
    /// What a reference of a formula that moves to another sheet, without a sheet of its own, still reads: the part that moves too, as Excel does it. False when no
    /// cell of it moves.
    /// </summary>
    public bool TryCarryPart(ref Box box)
    {
        if (!_area.Overlaps(box))
        {
            return false;
        }

        box = ByOffset(box.Common(_area));
        return true;
    }

    private bool IsPushedOut(Lines lines)
    {
        var (area, limit) = (_area.Along(_alongRows), Box.Limit(_alongRows));
        return lines != new Lines(0, limit) && lines.First >= area.First && lines.Last + (area.Last - area.First + 1) > limit;
    }

    private static bool IsInSheet(Box box) =>
        new Lines(0, Box.Limit(true)).Covers(box.Rows) && new Lines(0, Box.Limit(false)).Covers(box.Columns) && box.Rows.First <= box.Rows.Last
        && box.Columns.First <= box.Columns.Last;

    private static int AfterDelete(int line, Lines area, int inside) => line < area.First ? line : line <= area.Last ? inside : line - (area.Last - area.First + 1);

    /// <summary>
    /// What is left of lines whose first or last ones are gone; lines with a gap in the middle stay as they are. <paramref name="withEnd"/>: also when the gap
    /// begins or ends exactly where they do.
    /// </summary>
    private static Lines Rest(Lines lines, Lines gone, bool withEnd)
    {
        if (!gone.Overlaps(lines))
        {
            return lines;
        }

        return gone.First < lines.First || (withEnd && gone.First == lines.First) ? lines with { First = gone.Last + 1 }
            : gone.Last > lines.Last || (withEnd && gone.Last == lines.Last) ? lines with { Last = gone.First - 1 }
            : lines;
    }

    private Box ByOffset(Box box) => new(box.Rows.By(Rows), box.Columns.By(Columns));

    private ShiftOutcome Moved(ref Box box)
    {
        if (_area.Covers(box))
        {
            box = ByOffset(box);
            return ShiftOutcome.Carried;
        }

        if (!_area.Overlaps(box))
        {
            return LeavesSheet ? ShiftOutcome.Kept : Covered(ref box);
        }

        if (LeavesSheet)
        {
            box = Without(box, _area, withEnd: true);
            return ShiftOutcome.Kept;
        }

        if (Rows != 0 && Columns != 0)
        {
            return Diagonal(ref box);
        }

        var alongRows = Rows != 0;
        if (!_area.Along(!alongRows).Covers(box.Along(!alongRows)) || box.IsWhole(alongRows))
        {
            return ShiftOutcome.Kept;
        }

        box = box.With(alongRows, MovedAlong(box.Along(alongRows), _area.Along(alongRows), alongRows ? Rows : Columns));
        return ShiftOutcome.Kept;
    }

    /// <summary>What becomes of a reference that no moved cell belongs to when the moved cells replace what is at their new place.</summary>
    private ShiftOutcome Covered(ref Box box)
    {
        if (_target.Covers(box))
        {
            return ShiftOutcome.Deleted;
        }

        box = Without(box, _target, withEnd: false);
        return ShiftOutcome.Kept;
    }

    /// <summary>The part of a reference that is left when whole rows or whole columns at one of its edges are gone.</summary>
    private static Box Without(Box box, Box gone, bool withEnd)
    {
        foreach (var rows in (ReadOnlySpan<bool>)[true, false])
        {
            if (!box.IsWhole(rows) && gone.Along(!rows).Covers(box.Along(!rows)) && gone.Along(rows).Overlaps(box.Along(rows)))
            {
                return box.With(rows, Rest(box.Along(rows), gone.Along(rows), withEnd));
            }
        }

        return box;
    }

    /// <summary>
    /// A move along the rows or the columns that takes a part of the lines along: an end that moves pulls its reference with it, but never past the lines that
    /// stayed.
    /// </summary>
    private static Lines MovedAlong(Lines lines, Lines area, int by)
    {
        var target = area.By(by);
        var (first, last) = lines;
        if (area.Has(first))
        {
            if (target.First > last)
            {
                return lines;
            }

            var newFirst = first + by;
            var stayed = area.Last + 1;
            return target.Last >= last ? new Lines(Math.Min(newFirst, stayed), target.Last)
                : new Lines(area.First == first ? Math.Min(newFirst, stayed) : newFirst, last);
        }

        if (area.Has(last))
        {
            if (target.Last < first)
            {
                return lines;
            }

            var newLast = last + by;
            var stayed = area.First - 1;
            return target.First <= first ? new Lines(target.First, Math.Max(newLast, stayed))
                : new Lines(first, area.Last == last ? Math.Max(newLast, stayed) : newLast);
        }

        return target.Overlaps(lines) ? Rest(lines, target, withEnd: false) : lines;
    }

    /// <summary>
    /// A move along both axes that takes a part of a range along. The range stays, but for an edge that the moved cells cover. When the cells take one corner and
    /// cover another, and with that all the rest, the moved part is what is left; otherwise Excel changes some ranges and leaves others with no rule that was found.
    /// </summary>
    private ShiftOutcome Diagonal(ref Box box)
    {
        if (!_target.Overlaps(box) || !IsEdgeTouched(box))
        {
            return ShiftOutcome.Kept;
        }

        if (!HasCorner(_target, box))
        {
            return ShiftOutcome.Kept;
        }

        if (HasCorner(_area, box))
        {
            var part = box.Common(_area);
            var covered = box.Common(_target);
            var both = part.Overlaps(covered) ? part.Common(covered).Cells : 0;
            if (covered == box || part.Cells + covered.Cells - both != box.Cells)
            {
                return ShiftOutcome.Unclear;
            }

            box = ByOffset(part);
            return ShiftOutcome.Kept;
        }

        box = Without(box, _target, withEnd: false);
        return ShiftOutcome.Kept;
    }

    private static bool HasCorner(Box of, Box box) =>
        (of.Rows.Has(box.Rows.First) || of.Rows.Has(box.Rows.Last)) && (of.Columns.Has(box.Columns.First) || of.Columns.Has(box.Columns.Last));

    /// <summary>Whether the moved cells and their new place together hold a whole edge row or edge column of a range.</summary>
    private bool IsEdgeTouched(Box box)
    {
        foreach (var rows in (ReadOnlySpan<bool>)[true, false])
        {
            var edges = box.Along(rows);
            if (!box.IsWhole(rows) && (IsHeld(box, rows, edges.First) || IsHeld(box, rows, edges.Last)))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsHeld(Box box, bool rows, int line)
    {
        var across = box.Along(!rows);
        var next = across.First;
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var held in (ReadOnlySpan<Box>)[_area, _target])
            {
                if (held.Along(rows).Has(line) && held.Along(!rows).Has(next))
                {
                    next = held.Along(!rows).Last + 1;
                }
            }
        }

        return next > across.Last;
    }
}
