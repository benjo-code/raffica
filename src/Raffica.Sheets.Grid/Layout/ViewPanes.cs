namespace Raffica.Sheets.Grid;

/// <summary>
/// One direction of a view: the header ends and the cells start at <paramref name="Start"/>, first the frozen ones, then those that scroll.
/// </summary>
/// <param name="Start">Where the cells begin in the view.</param>
/// <param name="End">Where the view ends.</param>
/// <param name="FrozenFrom">The first frozen item. What is before it is not shown.</param>
/// <param name="FrozenTo">The first item that scrolls.</param>
/// <param name="FrozenStart">Where the first frozen item begins in the sheet.</param>
/// <param name="BodyStart">Where the first item that scrolls begins in the sheet.</param>
/// <param name="Scrolled">How far the items behind the frozen ones are scrolled.</param>
internal readonly record struct ViewPane(double Start, double End, int FrozenFrom, int FrozenTo, double FrozenStart, double BodyStart, double Scrolled)
{
    public double FrozenSize => BodyStart - FrozenStart;

    /// <summary>What is added to a place in the sheet to get the one in the view, for the frozen part.</summary>
    public double FrozenShift => Start - FrozenStart;

    /// <summary>Likewise for the part that scrolls.</summary>
    public double BodyShift => FrozenShift - Scrolled;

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
        var down = Pane(geometry.Rows, geometry.ColumnHeaderHeight, height, sheet.FrozenFrom.Row, sheet.FrozenTo.Row, viewport.ScrollY);

        // The last row in view decides how wide the row numbers are.
        var last = geometry.Rows.IndexAt(Math.BitDecrement(down.Room > 0 ? down.BodyStart + down.Scrolled + down.Room : down.Split - down.FrozenShift));
        var across = Pane(geometry.Columns, geometry.RowHeaderWidth(last), width, sheet.FrozenFrom.Col, sheet.FrozenTo.Col, viewport.ScrollX);
        return new ViewPanes(width, height, across, down);
    }

    private static ViewPane Pane(AxisIndex axis, double header, double size, int from, int to, double scroll)
    {
        (from, to) = (Math.Min(from, axis.Count), Math.Min(to, axis.Count));
        var (frozenStart, bodyStart) = (axis.Offset(from), axis.Offset(to));
        var scrolled = double.IsNaN(scroll) ? 0 : Math.Clamp(scroll, 0, Math.Max(0, axis.Total - bodyStart));
        return new ViewPane(Math.Min(size, header), size, from, to, frozenStart, bodyStart, scrolled);
    }

    private static float ViewSize(float size) => float.IsNaN(size) ? 0 : Math.Clamp(size, 0, MaxViewSize);
}
