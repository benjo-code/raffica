namespace Raffica.Sheets.Model;

/// <summary>The cells of a range as they were when it was taken, whatever becomes of the sheet afterwards.</summary>
internal sealed class CopiedCells
{
    private readonly CellSnapshot _cells;
    private readonly int[] _columnStyles;
    private readonly Dictionary<int, int> _rowStyles;

    public CopiedCells(Worksheet sheet, CellRange range)
    {
        (Range, _cells, _columnStyles) = (range, sheet.Cells.Snapshot(), sheet.ColumnStyles());
        Rows = sheet.RowInfos.Where(row => row.Key >= range.First.Row && row.Key <= range.Last.Row).ToDictionary();
        _rowStyles = Rows.Where(row => row.Value.Style is not null).ToDictionary(row => row.Key, row => row.Value.Style!.Value);
        Columns = [.. sheet.Columns.Where(column => column.Min <= range.Last.Col && column.Max >= range.First.Col)];
        Extras = sheet.ExtraItems.Where(extra => range.Contains(extra.Key)).ToDictionary();
    }

    public CellRange Range { get; }

    /// <summary>What the rows and columns of the range have of their own.</summary>
    public IReadOnlyDictionary<int, RowInfo> Rows { get; }

    public IReadOnlyList<ColumnInfo> Columns { get; }

    public IReadOnlyDictionary<CellRef, CellExtra> Extras { get; }

    /// <summary>The rows with a style of their own.</summary>
    public IReadOnlyDictionary<int, int> RowStyles => _rowStyles;

    public int ColumnStyle(int col) => _columnStyles[col];

    public CellValue Get(CellRef at) => _cells.Get(at.Row, at.Col);

    public int Formula(CellRef at) => _cells.Formula(at.Row, at.Col);

    /// <summary>The style a cell was shown with.</summary>
    public int StyleOf(CellRef at) => _cells.Contains(at.Row, at.Col) ? _cells.Style(at.Row, at.Col) : StyleAround(at);

    /// <summary>The style that a cell which is not there was shown with.</summary>
    public int StyleAround(CellRef at) => _rowStyles.TryGetValue(at.Row, out var style) ? style : _columnStyles[at.Col];

    /// <summary>The entry of the text of a cell in the pool of the workbook, -1 for another value.</summary>
    public int TextId(CellRef at) => BlockAt(at) is { } block && (CellKind)block.Kinds[at.Row & CellBlock.Mask] == CellKind.Text ? block.Codes![at.Row & CellBlock.Mask] : -1;

    /// <summary>The cells that were there, column by column.</summary>
    public IEnumerable<CellRef> Stored()
    {
        for (var col = Range.First.Col; col <= Math.Min(Range.Last.Col, _cells.ColumnCount - 1); col++)
        {
            for (var i = Range.First.Row >> CellBlock.Shift; i <= Range.Last.Row >> CellBlock.Shift && i < _cells.ColumnAt(col)?.Blocks.Length; i++)
            {
                if (_cells.ColumnAt(col)!.BlockAt(i) is not { } block)
                {
                    continue;
                }

                var top = i << CellBlock.Shift;
                for (var row = Math.Max(top, Range.First.Row); row <= Math.Min(top + CellBlock.Mask, Range.Last.Row); row++)
                {
                    if (block.IsUsed(row & CellBlock.Mask))
                    {
                        yield return new CellRef(row, col);
                    }
                }
            }
        }
    }

    private CellBlock? BlockAt(CellRef at) => _cells.ColumnAt(at.Col)?.BlockAt(at.Row >> CellBlock.Shift);
}
