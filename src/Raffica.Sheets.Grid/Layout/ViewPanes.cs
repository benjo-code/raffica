namespace Raffica.Sheets.Grid;

/// <summary>
/// One direction of a view: the header ends and the cells start at <paramref name="Start"/>, first the frozen ones, then those that scroll.
/// </summary>
internal readonly record struct ViewPane(double Start, double End, int FrozenCount, double FrozenSize, double Scrolled)
{
    /// <summary>Where the frozen part ends and the rest begins.</summary>
    public double Split => Math.Min(End, Start + FrozenSize);

    /// <summary>The room of the part that scrolls.</summary>
    public double Room => End - Split;
}

/// <summary>How a view is divided into headers, frozen cells and the rest, with the scroll kept inside the sheet.</summary>
internal readonly record struct ViewPanes(float Width, float Height, ViewPane Across, ViewPane Down)
{
    private const float MaxViewSize = 100_000;

    public static ViewPanes Of(GridGeometry geometry, GridSheet sheet, in GridViewport viewport)
    {
        var (width, height) = (ViewSize(viewport.Width), ViewSize(viewport.Height));
        var down = Pane(geometry.Rows, geometry.ColumnHeaderHeight, height, sheet.FrozenRows, viewport.ScrollY);

        // The last row in view decides how wide the row numbers are.
        var last = geometry.Rows.IndexAt(Math.BitDecrement(down.Room > 0 ? down.FrozenSize + down.Scrolled + down.Room : down.Split - down.Start));
        var across = Pane(geometry.Columns, geometry.RowHeaderWidth(last), width, sheet.FrozenColumns, viewport.ScrollX);
        return new ViewPanes(width, height, across, down);
    }

    private static ViewPane Pane(AxisIndex axis, double header, double size, int frozen, double scroll)
    {
        frozen = Math.Min(frozen, axis.Count);
        var frozenSize = axis.Offset(frozen);
        var scrolled = double.IsNaN(scroll) ? 0 : Math.Clamp(scroll, 0, Math.Max(0, axis.Total - frozenSize));
        return new ViewPane(Math.Min(size, header), size, frozen, frozenSize, scrolled);
    }

    private static float ViewSize(float size) => float.IsNaN(size) ? 0 : Math.Clamp(size, 0, MaxViewSize);
}
