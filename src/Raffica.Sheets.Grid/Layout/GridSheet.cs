using System.Collections.ObjectModel;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What the grid shows of a sheet, as it was when it was captured. Immutable: any thread may read it while the file is read on.</summary>
public sealed class GridSheet
{
    private const int DefaultBaseColumnWidth = 8;

    private readonly MergeIndex _merges;
    private GridGeometry? _lines;

    private GridSheet(Workbook workbook, Worksheet sheet, int loadedRows)
    {
        Cells = sheet.Cells.Snapshot();
        LoadedRows = loadedRows;

        var rows = new SortedList<int, RowInfo>(sheet.RowInfos.Count);
        foreach (var (row, info) in sheet.RowInfos)
        {
            rows.Add(row, info);
        }

        Rows = new ReadOnlyDictionary<int, RowInfo>(rows);
        Columns = Array.AsReadOnly(sheet.Columns.ToArray());
        _merges = new MergeIndex([.. sheet.Merges]);
        ConditionalFormats = Array.AsReadOnly(sheet.ConditionalFormats.ToArray());

        var view = sheet.View;
        FrozenRows = Math.Clamp(view.FrozenRows, 0, CellRef.MaxRows);
        FrozenColumns = Math.Clamp(view.FrozenColumns, 0, CellRef.MaxColumns);

        // Excel's own limits of the zoom.
        ZoomPercent = Math.Clamp(view.ZoomPercent, 10, 400);
        ShowGridLines = view.ShowGridLines;
        Date1904 = workbook.Date1904;

        // The model keeps this element as it is in the file.
        var format = sheet.Unknown.Elements.FirstOrDefault(e => e.LocalName == "sheetFormatPr") is { } element ? StyleXml.Parse(element.Xml) : null;
        DefaultRowHeightPt = format?.Number("defaultRowHeight") is >= 0 and var height ? height : null;
        DefaultColumnWidth = format?.Number("defaultColWidth") is >= 0 and var width ? width : null;
        BaseColumnWidth = Math.Clamp(format?.Integer("baseColWidth") ?? DefaultBaseColumnWidth, 0, 255);

        var (usedRows, usedColumns) = (sheet.Cells.RowCount, sheet.Cells.ColumnCount);
        foreach (var merge in Merges)
        {
            usedRows = Math.Max(usedRows, merge.Last.Row + 1);
            usedColumns = Math.Max(usedColumns, merge.Last.Col + 1);
        }

        (UsedRows, UsedColumns) = (usedRows, usedColumns);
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

    public int FrozenRows { get; }

    public int FrozenColumns { get; }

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
    internal GridGeometry Lines => _lines ??= GridGeometry.Of(this, 1, 7);

    /// <summary>
    /// Call on the thread that owns the file, between reads. <paramref name="loadedRows"/>: rows with a smaller index were read;
    /// <see cref="int.MaxValue"/> when the sheet is loaded.
    /// </summary>
    public static GridSheet Capture(Workbook workbook, Worksheet sheet, int loadedRows)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentOutOfRangeException.ThrowIfNegative(loadedRows);
        return new GridSheet(workbook, sheet, loadedRows);
    }

    /// <summary>The merge that covers a cell, null for none.</summary>
    public CellRange? MergeAt(CellRef cell) => _merges.Find(cell);
}
