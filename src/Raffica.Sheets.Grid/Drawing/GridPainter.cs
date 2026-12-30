using Raffica.Sheets.Model;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>
/// Draws a <see cref="GridFrame"/> and reads nothing else, so any thread may call it while the next frame is built. It holds no native object between calls.
/// </summary>
public sealed partial class GridPainter
{
    private const float MaxScale = 64;

    private readonly GridPalette _palette;

    public GridPainter(GridPalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        _palette = palette;
    }

    /// <summary>
    /// Draws the frame with its corner at the origin. The canvas counts in device pixels, without a transform of its own that scales: every line stands on
    /// whole pixels because each place is rounded here after it was multiplied by <paramref name="scale"/>.
    /// </summary>
    public void Paint(SKCanvas canvas, GridFrame frame, float scale)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(frame);
        using var painting = new Painting(canvas, _palette, frame, float.IsFinite(scale) && scale > 0 ? Math.Min(scale, MaxScale) : 1);
        var count = canvas.Save();
        try
        {
            painting.Run();
        }
        finally
        {
            canvas.RestoreToCount(count);
        }
    }

    /// <summary>One call of <see cref="Paint"/>, with the native objects that it needs.</summary>
    private sealed partial class Painting(SKCanvas canvas, GridPalette palette, GridFrame frame, float scale) : IDisposable
    {
        // What lies further outside a region is cut there: numbers in the millions have no whole pixels any more.
        private const int Beyond = 1024;

        // Lines closer than this on average would make the sheet gray.
        private const double ClosestLines = 4;

        // The two sides of the mark in the corner of a cell, the same at every zoom: it has to be seen at a small one too.
        private const int Corner = 6;

        // The part of the text size that slanted letters may reach out of their line.
        private const float Slant = 0.35f;

        private readonly SKPaint _solid = new() { IsAntialias = false };
        private readonly SKPaint _smooth = new() { IsAntialias = true };

        // The rectangle that grows while cells side by side have the same colour.
        private SKRectI _run;
        private uint _runColor;

        public void Dispose()
        {
            _solid.Dispose();
            _smooth.Dispose();
            _dashed?.Dispose();
            foreach (var shader in _dashes.Values)
            {
                shader.Dispose();
            }
        }

        public void Run()
        {
            var view = new SKRectI(0, 0, Pixel(frame.Width, 0, int.MaxValue / 2), Pixel(frame.Height, 0, int.MaxValue / 2));
            canvas.ClipRect(view, SKClipOperation.Intersect, false);
            Rect(view, palette.Background);

            var cells = SKRectI.Empty;
            foreach (var region in frame.Regions)
            {
                if (!IsHeader(region.Kind))
                {
                    var clip = Place(region.Clip, view);
                    cells = cells.IsEmpty ? clip : SKRectI.Union(cells, clip);
                    var count = Clip(clip);
                    PaintCells(region, clip);
                    canvas.RestoreToCount(count);
                }
            }

            if (!cells.IsEmpty)
            {
                var count = Clip(cells);
                PaintSelection(cells);
                PaintDividers(cells);
                canvas.RestoreToCount(count);
            }

            foreach (var region in frame.Regions)
            {
                if (IsHeader(region.Kind))
                {
                    var clip = Place(region.Clip, view);
                    var count = Clip(clip);
                    PaintHeaders(region, clip);
                    canvas.RestoreToCount(count);
                }
            }
        }

        private static bool IsHeader(RegionKind kind) => kind is RegionKind.ColumnHeaders or RegionKind.RowHeaders or RegionKind.HeaderCorner;

        private void PaintCells(GridRegion region, SKRectI clip)
        {
            var (hasLoading, hasBorders, hasDecorations, hasMarks) = (false, false, false, false);
            foreach (var box in region.Cells)
            {
                hasBorders |= box.Look.Borders != default;
                hasDecorations |= box.Decoration is not null;
                hasMarks |= box.Mark == BoxMark.Wrong;
                if (box.IsLoading)
                {
                    hasLoading = true;
                    AddToRun(Place(box.Bounds, clip), (uint)palette.Loading);
                }
            }

            if (hasLoading)
            {
                FlushRun();
            }

            PaintGridLines(region, clip);
            PaintCoveredLines(region, clip);
            foreach (var box in region.Cells)
            {
                PaintFill(box, clip);
            }

            FlushRun();
            if (hasDecorations)
            {
                foreach (var box in region.Cells)
                {
                    PaintBar(box, clip);
                }
            }

            if (hasBorders)
            {
                _origin = region.Origin;
                foreach (var box in region.Cells)
                {
                    AddBorders(box, clip);
                }

                FlushBorders(clip);
            }

            PaintTexts(region, clip, null);
            if (hasDecorations)
            {
                foreach (var box in region.Cells)
                {
                    PaintIcon(box, clip);
                }
            }

            if (hasMarks)
            {
                foreach (var box in region.Cells)
                {
                    PaintMark(box, clip);
                }
            }
        }

        /// <summary>The upper left corner, on a slightly larger one of paper: so it is seen on every colour of the cell.</summary>
        private void PaintMark(CellBox box, SKRectI clip)
        {
            if (box.Mark != BoxMark.Wrong)
            {
                return;
            }

            var cell = Place(box.Bounds, clip);
            var side = Math.Min(Thick(Corner), Math.Min(cell.Width, cell.Height) - 1);
            if (side > 0)
            {
                PaintCorner(cell.Left, cell.Top, side + Thick(1), palette.Background);
                PaintCorner(cell.Left, cell.Top, side, palette.Mark);
            }
        }

        private void PaintCorner(int left, int top, int side, SKColor color)
        {
            using var path = new SKPath();
            path.AddPoly([new SKPoint(left, top), new SKPoint(left + side, top), new SKPoint(left, top + side)]);
            _smooth.Color = color;
            canvas.DrawPath(path, _smooth);
        }

        /// <summary>The lines are the last pixel of a column and of a row, as far as the sheet reaches.</summary>
        private void PaintGridLines(GridRegion region, SKRectI clip)
        {
            var (right, bottom) = (clip.Right, clip.Bottom);
            foreach (var header in frame.Regions)
            {
                if (header.Kind == RegionKind.ColumnHeaders && header.Clip.Left == region.Clip.Left && header.Cells.Count > 0)
                {
                    right = Math.Min(right, Pixel(header.Cells[^1].Bounds.Right, clip.Left, clip.Right));
                }
                else if (header.Kind == RegionKind.RowHeaders && header.Clip.Top == region.Clip.Top && header.Cells.Count > 0)
                {
                    bottom = Math.Min(bottom, Pixel(header.Cells[^1].Bounds.Bottom, clip.Top, clip.Bottom));
                }
            }

            PaintLines(region, new SKRectI(clip.Left, clip.Top, right, bottom));
        }

        private void PaintLines(GridRegion region, SKRectI area)
        {
            _solid.Color = palette.GridLine;
            if (!AreClose(region.ColumnLines))
            {
                foreach (var line in region.ColumnLines)
                {
                    var x = Pixel(line, area.Left, area.Right + 1) - 1;
                    canvas.DrawRect(x, area.Top, 1, area.Height, _solid);
                }
            }

            if (!AreClose(region.RowLines))
            {
                foreach (var line in region.RowLines)
                {
                    var y = Pixel(line, area.Top, area.Bottom + 1) - 1;
                    canvas.DrawRect(area.Left, y, area.Width, 1, _solid);
                }
            }
        }

        private bool AreClose(IReadOnlyList<float> lines) =>
            lines.Count > 1 && ((double)lines[^1] - lines[0]) * scale / (lines.Count - 1) < ClosestLines;

        /// <summary>Takes the grid lines away inside a merge and where a text runs over empty cells, whose fills are drawn afterwards.</summary>
        private void PaintCoveredLines(GridRegion region, SKRectI clip)
        {
            if (region.ColumnLines.Count == 0 && region.RowLines.Count == 0)
            {
                return;
            }

            foreach (var box in region.Cells)
            {
                var isMerge = box.Merge.First != box.Merge.Last;
                if (isMerge || (box.Shaped is not null && box.TextClip.Width > box.Bounds.Width))
                {
                    var covered = Place(isMerge ? box.Bounds : box.TextClip, clip);
                    Rect(new SKRectI(covered.Left, covered.Top, covered.Right - 1, covered.Bottom - 1), box.IsLoading ? palette.Loading : palette.Background);
                }
            }
        }

        private void PaintFill(CellBox box, SKRectI clip)
        {
            if (box.Look.Fill is { } color)
            {
                // Also over the lines on the left and at the top, which belong to the cells before.
                var cell = Place(box.Bounds, clip);
                AddToRun(new SKRectI(cell.Left - 1, cell.Top - 1, cell.Right, cell.Bottom), color);
            }
        }

        private void PaintBar(CellBox box, SKRectI clip)
        {
            if (box.Decoration is { BarFrom: { } from, BarTo: { } to } decoration && from < to)
            {
                // One pixel stays free on each side, so that the bars of two rows do not touch.
                var cell = Place(box.Bounds, clip);
                var (left, right) = ((box.Bounds.Left * (double)scale) + 1, (box.Bounds.Right * (double)scale) - 2);
                var width = Math.Max(0, right - left);
                var bar = new SKRectI(
                    Whole(left + (Math.Clamp(from, 0, 1) * width), cell.Left, cell.Right),
                    cell.Top + 1,
                    Whole(left + (Math.Clamp(to, 0, 1) * width), cell.Left, cell.Right),
                    Math.Max(cell.Top + 2, cell.Bottom - 2));
                Rect(bar, new SKColor(decoration.Color));
            }
        }

        private void PaintIcon(CellBox box, SKRectI clip)
        {
            if (box.Decoration is not { Icon: { } icon } decoration || IconShapes.Of(icon) is not { } shape)
            {
                return;
            }

            var place = Place(box.IconBounds, clip);
            if (place.Width <= 0 || place.Height <= 0 || !place.IntersectsWith(clip))
            {
                return;
            }

            _smooth.Color = new SKColor(decoration.IconColor);
            var count = canvas.Save();
            canvas.Translate(place.Left, place.Top);
            canvas.Scale(place.Width, place.Height);
            canvas.DrawPath(shape, _smooth);
            canvas.RestoreToCount(count);
        }

        private void PaintSelection(SKRectI cells)
        {
            var active = Place(frame.ActiveRect, cells);
            active = active.Width > 0 && active.Height > 0 ? new SKRectI(active.Left, active.Top, active.Right - 1, active.Bottom - 1) : SKRectI.Empty;
            var count = canvas.Save();
            if (!active.IsEmpty)
            {
                canvas.ClipRect(active, SKClipOperation.Difference, false);
            }

            _solid.Color = palette.SelectionFill;
            foreach (var range in frame.SelectionRects)
            {
                canvas.DrawRect(Place(range, cells), _solid);
            }

            canvas.RestoreToCount(count);

            // One range has the strong frame. Of several each has a thin one and the active cell the strong one.
            _solid.Color = palette.Selection;
            var isSingle = frame.SelectionRects.Count == 1;
            foreach (var range in frame.SelectionRects)
            {
                PaintFrame(range, cells, isSingle ? Thick(2) : Thick(1));
            }

            if (!isSingle && !active.IsEmpty)
            {
                PaintFrame(frame.ActiveRect, cells, Thick(2));
            }
        }

        private void PaintFrame(SKRect bounds, SKRectI cells, int thickness)
        {
            var place = Place(bounds, cells);
            var (left, top) = (LineStart(place.Left, thickness, cells.Left), LineStart(place.Top, thickness, cells.Top));
            var (right, bottom) = (LineStart(place.Right, thickness, cells.Left), LineStart(place.Bottom, thickness, cells.Top));
            canvas.DrawRect(left, top, right - left, thickness, _solid);
            canvas.DrawRect(left, bottom, right - left + thickness, thickness, _solid);
            canvas.DrawRect(left, top, thickness, bottom - top, _solid);
            canvas.DrawRect(right, top, thickness, bottom - top, _solid);
        }

        private void PaintDividers(SKRectI cells)
        {
            var (x, y) = (0, 0);
            foreach (var region in frame.Regions)
            {
                x = region.Kind is RegionKind.FrozenColumns or RegionKind.Corner ? Pixel(region.Clip.Right, 0, cells.Right) : x;
                y = region.Kind is RegionKind.FrozenRows or RegionKind.Corner ? Pixel(region.Clip.Bottom, 0, cells.Bottom) : y;
            }

            if (x > cells.Left)
            {
                Rect(new SKRectI(x - 1, cells.Top, x, cells.Bottom), palette.FrozenLine);
            }

            if (y > cells.Top)
            {
                Rect(new SKRectI(cells.Left, y - 1, cells.Right, y), palette.FrozenLine);
            }
        }

        private void PaintHeaders(GridRegion region, SKRectI clip)
        {
            Rect(clip, palette.HeaderBackground);
            var isColumns = region.Kind == RegionKind.ColumnHeaders;
            foreach (var box in region.Cells)
            {
                if (IsSelected(box.Cell, isColumns))
                {
                    Rect(Place(box.Bounds, clip), palette.HeaderSelected);
                }
            }

            PaintLines(region, clip);

            // The edge to the cells, with a mark at those that are selected.
            var edge = isColumns ? new SKRectI(clip.Left, clip.Bottom - 1, clip.Right, clip.Bottom) : new SKRectI(clip.Right - 1, clip.Top, clip.Right, clip.Bottom);
            Rect(edge, palette.GridLine);
            if (region.Kind == RegionKind.HeaderCorner)
            {
                Rect(new SKRectI(clip.Left, clip.Bottom - 1, clip.Right, clip.Bottom), palette.GridLine);
                return;
            }

            foreach (var box in region.Cells)
            {
                if (IsSelected(box.Cell, isColumns))
                {
                    var place = Place(box.Bounds, clip);
                    Rect(
                        isColumns
                            ? new SKRectI(place.Left - 1, clip.Bottom - Thick(2), place.Right, clip.Bottom)
                            : new SKRectI(clip.Right - Thick(2), place.Top - 1, clip.Right, place.Bottom),
                        palette.Selection);
                }
            }

            PaintTexts(region, clip, palette.HeaderText);
        }

        private bool IsSelected(CellRef header, bool isColumn)
        {
            var line = isColumn ? header.Col : header.Row;
            foreach (var span in isColumn ? frame.SelectedColumns : frame.SelectedRows)
            {
                if (line <= span.Last)
                {
                    return line >= span.First;
                }
            }

            return false;
        }

        /// <summary>Draws only inside the area until the canvas is restored to the count that is returned.</summary>
        private int Clip(SKRectI area)
        {
            var count = canvas.Save();
            canvas.ClipRect(area, SKClipOperation.Intersect, false);
            return count;
        }

        private void Rect(SKRectI area, SKColor color)
        {
            if (area.Width > 0 && area.Height > 0)
            {
                _solid.Color = color;
                canvas.DrawRect(area, _solid);
            }
        }

        private void AddToRun(SKRectI area, uint color)
        {
            if (color == _runColor && area.Top == _run.Top && area.Bottom == _run.Bottom && area.Left <= _run.Right && area.Left >= _run.Left)
            {
                _run.Right = Math.Max(_run.Right, area.Right);
                return;
            }

            FlushRun();
            (_run, _runColor) = (area, color);
        }

        private void FlushRun()
        {
            Rect(_run, new SKColor(_runColor));
            _run = SKRectI.Empty;
        }

        /// <summary>A place in whole device pixels, cut some way outside of <paramref name="area"/>.</summary>
        private SKRectI Place(SKRect bounds, SKRectI area) => new(
            Pixel(bounds.Left, area.Left - Beyond, area.Right + Beyond),
            Pixel(bounds.Top, area.Top - Beyond, area.Bottom + Beyond),
            Pixel(bounds.Right, area.Left - Beyond, area.Right + Beyond),
            Pixel(bounds.Bottom, area.Top - Beyond, area.Bottom + Beyond));

        private int Pixel(float place, int least, int most) => Whole(place * (double)scale, least, most);

        private static int Whole(double place, int least, int most) =>
            double.IsNaN(place) ? least : (int)Math.Clamp(Math.Round(place, MidpointRounding.AwayFromZero), least, Math.Max(least, most));

        /// <summary>The pixels of a line that is this thick at a scale of 1. It grows in whole steps, so that a thin one stays one pixel up to 200 %.</summary>
        private int Thick(int pixels) => pixels == 1 ? Math.Max(1, (int)scale) : Math.Max(pixels, (int)MathF.Round(pixels * scale, MidpointRounding.AwayFromZero));

        /// <summary>
        /// The first pixel of a line on the edge of a cell: it lies around the pixel of the grid line, which is the last one before the edge. At the start
        /// of the cells, where that pixel belongs to the headers, it lies inside.
        /// </summary>
        private static int LineStart(int edge, int thickness, int start) => edge == start ? edge : edge - 1 - ((thickness - 1) / 2);
    }
}
