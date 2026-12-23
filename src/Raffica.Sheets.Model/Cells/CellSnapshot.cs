namespace Raffica.Sheets.Model;

/// <summary>The cells of a sheet as they were when <see cref="CellStore.Snapshot"/> was called. Immutable: any thread may read it while the store is written.</summary>
public sealed class CellSnapshot
{
    private readonly CellColumn?[] _columns;
    private readonly StringPool _strings;

    internal CellSnapshot(CellColumn?[] columns, StringPool strings, long revision)
    {
        _columns = columns;
        _strings = strings;
        Revision = revision;
    }

    /// <summary>The <see cref="CellStore.Revision"/> of the store this snapshot shows.</summary>
    public long Revision { get; }

    /// <inheritdoc cref="CellStore.Contains"/>
    public bool Contains(int row, int col) => CellGrid.Contains(_columns, row, col);

    /// <inheritdoc cref="CellStore.Get"/>
    public CellValue Get(int row, int col) => CellGrid.Value(_columns, _strings, row, col);

    /// <inheritdoc cref="CellStore.Style"/>
    public int Style(int row, int col) => CellGrid.Style(_columns, row, col);

    /// <inheritdoc cref="CellStore.Formula"/>
    public int Formula(int row, int col) => CellGrid.Formula(_columns, row, col);

    /// <inheritdoc cref="CellStore.Read"/>
    public void Read(int row, int col, int rows, int cols, Span<CellValue> into) => CellGrid.Read(_columns, _strings, row, col, rows, cols, into);
}
