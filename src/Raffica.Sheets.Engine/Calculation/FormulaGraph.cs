using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>The rows <paramref name="FirstRow"/> to <paramref name="LastRow"/>, both inside, of a column of formulas.</summary>
internal readonly record struct FormulaCells(SheetId Sheet, int Col, int FirstRow, int LastRow);

/// <summary>
/// Which formulas read which cells. It holds runs, formulas of one tree in rows that follow each other, and no cells: a column that was filled down is one entry. It
/// knows what the references of the trees say and nothing else, so what a formula finds out only when it is calculated is not in it. One thread at a time uses it.
/// </summary>
internal sealed class FormulaGraph
{
    // By the value of the id of the sheet, and the runs then by column.
    private readonly List<RunColumn?[]> _runs = [];
    private readonly List<ReaderIndex> _readers = [];

    public int RunCount { get; private set; }

    /// <summary>How many ranges and readings <see cref="Dependents"/> has compared with a change so far. The tests hold it against what it found.</summary>
    public long Examined => _readers.Sum(readers => readers.Examined);

    /// <summary>
    /// Puts a formula into cells and takes out what was there. It joins the run above or below that has the same tree: the same object, as <see cref="TreeCache"/>
    /// gives for a formula that was filled down.
    /// </summary>
    public void Add(FormulaCells cells, FormulaTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cells.Sheet.Value);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)cells.Col, (uint)CellRef.MaxColumns);
        ArgumentOutOfRangeException.ThrowIfNegative(cells.FirstRow);
        ArgumentOutOfRangeException.ThrowIfLessThan(cells.LastRow, cells.FirstRow);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cells.LastRow, CellRef.MaxRows);

        var column = ColumnOf(cells.Sheet, cells.Col);
        if (column.AtOrBelow(cells.FirstRow) is { } there && there.First <= cells.LastRow)
        {
            if (there.Tree == tree && there.First <= cells.FirstRow && there.Last >= cells.LastRow)
            {
                return;
            }

            Remove(column, cells.FirstRow, cells.LastRow);
        }

        var below = column.From(cells.LastRow + 1);
        if (below is not null && (below.First != cells.LastRow + 1 || below.Tree != tree))
        {
            below = null;
        }

        if (column.Above(cells.FirstRow) is { } above && above.Last == cells.FirstRow - 1 && above.Tree == tree)
        {
            if (below is not null)
            {
                Remove(column, below);
            }

            above.Last = below?.Last ?? cells.LastRow;
            Update(above);
        }
        else if (below is not null)
        {
            column.Remove(below);
            below.First = cells.FirstRow;
            column.Insert(below);
            Update(below);
        }
        else
        {
            Insert(column, new FormulaRun(cells.Sheet, cells.Col, cells.FirstRow, cells.LastRow, tree));
        }
    }

    /// <summary>Takes the formulas out of a range. A run that goes on at both sides of it becomes two.</summary>
    public void Remove(SheetId sheet, CellRange range)
    {
        var columns = ColumnsOf(sheet);
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, columns.Length - 1); col++)
        {
            if (columns[col] is { } column)
            {
                Remove(column, range.First.Row, range.Last.Row);
                if (column.Count == 0)
                {
                    columns[col] = null;
                }
            }
        }
    }

    /// <summary>The tree of the formula in a cell, null without one.</summary>
    public FormulaTree? TreeAt(SheetId sheet, CellRef at) => RunAt(sheet, at)?.Tree;

    /// <summary>The run that a cell is in, null without a formula. For reading only, and only until the next change.</summary>
    public FormulaRun? RunAt(SheetId sheet, CellRef at)
    {
        var columns = ColumnsOf(sheet);
        return at.Col < columns.Length && columns[at.Col]?.Above(at.Row + 1) is { } run && run.Last >= at.Row ? run : null;
    }

    /// <summary>Adds the formulas in a range to <paramref name="into"/>, a run at a time, by column and row. No cell is in it twice.</summary>
    public void FormulasIn(SheetId sheet, CellRange range, List<FormulaCells> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var columns = ColumnsOf(sheet);
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, columns.Length - 1); col++)
        {
            if (columns[col] is not { } column)
            {
                continue;
            }

            for (var run = column.AtOrBelow(range.First.Row); run is not null && run.First <= range.Last.Row; run = column.From(run.Last + 1))
            {
                into.Add(new FormulaCells(sheet, col, Math.Max(run.First, range.First.Row), Math.Min(run.Last, range.Last.Row)));
            }
        }
    }

    /// <summary>
    /// Adds the formulas with a reference to a cell of <paramref name="changed"/> to <paramref name="into"/>, in no order: not those that read these in turn. A formula
    /// is in it once for each of its references that does. No cell is visited, and nothing is made but the entries of the list.
    /// </summary>
    public void Dependents(SheetId sheet, CellRange changed, List<FormulaCells> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (sheet.Value < _readers.Count)
        {
            _readers[sheet.Value].Readers(changed, into);
        }
    }

    private void Remove(RunColumn column, int first, int last)
    {
        while (column.AtOrBelow(first) is { } run && run.First <= last)
        {
            if (run.First < first)
            {
                var end = run.Last;
                run.Last = first - 1;
                Update(run);
                if (end > last)
                {
                    Insert(column, new FormulaRun(run.Sheet, run.Col, last + 1, end, run.Tree));
                }
            }
            else if (run.Last > last)
            {
                column.Remove(run);
                run.First = last + 1;
                column.Insert(run);
                Update(run);
            }
            else
            {
                Remove(column, run);
            }
        }
    }

    private void Insert(RunColumn column, FormulaRun run)
    {
        column.Insert(run);
        RunCount++;
        for (var i = 0; i < run.Readings.Length; i++)
        {
            ref var reading = ref run.Readings[i];
            if (!ReferenceRows.TryColumns(run.Tree.References[i], run.Col, out reading.Left, out reading.Right))
            {
                reading.Left = -1;
            }
        }

        Update(run);
    }

    private void Remove(RunColumn column, FormulaRun run)
    {
        column.Remove(run);
        RunCount--;
        for (var i = 0; i < run.Readings.Length; i++)
        {
            if (run.Readings[i].Range is not null)
            {
                ReadersOf(run, i).Update(run, i, 0, -1);
            }
        }
    }

    // After the rows of a run have changed.
    private void Update(FormulaRun run)
    {
        for (var i = 0; i < run.Readings.Length; i++)
        {
            if (run.Readings[i].Left < 0)
            {
                continue;
            }

            var (row, top, bottom) = (run.First, int.MaxValue, -1);
            while (ReferenceRows.Next(run.Tree.References[i], ref row, run.Last, out var piece))
            {
                (top, bottom) = (Math.Min(top, piece.Top), Math.Max(bottom, piece.Bottom));
            }

            ReadersOf(run, i).Update(run, i, top, bottom);
        }
    }

    private ReaderIndex ReadersOf(FormulaRun run, int reference)
    {
        var target = run.Tree.References[reference].Sheet;
        target = target == SheetId.None ? run.Sheet : target;
        while (_readers.Count <= target.Value)
        {
            _readers.Add(new ReaderIndex());
        }

        return _readers[target.Value];
    }

    private RunColumn?[] ColumnsOf(SheetId sheet) => sheet.Value < _runs.Count ? _runs[sheet.Value] : [];

    private RunColumn ColumnOf(SheetId sheet, int col)
    {
        while (_runs.Count <= sheet.Value)
        {
            _runs.Add([]);
        }

        var columns = _runs[sheet.Value];
        if (col >= columns.Length)
        {
            Array.Resize(ref columns, Math.Min(CellRef.MaxColumns, Math.Max(col + 1, 2 * columns.Length)));
            _runs[sheet.Value] = columns;
        }

        return columns[col] ??= new RunColumn();
    }
}
