using Raffica.Sheets.Model;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

public enum GridHitKind
{
    None,
    Cell,
    ColumnHeader,
    RowHeader,
    Corner,
    ColumnEdge,
    RowEdge,
}

/// <summary>What is at a point of a view.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Cell">
/// The cell, the first one of a merge. For a column header or the edge at the end of a column (0, column), for a row (row, 0).
/// </param>
public readonly record struct GridHit(GridHitKind Kind, CellRef Cell)
{
    // How far from an edge between two headers the pointer takes hold of it, but never more than a third of the header.
    private const float Grip = 4;

    /// <summary>
    /// What a pointer takes hold of: next to the edge between two headers it is the edge, in a merge the first cell. Looks at the headers of the frame, so it
    /// costs what is visible.
    /// </summary>
    public static GridHit At(GridFrame frame, SKPoint point) => Find(frame, point, isExact: false);

    /// <summary>What the point itself is on: a header over all of its length, and in a merge the row and the column that cross there. Never an edge.</summary>
    public static GridHit Under(GridFrame frame, SKPoint point) => Find(frame, point, isExact: true);

    private static GridHit Find(GridFrame frame, SKPoint point, bool isExact)
    {
        ArgumentNullException.ThrowIfNull(frame);
        foreach (var region in frame.Regions)
        {
            if (!region.Clip.Contains(point))
            {
                continue;
            }

            return region.Kind switch
            {
                RegionKind.HeaderCorner => new GridHit(GridHitKind.Corner, default),
                RegionKind.ColumnHeaders => Header(frame, region, point.X, isColumn: true, isExact),
                RegionKind.RowHeaders => Header(frame, region, point.Y, isColumn: false, isExact),
                _ => InCells(frame, region, point, isExact),
            };
        }

        return default;
    }

    private static GridHit Header(GridFrame frame, GridRegion region, float at, bool isColumn, bool isExact)
    {
        var (header, edge) = isColumn ? (GridHitKind.ColumnHeader, GridHitKind.ColumnEdge) : (GridHitKind.RowHeader, GridHitKind.RowEdge);
        var found = Find(region, at, isColumn);
        if (isExact)
        {
            return found is null ? default : new GridHit(header, found.Cell);
        }

        if (found is not { } box)
        {
            // Just behind the last one its edge can still be taken.
            return EndingAt(frame, at, Grip, isColumn) is { } last ? new GridHit(edge, last.Cell) : default;
        }

        var (start, end) = Extent(box, isColumn);
        var grip = Math.Min(Grip, (end - start) / 3);
        if (end - at <= grip && end <= Extent(region.Clip, isColumn).End)
        {
            return new GridHit(edge, box.Cell);
        }

        // The edge before this one belongs to the header that ends there, which may be a frozen one; it is not there when that header is scrolled out.
        return at - start <= grip && EndingAt(frame, start, 0.5f, isColumn) is { } before
            ? new GridHit(edge, before.Cell)
            : new GridHit(header, box.Cell);
    }

    private static GridHit InCells(GridFrame frame, GridRegion region, SKPoint point, bool isExact)
    {
        var (row, column) = (-1, -1);
        foreach (var headers in frame.Regions)
        {
            if (headers.Kind == RegionKind.ColumnHeaders && Contains(headers.Clip, point.X, isColumn: true))
            {
                column = Find(headers, point.X, isColumn: true)?.Cell.Col ?? -1;
            }
            else if (headers.Kind == RegionKind.RowHeaders && Contains(headers.Clip, point.Y, isColumn: false))
            {
                row = Find(headers, point.Y, isColumn: false)?.Cell.Row ?? -1;
            }
        }

        if (row < 0 || column < 0)
        {
            return default;
        }

        var cell = new CellRef(row, column);
        foreach (var box in region.Cells)
        {
            if (!isExact && box.Merge.First != box.Merge.Last && box.Merge.Contains(cell))
            {
                return new GridHit(GridHitKind.Cell, box.Merge.First);
            }
        }

        return new GridHit(GridHitKind.Cell, cell);
    }

    /// <summary>The header at a place. Of a crowd of very thin ones only some have a box, and the one before a gap stands for it.</summary>
    private static CellBox? Find(GridRegion headers, float at, bool isColumn)
    {
        CellBox? before = null;
        foreach (var box in headers.Cells)
        {
            var (start, end) = Extent(box, isColumn);
            if (at < start)
            {
                return before;
            }

            if (at < end)
            {
                return box;
            }

            before = box;
        }

        return null;
    }

    /// <summary>The header with its end in view and next to a place, the last one of several.</summary>
    private static CellBox? EndingAt(GridFrame frame, float at, float distance, bool isColumn)
    {
        CellBox? found = null;
        foreach (var region in frame.Regions)
        {
            if (region.Kind != (isColumn ? RegionKind.ColumnHeaders : RegionKind.RowHeaders))
            {
                continue;
            }

            foreach (var box in region.Cells)
            {
                var end = Extent(box, isColumn).End;
                if (Math.Abs(end - at) <= distance && end <= Extent(region.Clip, isColumn).End)
                {
                    found = box;
                }
            }
        }

        return found;
    }

    private static bool Contains(SKRect clip, float at, bool isColumn) => Extent(clip, isColumn) is var (start, end) && at >= start && at < end;

    private static (float Start, float End) Extent(CellBox box, bool isColumn) => Extent(box.Bounds, isColumn);

    private static (float Start, float End) Extent(SKRect rect, bool isColumn) => isColumn ? (rect.Left, rect.Right) : (rect.Top, rect.Bottom);
}
