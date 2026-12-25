using Raffica.Sheets.Model;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>Works out scroll positions. Every one that it gives is inside the sheet: never negative and never past the last row or column.</summary>
public static class GridScroll
{
    /// <summary>The scroll of a view moved into the sheet, whose last row and column stand at the bottom right at most.</summary>
    public static (double X, double Y) Clamp(GridGeometry g, GridSheet s, in GridViewport v)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(s);

        // First down: the rows in view decide how wide the row numbers are, and so what is left for the columns.
        var y = Clamp(g.Rows, ViewPanes.Of(g, s, v).Down, v.ScrollY);
        return (Clamp(g.Columns, ViewPanes.Of(g, s, v with { ScrollY = y }).Across, v.ScrollX), y);
    }

    /// <summary>What headers and frozen cells leave of a view for the part that scrolls. In a direction where that is 0 every scroll is clamped to 0.</summary>
    public static (double X, double Y) Room(GridGeometry g, GridSheet s, in GridViewport v)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(s);
        var panes = ViewPanes.Of(g, s, v);
        return (panes.Across.Room, panes.Down.Room);
    }

    /// <summary>
    /// The smallest scroll that shows a cell or its merge whole; a larger one than the view from its start. A frozen cell and one before the frozen ones, which
    /// is never shown, scroll nothing.
    /// </summary>
    public static (double X, double Y) Reveal(GridGeometry g, GridSheet s, in GridViewport v, CellRef cell)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(s);
        var range = s.MergeAt(cell) ?? new CellRange(cell, cell);
        var moved = v with { ScrollY = Reveal(g.Rows, ViewPanes.Of(g, s, v).Down, range.First.Row, range.Last.Row) };
        moved = moved with { ScrollX = Reveal(g.Columns, ViewPanes.Of(g, s, moved).Across, range.First.Col, range.Last.Col) };
        return Clamp(g, s, moved);
    }

    /// <summary>
    /// The smallest scroll that shows the row and the column of a cell whole, whatever it is merged with. In a direction where one is larger than the view
    /// nothing scrolls. For a cell that the pointer is on, which must not run away from it.
    /// </summary>
    public static (double X, double Y) Uncover(GridGeometry g, GridSheet s, in GridViewport v, CellRef cell)
    {
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(s);
        var moved = v with { ScrollY = Uncover(g.Rows, ViewPanes.Of(g, s, v).Down, cell.Row) };
        moved = moved with { ScrollX = Uncover(g.Columns, ViewPanes.Of(g, s, moved).Across, cell.Col) };
        return Clamp(g, s, moved);
    }

    /// <summary>
    /// The scroll after a change of the zoom that keeps what is under a point of the view there. Over the headers and the frozen cells, which do not scroll,
    /// the first cells behind them keep their place.
    /// </summary>
    public static (double X, double Y) ZoomAround(GridGeometry from, GridGeometry to, GridSheet s, in GridViewport v, SKPoint point)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(s);
        var old = ViewPanes.Of(from, s, v);
        var moved = v with { ScrollY = Zoom(from.Rows, to.Rows, old.Down, ViewPanes.Of(to, s, v).Down, point.Y) };
        moved = moved with { ScrollX = Zoom(from.Columns, to.Columns, old.Across, ViewPanes.Of(to, s, moved).Across, point.X) };
        return Clamp(to, s, moved);
    }

    private static double Clamp(AxisIndex axis, in ViewPane pane, double scroll) =>
        pane.Room <= 0 || double.IsNaN(scroll) ? 0 : Math.Clamp(scroll, 0, Math.Max(0, axis.Total - pane.BodyStart - pane.Room));

    private static double Reveal(AxisIndex axis, in ViewPane pane, int first, int last)
    {
        first = Math.Clamp(first, 0, axis.Count - 1);
        if (first < pane.FrozenTo)
        {
            return pane.Scrolled;
        }

        var (start, end) = (axis.Offset(first) - pane.BodyStart, axis.Offset(Math.Clamp(last, first, axis.Count - 1) + 1) - pane.BodyStart);
        var (top, bottom) = (pane.Scrolled, pane.Scrolled + pane.Room);
        return (start >= top && end <= bottom) || (start <= top && end >= bottom) ? top
            : start < top || end - start >= pane.Room ? start
            : end - pane.Room;
    }

    private static double Uncover(AxisIndex axis, in ViewPane pane, int index) =>
        index < axis.Count && axis.Size(index) > pane.Room ? pane.Scrolled : Reveal(axis, pane, index, index);

    private static double Zoom(AxisIndex from, AxisIndex to, in ViewPane old, in ViewPane pane, double point)
    {
        var place = old.BodyStart + old.Scrolled + (double.IsFinite(point) ? Math.Clamp(point - old.Split, 0, Math.Max(0, old.Room)) : 0);
        var index = Math.Min(from.IndexAt(place), to.Count - 1);
        if (index < 0)
        {
            return 0;
        }

        var share = Math.Clamp((place - from.Offset(index)) / from.Size(index), 0, 1);
        var under = double.IsFinite(point) ? Math.Clamp(point - pane.Split, 0, Math.Max(0, pane.Room)) : 0;
        return to.Offset(index) + (share * to.Size(index)) - pane.BodyStart - under;
    }
}
