using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace Raffica.Sheets.Grid;

// The frame of what is in view, and its way to the render thread.
internal sealed partial class GridView
{
    // Far less than can be seen, far more than the numbers of a frame are off.
    private const double PixelShare = 1.0 / 64;

    private static readonly ImmutableSolidColorBrush s_paper = new((uint)GridPalette.Light.Background);

    // One builder for a capture and a zoom. It is made by the first frame that needs it.
    private FrameBuilder? _builder;

    // Whether the scene, the zoom or the selection changed since the last frame.
    private bool _isStale = true;

    // The part in view and the size of the pixels that the last frame was built for.
    private GridViewport _frameViewport;
    private double _frameScaling;
    private int _isDrawn;

    /// <summary>The frame that was drawn last; null after another sheet came until it is drawn. What is under the pointer is asked of it.</summary>
    internal GridFrame? LastFrame { get; private set; }

    internal int FrameBuilds { get; private set; }

    /// <summary>Counts the frames that could not be painted.</summary>
    internal GridPaintGuard PaintGuard { get; } = new();

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var view = new Rect(_view);

        // Also what makes every place of the control one that the pointer can hit.
        context.FillRectangle(Background ?? Brushes.Transparent, new Rect(Bounds.Size));
        if (Scene is null || view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        context.FillRectangle(s_paper, view);
        context.Custom(new GridDrawOperation(view, CurrentFrame(), PaintGuard, OnDrawn));
    }

    /// <summary>A frame was painted. The render thread says so, and it can do that when the dispatcher of the thread is already another one.</summary>
    internal void OnDrawn()
    {
        if (Interlocked.Exchange(ref _isDrawn, 1) == 0)
        {
            _dispatcher.Post(() => FirstFrameDrawn?.Invoke(), DispatcherPriority.Background);
        }
    }

    private GridFrame CurrentFrame()
    {
        var (scaling, most) = (Scaling, MostScroll());
        var viewport = Shown with { ScrollX = Whole(_shownX, most.X, scaling), ScrollY = Whole(_shownY, most.Y, scaling) };
        if (LastFrame is { } last && !_isStale && (viewport, scaling) == (_frameViewport, _frameScaling))
        {
            return last;
        }

        _builder ??= new FrameBuilder(Scene!.Sheet, Scene.Styles, _geometry!, _shaper, Scene.Rules);
        LastFrame = _builder.Build(viewport, _selection);
        (_isStale, _frameViewport, _frameScaling) = (false, viewport, scaling);
        FrameBuilds++;
        return LastFrame;
    }

    /// <summary>
    /// A scroll of whole device pixels: the lines of a sheet are rounded to pixels, and with a part of a pixel in the scroll they would move one after the
    /// other. At some zooms a line stands in the middle of a pixel, where the last digits of a number would decide each time, so a little is added that
    /// decides once. Both ends of the sheet stay as they are, so that the last row and column stand at the edge.
    /// </summary>
    private static double Whole(double scroll, double most, double scaling)
    {
        var pixels = Math.Round(scroll * scaling, MidpointRounding.AwayFromZero);
        return most - scroll < 0.5 / scaling ? most : pixels <= 0 ? 0 : Math.Min(most, (pixels + PixelShare) / scaling);
    }

    private double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling is { } scaling and > 0 ? scaling : 1;
}
