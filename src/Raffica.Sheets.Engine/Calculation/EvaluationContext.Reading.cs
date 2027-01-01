using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Values;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What takes the numbers of a range one by one.</summary>
internal interface INumbers
{
    void Add(double number);
}

// The cells are read in blocks of the store: what was never written costs nothing.
internal sealed partial class EvaluationContext
{
    /// <summary>The value of one cell.</summary>
    public CellValue Read(SheetId target, CellRef cell)
    {
        var cells = Cells(target, new CellRange(cell, cell));
        CheckInterrupted();
        return cells.Get(cell.Row, cell.Col);
    }

    /// <summary>
    /// The cells of a sheet, for who reads only <paramref name="range"/> of them and reads it itself: the range counts as read.
    /// </summary>
    public CellStore Access(SheetId target, CellRange range)
    {
        var cells = Cells(target, range);
        CheckInterrupted();
        return cells;
    }

    public Workbook Workbook => workbook;

    /// <summary>The texts that <see cref="Functions.Criteria"/> looked at, one for each text and criterion.</summary>
    public long TextsJudged { get; set; }

    /// <summary>A text as a formula of this cell, for INDIRECT.</summary>
    public FormulaTree Parse(List<Token> tokens, string text) => trees.Parse(sheet, at, text, tokens);

    /// <summary>The sheet of the cell of the formula.</summary>
    public SheetId Sheet => sheet;

    /// <summary>The values of a range that are not empty, row by row.</summary>
    public IEnumerable<CellValue> StoredValues(SheetId target, CellRange range)
    {
        foreach (var (_, _, value) in Stored(target, range))
        {
            yield return value;
        }
    }

    // The values of a range as an array, with its empty cells; #NUM! for more than an array takes.
    private FormulaValue ReadArray(SheetId target, CellRange range)
    {
        if (!TryCreate(range.Last.Row - range.First.Row + 1, range.Last.Col - range.First.Col + 1, out var array))
        {
            return FormulaValue.Error(CellError.Num);
        }

        foreach (var (row, col, value) in Stored(target, range))
        {
            array[row - range.First.Row, col - range.First.Col] = value;
        }

        return FormulaValue.Of(array);
    }

    private CellStore Cells(SheetId target, CellRange range)
    {
        var worksheet = workbook.Sheet(target);

        // A sheet that was not read to its end would give empty cells where the file has values.
        if (!worksheet.IsLoaded)
        {
            throw Refused();
        }

        watcher?.Reads(target, range);
        return worksheet.Cells;
    }

    /// <summary>
    /// Gives <paramref name="into"/> the numbers of a range, row by row, without making values of the cells; the first error there is otherwise.
    /// </summary>
    public CellError Numbers<T>(SheetId target, CellRange range, ref T into)
        where T : struct, INumbers
    {
        var lastRow = Math.Min(range.Last.Row, workbook.Sheet(target).Cells.RowCount - 1);
        foreach (var (top, blocks) in Blocks(target, range))
        {
            if (blocks.Count == 1)
            {
                var error = Numbers(blocks[0].Block, Math.Max(range.First.Row - top, 0), Math.Min(lastRow - top, CellBlock.Mask), ref into);
                if (error != CellError.None)
                {
                    return error;
                }

                continue;
            }

            for (var row = Math.Max(top, range.First.Row); row <= Math.Min(top + CellBlock.Mask, lastRow); row++)
            {
                CheckWideRow(blocks.Count);
                foreach (var (_, block) in blocks)
                {
                    var i = row - top;
                    if (block.Kinds[i] == (byte)CellKind.Number)
                    {
                        into.Add(block.Numbers![i]);
                    }
                    else if (block.Kinds[i] == (byte)CellKind.Error)
                    {
                        return (CellError)block.Codes![i];
                    }
                }
            }
        }

        return CellError.None;
    }

    // One column, which is what nearly every range has. The running sums of a long column spend their time here.
    private static CellError Numbers<T>(CellBlock block, int first, int last, ref T into)
        where T : struct, INumbers
    {
        if (last < first)
        {
            // The range begins below the last row that has a cell.
            return CellError.None;
        }

        var kinds = block.Kinds.AsSpan(first, last - first + 1);
        var numbers = block.Numbers is { } stored ? stored.AsSpan(first, kinds.Length) : default;
        var taken = into;
        for (var i = 0; i < kinds.Length; i++)
        {
            if (kinds[i] == (byte)CellKind.Number)
            {
                taken.Add(numbers[i]);
            }
            else if (kinds[i] == (byte)CellKind.Error)
            {
                return (CellError)block.Codes![first + i];
            }
        }

        into = taken;
        return CellError.None;
    }

    public IEnumerable<(int Row, int Col, CellValue Value)> Stored(SheetId target, CellRange range)
    {
        var lastRow = Math.Min(range.Last.Row, workbook.Sheet(target).Cells.RowCount - 1);
        foreach (var (top, blocks) in Blocks(target, range))
        {
            for (var row = Math.Max(top, range.First.Row); row <= Math.Min(top + CellBlock.Mask, lastRow); row++)
            {
                CheckWideRow(blocks.Count);
                foreach (var (col, block) in blocks)
                {
                    if (block.Kinds[row - top] != (byte)CellKind.Empty)
                    {
                        yield return (row, col, block.ValueAt(row - top, workbook.Strings));
                    }
                }
            }
        }
    }

    // A band of many columns has more cells than are read without asking.
    private void CheckWideRow(int cells)
    {
        if (cells > ValuesPerCheck / CellBlock.Rows)
        {
            CheckInterrupted();
        }
    }

    // The blocks of the columns of a range that have cells, a band of 1,024 rows at a time, with the first row of the band. The list is used again.
    private IEnumerable<(int Top, List<(int Col, CellBlock Block)> Blocks)> Blocks(SheetId target, CellRange range)
    {
        var cells = Cells(target, range);
        CheckInterrupted();
        var columns = new List<(int Col, CellColumn Column)>();
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, cells.ColumnCount - 1); col++)
        {
            if (cells.ColumnAt(col) is { } column)
            {
                columns.Add((col, column));
            }
        }

        var lastRow = Math.Min(range.Last.Row, cells.RowCount - 1);
        var blocks = new List<(int Col, CellBlock Block)>(columns.Count);
        for (var i = range.First.Row >> CellBlock.Shift; i <= lastRow >> CellBlock.Shift && columns.Count > 0; i++)
        {
            blocks.Clear();
            foreach (var (col, column) in columns)
            {
                if (column.BlockAt(i) is { } block)
                {
                    blocks.Add((col, block));
                }
            }

            if (blocks.Count > 0)
            {
                CheckInterrupted();
                yield return (i << CellBlock.Shift, blocks);
            }
        }
    }
}
