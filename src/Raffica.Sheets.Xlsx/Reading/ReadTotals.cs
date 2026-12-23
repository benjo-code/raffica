namespace Raffica.Sheets.Xlsx.Reading;

/// <summary>What was read so far from all parts of a file, which the limits judge together.</summary>
internal sealed class ReadTotals(XlsxLimits limits)
{
    public XlsxLimits Limits => limits;

    private long _cells;
    private int _blocks;
    private long _items;

    /// <summary>Counts a cell, or a row that has something of its own.</summary>
    public void AddCell(string partName)
    {
        if (++_cells > limits.MaxCells)
        {
            throw new XlsxLimitException(XlsxLimitKind.Cells, partName);
        }
    }

    public void AddBlocks(int count, string partName)
    {
        _blocks += count;
        if (_blocks > limits.MaxCellBlocks)
        {
            throw new XlsxLimitException(XlsxLimitKind.Cells, partName);
        }
    }

    /// <summary>Counts what is kept outside the cells: an entry of a list, a formula or range of a rule, an element the model does not know.</summary>
    public void AddItems(int count, string partName)
    {
        _items += count;
        if (_items > limits.MaxItems)
        {
            throw new XlsxLimitException(XlsxLimitKind.Items, partName);
        }
    }
}
