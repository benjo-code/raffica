namespace GridSpike;

/// <summary>
/// The view state of one sheet on the UI thread: the display order of the rows below the frozen ones (a sort or filter is a
/// permutation of source rows, the cells never move), the row and column axes in display order, and the scroll offsets of the body
/// (DIPs below the frozen rows and right of the frozen columns). Nothing here is read by the render thread.
/// </summary>
public sealed class GridView
{
    /// <summary>Empty rows and columns shown after the last used one (Excel's sheet goes on; the spike shows a margin).</summary>
    public const int ExtraRows = 50, ExtraCols = 20;

    public GridSheet Sheet { get; }
    /// <summary>Display index (below the frozen rows) to source row; null = the source order.</summary>
    public int[]? Order { get; private set; }
    public AxisIndex RowAxis { get; private set; }
    public AxisIndex ColAxis { get; }
    public double ScrollX { get; private set; }
    public double ScrollY { get; private set; }
    /// <summary>Rows of the body in display order (data rows of the order, then the empty margin).</summary>
    public int BodyRows { get; private set; }
    public int DisplayRows => Sheet.FrozenRows + BodyRows;
    public int DisplayCols => ColAxis.Count;

    public GridView(GridSheet sheet)
    {
        Sheet = sheet;
        ColAxis = AxisIndex.Build(Math.Max(sheet.Cols, 1) + ExtraCols, sheet.ColumnWidth);
        RowAxis = BuildRows(null);
    }

    AxisIndex BuildRows(int[]? order)
    {
        int frozen = Sheet.FrozenRows;
        int data = order?.Length ?? Math.Max(Sheet.Rows - frozen, 0);
        BodyRows = data + ExtraRows;
        return AxisIndex.FromSource(frozen + BodyRows, GridSheet.DefaultRowHeight, Sheet.RowHeights, SourceRowWith(order));
    }

    Func<int, int> SourceRowWith(int[]? order)
    {
        int frozen = Sheet.FrozenRows;
        int dataEnd = frozen + (order?.Length ?? Math.Max(Sheet.Rows - frozen, 0));
        return d => d < frozen ? d : d < dataEnd ? (order is null ? d : order[d - frozen]) : Sheet.Rows + (d - dataEnd);
    }

    /// <summary>The source row of a display row (an empty margin row maps past the last used row).</summary>
    public int SourceRow(int display)
    {
        int frozen = Sheet.FrozenRows;
        if (display < frozen) return display;
        int data = Order?.Length ?? Math.Max(Sheet.Rows - frozen, 0);
        int k = display - frozen;
        if (k < data) return Order is null ? display : Order[k];
        return Sheet.Rows + (k - data);
    }

    /// <summary>A new display order (a sort or filter; null = the source order). The scroll position goes back to the top, as in Excel.</summary>
    public void SetOrder(int[]? order)
    {
        Order = order;
        RowAxis = BuildRows(order);
        ScrollY = 0;
    }

    public double FrozenHeight => RowAxis.Offset(Sheet.FrozenRows);
    public double FrozenWidth => ColAxis.Offset(Math.Min(Sheet.FrozenCols, ColAxis.Count));

    public double MaxScrollY(double bodyHeight) => Math.Max(0, RowAxis.Total - FrozenHeight - bodyHeight);
    public double MaxScrollX(double bodyWidth) => Math.Max(0, ColAxis.Total - FrozenWidth - bodyWidth);

    public void ScrollTo(double x, double y, double bodyWidth, double bodyHeight)
    {
        ScrollX = Math.Clamp(x, 0, MaxScrollX(bodyWidth));
        ScrollY = Math.Clamp(y, 0, MaxScrollY(bodyHeight));
    }

    /// <summary>The first display row of the body at the current scroll position.</summary>
    public int TopBodyRow => RowAxis.IndexAt(FrozenHeight + ScrollY);

    /// <summary>Scrolls by whole rows (the wheel: Excel moves three rows a notch), keeping the top row aligned.</summary>
    public void ScrollRows(int rows, double bodyWidth, double bodyHeight)
    {
        int top = Math.Clamp(TopBodyRow + rows, Sheet.FrozenRows, Math.Max(Sheet.FrozenRows, DisplayRows - 1));
        ScrollTo(ScrollX, RowAxis.Offset(top) - FrozenHeight, bodyWidth, bodyHeight);
    }

    /// <summary>Ctrl+End: the last used cell in the bottom-right corner of the body.</summary>
    public void ScrollToEnd(double bodyWidth, double bodyHeight)
    {
        int lastRow = Sheet.FrozenRows + (Order?.Length ?? Math.Max(Sheet.Rows - Sheet.FrozenRows, 0)) - 1;
        int lastCol = Math.Max(Sheet.Cols - 1, 0);
        double y = RowAxis.Offset(Math.Max(lastRow + 1, Sheet.FrozenRows)) - FrozenHeight - bodyHeight;
        double x = ColAxis.Offset(lastCol + 1) - FrozenWidth - bodyWidth;
        ScrollTo(x, y, bodyWidth, bodyHeight);
    }

    public void ScrollToHome() { ScrollX = 0; ScrollY = 0; }
}
