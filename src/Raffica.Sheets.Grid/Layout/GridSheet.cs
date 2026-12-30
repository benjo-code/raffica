using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What the grid shows of a sheet, as it was when it was captured. Immutable: any thread may read it while the file is read on.</summary>
public sealed class GridSheet
{
    private const int DefaultBaseColumnWidth = 8;

    // The merges of the model, which the index was made from.
    private readonly IReadOnlyList<CellRange> _allMerges;
    private readonly MergeIndex _merges;

    // Of the capture before, until this one has its own.
    private readonly GridGeometry? _linesBefore;
    private GridGeometry? _lines;

    private GridSheet(Workbook workbook, Worksheet sheet, int loadedRows, GridSheet? before)
    {
        Cells = sheet.Cells.Snapshot();
        LoadedRows = loadedRows;
        Rows = sheet.SnapshotRows();
        Columns = sheet.Columns.Snapshot();
        ConditionalFormats = sheet.ConditionalFormats.Snapshot();
        _allMerges = sheet.Merges.Snapshot();
        _merges = before is not null && ReferenceEquals(before._allMerges, _allMerges) ? before._merges : new MergeIndex([.. _allMerges]);
        _linesBefore = before?._lines ?? before?._linesBefore;

        var view = sheet.View;
        var from = InSheet(view.FrozenFrom) ?? default;
        var (rowSplit, columnSplit) = (Math.Clamp(view.FrozenRows, 0, CellRef.MaxRows), Math.Clamp(view.FrozenColumns, 0, CellRef.MaxColumns));

        // Without frozen cells in a direction all of it scrolls, and the place of the view only says how far it was scrolled.
        FrozenFrom = new CellRef(rowSplit > 0 ? from.Row : 0, columnSplit > 0 ? from.Col : 0);
        FrozenTo = new CellRef(Math.Min(CellRef.MaxRows, FrozenFrom.Row + rowSplit), Math.Min(CellRef.MaxColumns, FrozenFrom.Col + columnSplit));
        ScrollStart = StartOf(InSheet(view.ScrollStart), from, rowSplit > 0, columnSplit > 0) is { } start
            ? new CellRef(Math.Min(CellRef.MaxRows - 1, Math.Max(start.Row, FrozenTo.Row)), Math.Min(CellRef.MaxColumns - 1, Math.Max(start.Col, FrozenTo.Col)))
            : null;
        ActiveCell = InSheet(view.ActiveCell);

        // Excel's own limits of the zoom.
        ZoomPercent = Math.Clamp(view.ZoomPercent, 10, 400);
        ShowGridLines = view.ShowGridLines;
        Date1904 = workbook.Date1904;

        // The model keeps this element as it is in the file.
        var format = sheet.Unknown.Elements.FirstOrDefault(e => e.LocalName == "sheetFormatPr") is { } element ? StyleXml.Parse(element.Xml) : null;
        DefaultRowHeightPt = format?.Number("defaultRowHeight") is >= 0 and var height ? height : null;
        DefaultColumnWidth = format?.Number("defaultColWidth") is >= 0 and var width ? width : null;
        BaseColumnWidth = Math.Clamp(format?.Integer("baseColWidth") ?? DefaultBaseColumnWidth, 0, 255);

        (UsedRows, UsedColumns) = (Math.Max(sheet.Cells.RowCount, _merges.End.Rows), Math.Max(sheet.Cells.ColumnCount, _merges.End.Columns));
    }

    public CellSnapshot Cells { get; }

    /// <summary>Rows with a smaller index were read; <see cref="int.MaxValue"/> for a loaded sheet.</summary>
    public int LoadedRows { get; }

    public bool IsComplete => LoadedRows == int.MaxValue;

    /// <summary>The rows that have something of their own, in ascending order.</summary>
    public IReadOnlyDictionary<int, RowInfo> Rows { get; }

    public IReadOnlyList<ColumnInfo> Columns { get; }

    /// <summary>The merges in the order of the file. Of merges that overlap in a damaged file only the first is here; the model keeps them all.</summary>
    public IReadOnlyList<CellRange> Merges => _merges.Merges;

    public IReadOnlyList<ConditionalFormat> ConditionalFormats { get; }

    /// <summary>
    /// The first frozen row and column. They are not the first of the sheet in a file whose panes were frozen while it was scrolled: what is before them is not
    /// shown and cannot be scrolled to.
    /// </summary>
    public CellRef FrozenFrom { get; }

    /// <summary>The first row and column that scroll. One past the last of the sheet when all are frozen.</summary>
    public CellRef FrozenTo { get; }

    /// <summary>The first cell of the part that scrolls, as the file was left, never one before <see cref="FrozenTo"/>. Null when the file does not say it.</summary>
    public CellRef? ScrollStart { get; }

    /// <summary>The cell for the input, as the file was left. It may be one that is not shown. Null when the file does not say it.</summary>
    public CellRef? ActiveCell { get; }

    public int ZoomPercent { get; }

    public bool ShowGridLines { get; }

    public bool Date1904 { get; }

    public double? DefaultRowHeightPt { get; }

    /// <summary>In characters of the widest digit, as a column's width.</summary>
    public double? DefaultColumnWidth { get; }

    public int BaseColumnWidth { get; }

    /// <summary>One past the last row that has a cell or belongs to a merge.</summary>
    public int UsedRows { get; }

    /// <summary>One past the last column that has a cell or belongs to a merge.</summary>
    public int UsedColumns { get; }

    /// <summary>
    /// The sizes at zoom 1, for what asks only which rows and columns are shown. Made on first use; two threads at once make it twice, which does no harm.
    /// </summary>
    internal GridGeometry Lines => _lines ??= GridGeometry.Of(this, 1, 7, _linesBefore);

    /// <summary>
    /// Call on the thread that owns the file, between reads. <paramref name="loadedRows"/>: rows with a smaller index were read;
    /// <see cref="int.MaxValue"/> when the sheet is loaded. The rows, columns, merges and colour rules that did not change since the capture <paramref name="before"/> of the
    /// same sheet are the same objects, so that a capture after an edit costs what the edit changed.
    /// </summary>
    public static GridSheet Capture(Workbook workbook, Worksheet sheet, int loadedRows, GridSheet? before = null)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentOutOfRangeException.ThrowIfNegative(loadedRows);
        return new GridSheet(workbook, sheet, loadedRows, before);
    }

    /// <summary>The cell format of a cell that was read: its own one, else that of its row, else that of its column.</summary>
    public int StyleAt(CellRef cell) =>
        Cells.Contains(cell.Row, cell.Col) ? Cells.Style(cell.Row, cell.Col)
        : Rows.TryGetValue(cell.Row, out var row) && row.Style is { } style ? style
        : Columns.FirstOrDefault(c => c.Min <= cell.Col && cell.Col <= c.Max)?.Style ?? 0;

    /// <summary>The merge that covers a cell, null for none.</summary>
    public CellRange? MergeAt(CellRef cell) => _merges.Find(cell);

    /// <summary>
    /// Where a sheet was scrolled to. With frozen cells in one direction only, Excel takes the other one from the view and not from the pane (probed 2026-12-25).
    /// </summary>
    private static CellRef? StartOf(CellRef? pane, CellRef view, bool hasFrozenRows, bool hasFrozenColumns)
    {
        if (hasFrozenRows == hasFrozenColumns)
        {
            return pane;
        }

        var start = hasFrozenRows ? new CellRef(pane?.Row ?? 0, view.Col) : new CellRef(view.Row, pane?.Col ?? 0);
        return pane is null && start == default ? null : start;
    }

    private static CellRef? InSheet(CellRef? cell) => cell is { Row: >= 0 and < CellRef.MaxRows, Col: >= 0 and < CellRef.MaxColumns } ? cell : null;
}
