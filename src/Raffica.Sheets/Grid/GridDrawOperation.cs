using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

/// <summary>
/// The net around the painting of a frame on the render thread: a frame that cannot be painted leaves the empty paper and is counted, and the next one is
/// painted as usual. A lack of memory is not caught. The count is all that is kept of a failure, because an exception could hold text of the sheet.
/// </summary>
internal sealed class GridPaintGuard
{
    private static readonly GridPalette s_palette = GridPalette.Light;

    private int _failures;

    /// <summary>What paints; tests take one that fails.</summary>
    public Action<SKCanvas, GridFrame, float> Painter { get; set; } = new GridPainter(s_palette).Paint;

    /// <summary>How many paintings failed. Any thread may ask.</summary>
    public int Failures => Volatile.Read(ref _failures);

    /// <summary>Paints a frame on a canvas that counts in device pixels. False when it could not be painted.</summary>
    public bool Paint(SKCanvas canvas, GridFrame frame, float scale)
    {
        var count = canvas.Save();
        try
        {
            Painter(canvas, frame, scale);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Interlocked.Increment(ref _failures);
            canvas.RestoreToCount(count);
            using var paper = new SKPaint { Color = s_palette.Background };
            canvas.DrawRect(0, 0, MathF.Round(frame.Width * scale), MathF.Round(frame.Height * scale), paper);
            return false;
        }
        finally
        {
            canvas.RestoreToCount(count);
        }
    }
}

/// <summary>
/// One frame of a sheet for Avalonia's render thread. The frame holds everything that is painted, so the operation stays valid when the view already shows
/// another sheet or is gone.
/// </summary>
/// <param name="bounds">Where the frame stands in the view.</param>
/// <param name="drawn">Called on the render thread after the painting.</param>
/// <param name="failed">Called on the render thread when the frame could not be painted.</param>
/// <param name="timed">Called on the render thread with the start and the end of each painting (<see cref="Stopwatch.GetTimestamp"/>); null, as in every normal run: nothing is timed.</param>
internal sealed class GridDrawOperation(Rect bounds, GridFrame frame, GridPaintGuard guard, Action? drawn, Action? failed = null, Action<long, long>? timed = null) : ICustomDrawOperation
{
    public Rect Bounds => bounds;

    public bool HitTest(Point p) => bounds.Contains(p);

    // Two operations are never equal: the view asks for a frame only when it wants to be drawn.
    public bool Equals(ICustomDrawOperation? other) => false;

    public void Dispose()
    {
    }

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
        {
            return;
        }

        Raffica.Fonts.TmpTrace.Mark("paint begins");
        using (var lease = feature.Lease())
        {
            if (timed is null)
            {
                Paint(lease.SkCanvas);
            }
            else
            {
                PaintTimed(lease.SkCanvas, lease.GrContext is { } gpu ? () => gpu.Flush() : null);
            }
        }

        Raffica.Fonts.TmpTrace.Mark("paint done");
        drawn?.Invoke();
    }

    /// <summary>
    /// <see cref="Paint"/> with its time told. A canvas of a graphics card may only note what is drawn and work it off later, so the time ends behind
    /// <paramref name="flush"/>, which has that done now; null for a canvas that draws at once.
    /// </summary>
    internal void PaintTimed(SKCanvas canvas, Action? flush)
    {
        var from = Stopwatch.GetTimestamp();
        Paint(canvas);
        flush?.Invoke();
        timed?.Invoke(from, Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Paints the frame on a canvas that is scaled and moved for the display. The scale is taken out of the canvas and handed to the painter, and the corner
    /// is put on a whole pixel, so that the painter can put every line on one.
    /// </summary>
    internal void Paint(SKCanvas canvas)
    {
        var matrix = canvas.TotalMatrix;
        var scale = matrix.ScaleX;
        if (!(scale > 0) || !float.IsFinite(scale))
        {
            return;
        }

        var origin = matrix.MapPoint((float)bounds.X, (float)bounds.Y);
        var count = canvas.Save();
        try
        {
            canvas.SetMatrix(SKMatrix.CreateTranslation(
                MathF.Round(origin.X, MidpointRounding.AwayFromZero),
                MathF.Round(origin.Y, MidpointRounding.AwayFromZero)));
            if (!guard.Paint(canvas, frame, scale))
            {
                failed?.Invoke();
            }
        }
        finally
        {
            canvas.RestoreToCount(count);
        }
    }
}
