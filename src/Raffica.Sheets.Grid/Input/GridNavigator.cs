using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The keys that move or select. <see cref="SelectColumn"/>, <see cref="SelectRow"/> and <see cref="SelectAll"/> are Ctrl+Space, Shift+Space and Ctrl+A.
/// </summary>
public enum NavigationKey
{
    Left,
    Right,
    Up,
    Down,
    Home,
    End,
    PageUp,
    PageDown,
    Enter,
    Tab,
    SelectColumn,
    SelectRow,
    SelectAll,
}

/// <summary>
/// What a key makes of a selection, as in Excel. Hidden rows and columns are stepped over, a merge is one cell, and nothing leaves the grid of the sheet.
/// </summary>
public static class GridNavigator
{
    // How often a selection that gets smaller is tried before it stays cut by a chain of merges.
    private const int MaxTries = 20;

    // Places looked at for one Enter or Tab: more than the merges that a line of a real sheet has. In a hostile file with more the cell stays.
    private const int MaxCycleLooks = 2_000_000;

    private static readonly CellRange s_sheet = new(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1));

    /// <summary>
    /// With <paramref name="shift"/> a move extends the selection: the anchor stays and <see cref="GridSelection.Active"/> is the corner that moved, which is
    /// the one to scroll to. After <see cref="NavigationKey.SelectColumn"/>, <see cref="NavigationKey.SelectRow"/> and <see cref="NavigationKey.SelectAll"/>
    /// nothing is to be scrolled to.
    /// </summary>
    /// <param name="sheet">The sheet as it is shown.</param>
    /// <param name="selection">What is selected now.</param>
    /// <param name="key">The key.</param>
    /// <param name="shift">Extends; turns the direction of Enter and Tab.</param>
    /// <param name="control">
    /// With an arrow to the edge of the data. With <see cref="NavigationKey.SelectAll"/> first the filled cells around the selection, then the sheet; without
    /// it the sheet at once. With a page key, Enter and Tab it means something else to the app, and the selection stays.
    /// </param>
    /// <param name="pageRows">The rows of a page.</param>
    public static GridSelection Move(GridSheet sheet, GridSelection selection, NavigationKey key, bool shift, bool control, int pageRows)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(selection);
        var (rows, columns) = (new GridLines(sheet, isRows: true), new GridLines(sheet, isRows: false));
        if (rows.End(1) < 0 || columns.End(1) < 0)
        {
            return selection;
        }

        var state = State.Of(sheet, selection);
        switch (key)
        {
            case NavigationKey.SelectAll:
                return SelectAll(sheet, state, isRegionFirst: control);
            case NavigationKey.SelectColumn:
                return SelectLines(sheet, state, isColumns: true);
            case NavigationKey.SelectRow:
                return SelectLines(sheet, state, isColumns: false);
            case NavigationKey.Enter or NavigationKey.Tab or NavigationKey.PageUp or NavigationKey.PageDown when control:
                return selection;
            case NavigationKey.Enter or NavigationKey.Tab when state.IsSeveral:
                return Cycle(sheet, selection, state, isRows: key == NavigationKey.Enter, shift ? -1 : 1);
            case NavigationKey.Enter or NavigationKey.Tab:
                return Step(sheet, state, key == NavigationKey.Enter, shift ? -1 : 1, 1, false);
            case NavigationKey.Home:
                var home = new CellRef(control ? rows.Near(sheet.FrozenTo.Row) : state.Cell.Row, columns.Near(sheet.FrozenTo.Col));
                return shift ? Extend(sheet, state, control ? home : home with { Row = state.Reach.Row }, false, !control) : At(sheet, home);
            case NavigationKey.End:
                var end = control
                    ? new CellRef(LastBefore(rows, sheet.UsedRows), LastBefore(columns, sheet.UsedColumns))
                    : state.Cell with { Col = LastFilled(sheet, columns, state.Cell) };
                return shift ? Extend(sheet, state, control ? end : end with { Row = state.Reach.Row }, false, !control) : At(sheet, end);
            case NavigationKey.Left or NavigationKey.Right or NavigationKey.Up or NavigationKey.Down or NavigationKey.PageUp or NavigationKey.PageDown:
                var isRows = key is not (NavigationKey.Left or NavigationKey.Right);
                var step = key is NavigationKey.Left or NavigationKey.Up or NavigationKey.PageUp ? -1 : 1;
                var count = key is NavigationKey.PageUp or NavigationKey.PageDown ? Math.Max(1, pageRows) : 1;
                return shift ? ExtendStep(sheet, state, isRows, step, count, control) : Step(sheet, state, isRows, step, count, control);
            default:
                throw new ArgumentOutOfRangeException(nameof(key));
        }
    }

    private static int LastBefore(in GridLines lines, int end) => lines.Next(end, -1) is >= 0 and var line ? line : lines.End(-1);

    /// <summary>The last filled column of a row, that of the cell when the row is empty.</summary>
    private static int LastFilled(GridSheet sheet, in GridLines columns, CellRef cell)
    {
        for (var col = columns.Next(sheet.Cells.ColumnCount, -1); col >= 0; col = columns.Next(col, -1))
        {
            if (sheet.Cells.IsFilled(cell.Row, col))
            {
                return col;
            }
        }

        return cell.Col;
    }

    /// <summary>A cell alone, for a cell of a merge its first one.</summary>
    private static GridSelection At(GridSheet sheet, CellRef cell) => GridSelection.At(Block(sheet, cell).First);

    /// <summary>The merge of a cell, or the cell.</summary>
    private static CellRange Block(GridSheet sheet, CellRef cell) => sheet.MergeAt(cell) ?? new CellRange(cell, cell);

    private static int Line(CellRef cell, bool isRows) => isRows ? cell.Row : cell.Col;

    private static CellRef With(CellRef cell, bool isRows, int line) => isRows ? cell with { Row = line } : cell with { Col = line };

    /// <summary>The line some steps behind an edge, the last one there is when they are too many; -1 when no line follows.</summary>
    private static int Follow(GridSheet sheet, CellRef cell, bool isRows, int edge, int step, int count, bool toDataEdge)
    {
        var lines = new GridLines(sheet, isRows);
        if (toDataEdge)
        {
            var at = With(cell, isRows, edge);
            return lines.Jump(edge, Line(cell, !isRows), sheet.Cells.IsFilled(at.Row, at.Col) || IsFilled(sheet, Block(sheet, at).First), step);
        }

        var line = -1;
        for (var next = lines.Next(edge, step); next >= 0; next = lines.Next(next, step))
        {
            line = next;
            if (--count <= 0)
            {
                break;
            }
        }

        return line;
    }

    private static bool IsFilled(GridSheet sheet, CellRef cell) => sheet.Cells.IsFilled(cell.Row, cell.Col);

    private static GridSelection Step(GridSheet sheet, in State state, bool isRows, int step, int count, bool toDataEdge)
    {
        var block = Block(sheet, state.Cell);
        var line = Follow(sheet, state.Cell, isRows, Line(step > 0 ? block.Last : block.First, isRows), step, count, toDataEdge);
        return At(sheet, line < 0 ? state.Cell : With(state.Cell, isRows, line));
    }

    private static GridSelection ExtendStep(GridSheet sheet, in State state, bool isRows, int step, int count, bool toDataEdge)
    {
        // The side that moves gets nearer to the cell or farther from it. Merges can have moved it out, so a step begins at the edge that is seen.
        var block = Block(sheet, state.Cell);
        var near = Line(step > 0 ? block.First : block.Last, isRows);
        var isSmaller = (Line(state.Reach, isRows) - near) * step < 0;
        var seen = SelectionGrowth.OverMerges(sheet, state.Range);
        var edge = Line(isSmaller == step > 0 ? seen.First : seen.Last, isRows);
        var line = Follow(sheet, state.Cell, isRows, edge, step, count, toDataEdge);
        if (line < 0)
        {
            return Extend(sheet, state, state.Reach, isRows, !isRows);
        }

        var extended = To(line, state);
        if (!isSmaller || toDataEdge || count > 1)
        {
            return extended;
        }

        // A merge at the edge goes as a whole.
        var lines = new GridLines(sheet, isRows);
        for (var tries = 0; tries < MaxTries && (line - near) * step < 0; tries++)
        {
            var range = extended.Primary;
            if (Line(step > 0 ? range.First : range.Last, isRows) != edge)
            {
                break;
            }

            line = lines.Next(PastMerges(range, line), step);
            extended = To(line < 0 || (line - near) * step >= 0 ? Line(state.Cell, isRows) : line, state);
            line = line < 0 ? near : line;
        }

        // Merges can hold the edge even with the line of the cell alone; then the selection grows on the other side.
        return extended.Primary == seen && lines.Next(Line(step > 0 ? seen.Last : seen.First, isRows), step) is >= 0 and var other ? To(other, state) : extended;

        GridSelection To(int to, in State from) => Extend(sheet, from, With(from.Reach, isRows, to), isRows, !isRows);

        // The end of the longest merge of a range that holds the edge and reaches over a line.
        int PastMerges(CellRange range, int from)
        {
            var past = from;
            foreach (var merge in sheet.Merges)
            {
                var (first, last) = step > 0 ? (Line(merge.First, isRows), Line(merge.Last, isRows)) : (Line(merge.Last, isRows), Line(merge.First, isRows));
                if (first == edge && range.Contains(merge.First) && (last - past) * step > 0 && (last - near) * step < 0)
                {
                    past = last;
                }
            }

            return past;
        }
    }

    /// <summary>
    /// Selects from the cell of a state to another one. Selected whole columns stay whole when only columns are added (<paramref name="keepsRows"/> for rows).
    /// </summary>
    internal static GridSelection Extend(GridSheet sheet, in State state, CellRef reach, bool keepsRows, bool keepsColumns)
    {
        var range = Between(state.Cell, reach);
        if (keepsRows && state.Range.First.Col == 0 && state.Range.Last.Col == s_sheet.Last.Col)
        {
            range = new CellRange(range.First with { Col = 0 }, range.Last with { Col = s_sheet.Last.Col });
        }

        if (keepsColumns && state.Range.First.Row == 0 && state.Range.Last.Row == s_sheet.Last.Row)
        {
            range = new CellRange(range.First with { Row = 0 }, range.Last with { Row = s_sheet.Last.Row });
        }

        return Select(SelectionGrowth.OverMerges(sheet, range), state.Cell, reach, state.Others);
    }

    /// <summary>A range that was begun in a cell; the active corner is the one on the side of <paramref name="reach"/>.</summary>
    internal static GridSelection Select(CellRange range, CellRef cell, CellRef reach, IReadOnlyList<CellRange> others)
    {
        var (isDown, isRight) = (reach.Row >= cell.Row, reach.Col >= cell.Col);
        var active = new CellRef(isDown ? range.Last.Row : range.First.Row, isRight ? range.Last.Col : range.First.Col);
        var anchor = new CellRef(isDown ? range.First.Row : range.Last.Row, isRight ? range.First.Col : range.Last.Col);
        return new GridSelection(active, anchor, others) { Start = cell == active ? null : cell, Reach = reach == active ? null : reach };
    }

    private static CellRef InSheet(CellRef cell) => new(Math.Clamp(cell.Row, 0, CellRef.MaxRows - 1), Math.Clamp(cell.Col, 0, CellRef.MaxColumns - 1));

    private static CellRange InSheet(CellRange range) => Between(InSheet(range.First), InSheet(range.Last));

    private static CellRange Between(CellRef a, CellRef b) => SelectionGrowth.Around(new CellRange(a, a), new CellRange(b, b));

    private static GridSelection SelectAll(GridSheet sheet, in State state, bool isRegionFirst)
    {
        var range = SelectionGrowth.OverMerges(sheet, state.Range);
        if (isRegionFirst && SelectionGrowth.ToRegion(sheet, range) is { } region && region != range)
        {
            region = SelectionGrowth.OverMerges(sheet, region);
            return Select(region, state.Cell, region.Last, []);
        }

        return Select(s_sheet, state.Cell, s_sheet.Last, []);
    }

    private static GridSelection SelectLines(GridSheet sheet, in State state, bool isColumns)
    {
        var others = state.Others.Select(Whole).ToArray();
        return Select(Whole(state.Range), state.Cell, LineEnd(state.Reach, isColumns), others);

        CellRange Whole(CellRange range) => SelectionGrowth.OverMerges(sheet, WholeLines(range, isColumns));
    }

    /// <summary>The whole columns or rows of a range, whatever merges they cut.</summary>
    internal static CellRange WholeLines(CellRange range, bool isColumns) => isColumns
        ? new CellRange(range.First with { Row = 0 }, LineEnd(range.Last, isColumns))
        : new CellRange(range.First with { Col = 0 }, LineEnd(range.Last, isColumns));

    /// <summary>The last cell of the column or row of a cell.</summary>
    internal static CellRef LineEnd(CellRef cell, bool isColumn) => isColumn ? cell with { Row = s_sheet.Last.Row } : cell with { Col = s_sheet.Last.Col };

    /// <summary>
    /// The next cell inside a selection of several: along the lines first, then across, then in the next range. Lines that merges cover whole are passed over
    /// at once, so the cost depends on the merges beside each other in a line and not on how wide they are.
    /// </summary>
    private static GridSelection Cycle(GridSheet sheet, GridSelection selection, in State state, bool isRows, int step)
    {
        CellRange[] areas = [.. selection.Others.Select(InSheet), InSheet(selection.Primary)];
        var (along, across) = (new GridLines(sheet, isRows), new GridLines(sheet, !isRows));
        var area = selection.Area is { } known && known < areas.Length && areas[known].Contains(state.Cell) ? known : Array.LastIndexOf(areas, state.Range);
        var start = Part(state.Cell, area);
        var line = Line(step > 0 ? start.Last : start.First, isRows);

        // A merge has its turn in the first of its lines that is shown, and its first cell can be in a hidden one.
        var cross = across.Next(Line(start.First, !isRows) - 1, 1) is >= 0 and var shown && shown <= Line(start.Last, !isRows) ? shown : Line(state.Cell, !isRows);

        // What a walk from the beginning of a line across has met: whether there is a place at all, and up to where the same merges cover all of them.
        var (isWhole, isEmpty, covered) = (false, true, 0);

        // Twice round means that no other cell of the selection is shown.
        for (var (rounds, looks) = (0, 0); rounds < 2 && looks < MaxCycleLooks; looks++)
        {
            line = Inside(along.Next(line, step), area, isRows);
            if (line < 0)
            {
                cross = isWhole && isEmpty ? -1 : Inside(across.Next(isWhole ? covered : cross, step), area, !isRows);
                if (cross < 0)
                {
                    area = (area + step + areas.Length) % areas.Length;
                    rounds += area == (step > 0 ? 0 : areas.Length - 1) ? 1 : 0;
                    cross = Inside(across.Next(Before(area, !isRows), step), area, !isRows);
                }

                // A range without a shown line across is left again at once.
                line = cross < 0 ? CellRef.MaxRows * step : Before(area, isRows);
                (isWhole, isEmpty) = (true, true);
                continue;
            }

            var cell = With(With(default, isRows, line), !isRows, cross);
            var block = Part(cell, area);
            if (block.First != block.Last)
            {
                // A merge has its turn in the first of its lines that is shown.
                var first = across.Next(Line(block.First, !isRows) - 1, 1);
                if (first != cross)
                {
                    var end = step > 0 ? Line(block.Last, !isRows) : first + 1;
                    covered = isEmpty ? end : step > 0 ? Math.Min(covered, end) : Math.Max(covered, end);
                    isEmpty = false;
                    line = Line(step > 0 ? block.Last : block.First, isRows);
                    continue;
                }

                cell = block.First;
            }

            // Where ranges overlap a cell can follow itself, which would look as if the key did nothing.
            if (cell != start.First)
            {
                return selection with { Start = cell, Area = area };
            }

            (isWhole, line) = (false, Line(step > 0 ? block.Last : block.First, isRows));
        }

        return selection;

        // The merge of a cell, or the cell. Whole lines that were selected by their headers can cut a merge; the part inside then counts as the merge.
        CellRange Part(CellRef cell, int index)
        {
            var (block, range) = (Block(sheet, cell), areas[index]);
            return new CellRange(
                new CellRef(Math.Max(block.First.Row, range.First.Row), Math.Max(block.First.Col, range.First.Col)),
                new CellRef(Math.Min(block.Last.Row, range.Last.Row), Math.Min(block.Last.Col, range.Last.Col)));
        }

        int Inside(int at, int index, bool ofRows) => at >= Line(areas[index].First, ofRows) && at <= Line(areas[index].Last, ofRows) ? at : -1;

        int Before(int index, bool ofRows) => step > 0 ? Line(areas[index].First, ofRows) - 1 : Line(areas[index].Last, ofRows) + 1;
    }

    /// <summary>A selection taken apart: the cell it was begun in, the range that holds it, the corner of that range that moves, and the other ranges.</summary>
    internal readonly record struct State(CellRef Cell, CellRange Range, CellRef Reach, IReadOnlyList<CellRange> Others, bool IsSeveral)
    {
        public static State Of(GridSheet sheet, GridSelection selection)
        {
            var (active, anchor) = (InSheet(selection.Active), InSheet(selection.Anchor));
            var (range, others) = (Between(active, anchor), selection.Others);
            var cell = InSheet(selection.Start ?? selection.Anchor);
            var reach = active;
            if (!range.Contains(cell))
            {
                var index = others.TakeWhile(other => !InSheet(other).Contains(cell)).Count();
                if (index < others.Count)
                {
                    var holder = InSheet(others[index]);
                    CellRange[] rest = [.. others.Where((_, i) => i != index), range];
                    (range, others, reach) = (holder, rest, holder.Last);
                }
                else
                {
                    cell = anchor;
                }
            }
            else if (selection.Reach is { } before && SelectionGrowth.OverMerges(sheet, Between(cell, InSheet(before))) == range)
            {
                reach = InSheet(before);
            }

            var isSeveral = others.Count > 0 || (range.First != range.Last && range != sheet.MergeAt(cell));
            return new State(cell, range, reach, others, isSeveral);
        }
    }
}
