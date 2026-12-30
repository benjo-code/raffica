using SkiaSharp;

namespace Raffica.Sheets.Grid;

public sealed partial class GridPainter
{
    // The texts of the cells and headers. Their blobs are shaped in device independent pixels, so the canvas scales while they are drawn.
    private sealed partial class Painting
    {
        /// <summary>How much of its colour a value has that is too small to be read.</summary>
        private const byte TinyText = 0x70;

        /// <summary>The same for a value that waits on a colour of the cell, where the gray of the palette may not be seen.</summary>
        private const byte WaitingText = 0x99;

        private void PaintTexts(GridRegion region, SKRectI clip, SKColor? headerColor)
        {
            var count = canvas.Save();
            canvas.Scale(scale);
            var hasTinyText = false;
            foreach (var box in region.Cells)
            {
                hasTinyText |= box.HasTinyText;
                if (box.Shaped is { } shaped)
                {
                    _smooth.Color = headerColor ?? TextColor(box);
                    PaintText(box, shaped);
                }
            }

            canvas.RestoreToCount(count);
            if (hasTinyText)
            {
                foreach (var box in region.Cells)
                {
                    if (box.HasTinyText)
                    {
                        PaintTinyText(box, clip);
                    }
                }
            }
        }

        private SKColor TextColor(CellBox box) =>
            box.Mark != BoxMark.Waits ? new SKColor(box.Look.Font.Color)
            : box.Look.Fill is null ? palette.Waiting
            : new SKColor(box.Look.Font.Color).WithAlpha(WaitingText);

        private void PaintText(CellBox box, ShapedText shaped)
        {
            // Setting a clip costs more than drawing a short text, and most texts stay inside.
            var clip = box.TextClip;
            var isClipped = ReachesOut(shaped, box.TextOrigin, clip, box.Look.Font.Italic);
            foreach (var line in box.MoreLines)
            {
                isClipped = isClipped || ReachesOut(line.Shaped, line.Origin, clip, box.Look.Font.Italic);
            }

            var count = isClipped ? canvas.Save() : 0;
            if (isClipped)
            {
                canvas.ClipRect(clip, SKClipOperation.Intersect, false);
            }

            PaintLine(shaped, box.TextOrigin, box.Look.Font);
            foreach (var line in box.MoreLines)
            {
                PaintLine(line.Shaped, line.Origin, box.Look.Font);
            }

            if (isClipped)
            {
                canvas.RestoreToCount(count);
            }
        }

        private static bool ReachesOut(ShapedText shaped, SKPoint origin, SKRect clip, bool isItalic)
        {
            var slant = isItalic ? (shaped.Ascent + shaped.Descent) * Slant : 0;
            return !(origin.X - slant >= clip.Left && origin.X + shaped.Width + slant <= clip.Right
                && origin.Y - shaped.Ascent >= clip.Top && origin.Y + shaped.Descent <= clip.Bottom);
        }

        private void PaintLine(ShapedText shaped, SKPoint origin, FontSpec font)
        {
            // On a whole pixel, or the same letters would look different from row to row.
            var y = (float)(Math.Round(origin.Y * (double)scale, MidpointRounding.AwayFromZero) / scale);
            for (var i = 0; i < shaped.Runs.Count; i++)
            {
                var (blob, x) = shaped.Runs[i];
                canvas.DrawText(blob, origin.X + x, y, _smooth);
            }

            if (font.Underline || font.Strike)
            {
                _solid.Color = _smooth.Color;
                var thickness = Math.Max(1, MathF.Round((shaped.Ascent + shaped.Descent) * scale / 18)) / scale;
                if (font.Underline)
                {
                    canvas.DrawRect(origin.X, y + thickness, shaped.Width, thickness, _solid);
                }

                if (font.Strike)
                {
                    canvas.DrawRect(origin.X, y - (MathF.Round(shaped.Ascent * scale * 0.32f) / scale), shaped.Width, thickness, _solid);
                }
            }
        }

        /// <summary>A stroke in the place of a value that was not worked out, so that the cell does not look empty.</summary>
        private void PaintTinyText(CellBox box, SKRectI clip)
        {
            var cell = Place(box.Bounds, clip);
            var (width, height) = (cell.Width - 1, cell.Height - 1);
            var (inset, thickness) = (width / 6, Math.Max(1, height / 2));
            var top = cell.Top + Math.Max(0, (height - thickness) / 2);
            Rect(new SKRectI(cell.Left + inset, top, cell.Left + Math.Max(1, width - inset), top + thickness), new SKColor(box.Look.Font.Color).WithAlpha(TinyText));
        }
    }
}
