using System.Collections;
using System.Diagnostics;
using Avalonia;
using Raffica.Sheets.Grid;
using SkiaSharp;
using Xunit;
using static Raffica.SheetsApp.Tests.Grid.SheetKit;

namespace Raffica.SheetsApp.Tests.Grid;

public sealed class GridDrawOperationTests
{
    private const int Width = 400;
    private const int Height = 200;

    private static readonly SKColor s_around = new(0xFF123456);
    private static readonly GridPalette s_palette = GridPalette.Light;

    // Far from the cells that a test looks at.
    private static readonly GridSelection s_away = GridSelection.At(Cell("E8"));

    // On a graphics card the canvas only notes what is drawn, and the flush does the work.
    [Fact]
    public void WhatIsTimedEndsBehindTheFlush()
    {
        var steps = new List<string>();
        long flushed = 0;
        var guard = new GridPaintGuard { Painter = (_, _, _) => steps.Add("paint") };
        var frame = new SheetKit().Frame(new GridViewport(Width, Height, 0, 0), s_away);
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);

        var operation = new GridDrawOperation(new Rect(0, 0, Width, Height), frame, guard, null, null, (from, to) =>
        {
            steps.Add("timed");
            Assert.InRange(flushed, from, to);
        });
        operation.PaintTimed(canvas, () =>
        {
            steps.Add("flush");
            flushed = Stopwatch.GetTimestamp();
        });
        Assert.Equal(["paint", "flush", "timed"], steps);

        // Without a graphics card there is nothing to flush.
        operation = new GridDrawOperation(new Rect(0, 0, Width, Height), frame, guard, null, null, (_, _) => steps.Add("timed"));
        operation.PaintTimed(canvas, null);
        Assert.Equal(["paint", "timed"], steps.Skip(3));
    }

    [Theory]
    [InlineData(1f, 0f, 0f)]
    [InlineData(1.25f, 0.4f, 0.6f)]
    [InlineData(1.25f, 10.5f, 3.3f)]
    [InlineData(1.5f, 0.4f, 0.6f)]
    [InlineData(1.5f, 7.49f, 2.51f)]
    public void AnOperationAtScale125And150PutsLinesOnWholePixels(float scale, float dx, float dy)
    {
        var frame = new SheetKit().Frame(new GridViewport(Width, Height, 0, 0), s_away);
        var bounds = new Rect(3, 5, Width, Height);

        using var bitmap = Canvas(scale, dx, dy, new GridDrawOperation(bounds, frame, new GridPaintGuard(), null).Paint);

        // The corner of the view in whole pixels, and from there every line at the last pixel of its column or row.
        var (left, top) = (Whole((3 * scale) + dx), Whole((5 * scale) + dy));
        var y = top + (int)((Top + (Row / 2)) * scale);
        Assert.Equal(
            Enumerable.Range(1, 5).Select(c => left + Whole((Left + (c * Column)) * scale) - 1),
            Lines(left + (int)((Left + 1) * scale), left + (int)(Width * scale), x => bitmap.GetPixel(x, y)));
        var at = left + (int)((Left + (Column / 2)) * scale);
        Assert.Equal(
            Enumerable.Range(1, 9).Select(r => top + Whole((Top + (r * Row)) * scale) - 1),
            Lines(top + (int)((Top + 1) * scale), top + (int)(Height * scale), row => bitmap.GetPixel(at, row)));
        Assert.Equal(s_around, bitmap.GetPixel(left - 1, y));
        Assert.Equal(s_around, bitmap.GetPixel(at, top - 1));

        static int Whole(float place) => (int)MathF.Round(place, MidpointRounding.AwayFromZero);

        // Every pixel that is no line has the colour of the paper: no line is spread over two pixels.
        static List<int> Lines(int from, int to, Func<int, SKColor> pixel)
        {
            var lines = new List<int>();
            for (var i = from; i < to; i++)
            {
                if (pixel(i) != s_palette.Background)
                {
                    Assert.Equal(s_palette.GridLine, pixel(i));
                    lines.Add(i);
                }
            }

            return lines;
        }
    }

    [Fact]
    public void TheCanvasIsLeftAsItWas()
    {
        var frame = new SheetKit().Frame(new GridViewport(Width, Height, 0, 0), s_away);
        using var bitmap = new SKBitmap(600, 400);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale(1.25f);
        canvas.Translate(0.3f, 0.7f);
        var (matrix, count) = (canvas.TotalMatrix, canvas.SaveCount);
        var guard = new GridPaintGuard();
        var operation = new GridDrawOperation(new Rect(0, 0, Width, Height), frame, guard, null);

        operation.Paint(canvas);
        guard.Painter = Break;
        operation.Paint(canvas);

        Assert.Equal((matrix, count), (canvas.TotalMatrix, canvas.SaveCount));

        static void Break(SKCanvas canvas, GridFrame frame, float scale)
        {
            canvas.Save();
            canvas.Scale(3);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public void APaintThatThrowsLeavesTheBackground()
    {
        var frame = new SheetKit().Fill(20).Frame(new GridViewport(Width, Height, 0, 0), s_away);
        var broken = frame with { Regions = new Breaking(frame.Regions) };
        var guard = new GridPaintGuard();

        using var bitmap = Canvas(1.25f, 0, 0, new GridDrawOperation(new Rect(0, 0, Width, Height), broken, guard, null).Paint);

        Assert.Equal(1, guard.Failures);
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                Assert.Equal(x < Width * 1.25 && y < Height * 1.25 ? s_palette.Background : s_around, bitmap.GetPixel(x, y));
            }
        }

        // The next frame is drawn.
        using var next = Canvas(1.25f, 0, 0, new GridDrawOperation(new Rect(0, 0, Width, Height), frame, guard, null).Paint);
        Assert.Equal(1, guard.Failures);
        Assert.Equal(s_palette.HeaderBackground, next.GetPixel(4, 4));
    }

    // Too little memory is no fault of a frame, and painting again would hide it.
    [Fact]
    public void ALackOfMemoryIsNotSwallowed()
    {
        var guard = new GridPaintGuard { Painter = (_, _, _) => throw new InsufficientMemoryException() };
        var frame = new SheetKit().Frame(new GridViewport(Width, Height, 0, 0));
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        Assert.Throws<InsufficientMemoryException>(() => new GridDrawOperation(new Rect(0, 0, Width, Height), frame, guard, null).Paint(canvas));
        Assert.Equal(0, guard.Failures);
    }

    /// <summary>What a drawing leaves on a canvas that is scaled and moved as the renderer does it.</summary>
    private static SKBitmap Canvas(float scale, float dx, float dy, Action<SKCanvas> draw)
    {
        var bitmap = new SKBitmap((int)((Width + 40) * scale), (int)((Height + 40) * scale));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(s_around);
        canvas.SetMatrix(new SKMatrix(scale, 0, dx, 0, scale, dy, 0, 0, 1));
        draw(canvas);
        return bitmap;
    }

    /// <summary>The regions of a frame, of which the third cannot be read: the painting ends when something is drawn already.</summary>
    private sealed class Breaking(IReadOnlyList<GridRegion> regions) : IReadOnlyList<GridRegion>
    {
        public int Count => regions.Count;

        public GridRegion this[int index] => index < 2 ? regions[index] : throw new InvalidOperationException();

        public IEnumerator<GridRegion> GetEnumerator()
        {
            for (var i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
