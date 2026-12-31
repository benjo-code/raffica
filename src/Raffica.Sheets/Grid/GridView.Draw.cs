using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Grid;

/// <summary>What a frame cost: the time to build it on the UI thread, none when it was built before, and the time to paint it on the render thread.</summary>
internal readonly record struct FrameCost(double BuildMs, double PaintMs)
{
    /// <summary>The frames are counted from 1 as they are drawn (<see cref="GridView.MeasuredFrames"/>). One that is painted again keeps its number.</summary>
    public int Number { get; init; }

    /// <summary>The end of the painting, as <see cref="Stopwatch.GetTimestamp"/> gives it.</summary>
    public long PaintedAt { get; init; }

    /// <summary>The number of the workbook that the frame shows (<see cref="SheetScene.State"/>).</summary>
    public long State { get; init; }
}

// The frame of what is in view, and its way to the render thread.
internal sealed partial class GridView
{
    // Far less than can be seen, far more than the numbers of a frame are off.
    private const double PixelShare = 1.0 / 64;

    private static readonly ImmutableSolidColorBrush s_paper = new((uint)GridPalette.Light.Background);

    // One builder for a capture and a zoom. It is made by the first frame that needs it.
    private FrameBuilder? _builder;

    // Whether the scene or the zoom changed since the last frame.
    private bool _isStale = true;

    // Whether the selection did. The cells of that frame are still where they are.
    private bool _isSelectionStale;

    // The part in view and the size of the pixels that the last frame was built for.
    private GridViewport _frameViewport;
    private double _frameScaling;
    private int _isDrawn;
    private int _areCellsDrawn;
    private bool _showsWaiting;

    // What the frames cost that were built since the last one was drawn. Only while somebody measures.
    private double _buildMs;

    // What became of the sheet since it is shown; another one gets another of these.
    private Losses _losses = new();

    /// <summary>The frame that was drawn last; null after another sheet came until it is drawn. What is under the pointer is asked of it.</summary>
    internal GridFrame? LastFrame { get; private set; }

    internal int FrameBuilds { get; private set; }

    /// <summary>Set by a measurement alone: told on the UI thread what a frame cost once it was painted. While it is null nothing is timed.</summary>
    internal Action<FrameCost>? FrameMeasured { get; set; }

    /// <summary>
    /// How many frames were drawn while <see cref="FrameMeasured"/> was there. The word of one that was drawn earlier can still be on its way: what is done now is seen in the
    /// first with a higher number.
    /// </summary>
    internal int MeasuredFrames { get; private set; }

    /// <summary>
    /// Told with each new frame which cells of the sheet are in view, without the frozen ones, and maybe one more at an edge. This is a render pass: whoever is told must not
    /// touch the view.
    /// </summary>
    internal Action<CellRange>? InView { get; set; }

    /// <summary>Counts the frames that could not be painted.</summary>
    internal GridPaintGuard PaintGuard { get; } = new();

    /// <summary>
    /// When the painting ended that <see cref="FirstCellsDrawn"/> tells of, as <see cref="Stopwatch.GetTimestamp"/> gives it; 0 before. That event comes later, when the UI
    /// thread has time for it.
    /// </summary>
    internal long CellsDrawnAt { get; private set; }

    /// <summary>Whether the cells whose values are still to be calculated are quiet. They are nearly always there a moment later, and all of them would flicker with each edit.</summary>
    public bool ShowsWaiting
    {
        get => _showsWaiting;
        set
        {
            if (_showsWaiting != value)
            {
                _showsWaiting = value;
                if (Scene?.Facts.IsAllCurrent == false)
                {
                    _isStale = true;
                    InvalidateVisual();
                }
            }
        }
    }

    /// <summary>Whether a frame of the sheet could not be painted since the sheet is shown.</summary>
    public bool IsDrawnInPart => _losses.HasFailed;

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
        var (losses, frame) = (_losses, CurrentFrame());
        var painted = frame;
        context.Custom(new GridDrawOperation(
            view,
            frame,
            PaintGuard,
            () => OnDrawn(painted),
            () =>
            {
                painted = null;
                OnPaintFailed(losses);
            },
            FrameMeasured is null ? null : TimeFrame()));
        DrawDashed(context, Copied);
        DrawDashed(context, Chosen);
        DrawHandles(context);
    }

    /// <summary>What the render thread calls with the start and the end of the painting of this frame.</summary>
    private Action<long, long> TimeFrame()
    {
        var (number, buildMs, state) = (++MeasuredFrames, _buildMs, Scene!.State);
        _buildMs = 0;
        return (from, to) => _dispatcher.Post(
            () => FrameMeasured?.Invoke(new FrameCost(buildMs, Stopwatch.GetElapsedTime(from, to).TotalMilliseconds) { Number = number, PaintedAt = to, State = state }));
    }

    // On the render thread, as OnDrawn is.
    private void OnPaintFailed(Losses losses)
    {
        if (losses.Fail())
        {
            _dispatcher.Post(() => NotAllShown?.Invoke(), DispatcherPriority.Background);
        }
    }

    /// <summary>A frame was painted. The render thread says so, and it can do that when the dispatcher of the thread is already another one.</summary>
    /// <param name="painted">The frame, null when it could not be painted.</param>
    internal void OnDrawn(GridFrame? painted)
    {
        if (Interlocked.Exchange(ref _isDrawn, 1) == 0)
        {
            _dispatcher.Post(() => FirstFrameDrawn?.Invoke(), DispatcherPriority.Background);
        }

        if (Volatile.Read(ref _areCellsDrawn) == 0 && painted is not null)
        {
            var now = Stopwatch.GetTimestamp();
            if (HasCells(painted) && Interlocked.Exchange(ref _areCellsDrawn, 1) == 0)
            {
                // Written before the event is posted, and never again.
                CellsDrawnAt = now;
                _dispatcher.Post(() => FirstCellsDrawn?.Invoke(), DispatcherPriority.Background);
            }
        }
    }

    private static bool HasCells(GridFrame frame) => frame.Regions.Any(r =>
        r.Kind is RegionKind.Body or RegionKind.FrozenRows or RegionKind.FrozenColumns or RegionKind.Corner && r.Cells.Any(c => !c.IsLoading));

    private GridFrame CurrentFrame()
    {
        var (viewport, scaling) = WantedFrame();
        var isInPlace = LastFrame is not null && _plain is not null && !_isSelectionStale && IsInPlace(viewport, scaling);
        if (isInPlace && !_arePendingStale)
        {
            return LastFrame!;
        }

        var from = FrameMeasured is null ? 0 : Stopwatch.GetTimestamp();
        if (!isInPlace)
        {
            _builder ??= new FrameBuilder(Scene!.Sheet, Scene.Styles, _geometry!, _shaper, Scene.Rules);
            _plain = _builder.Build(viewport, _selection, Scene!.Facts.Answers, Scene.Facts.IsAllCurrent ? null : MarkOf);
        }

        LastFrame = WithPending(_plain!);
        _buildMs = from == 0 ? 0 : _buildMs + Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        if (isInPlace)
        {
            return LastFrame;
        }

        (_isStale, _isSelectionStale, _frameViewport, _frameScaling) = (false, false, viewport, scaling);
        FrameBuilds++;
        InView?.Invoke(CellsIn(viewport));
        if (Scene!.SkippedRules is var skipped && skipped != _losses.SkippedRules)
        {
            // Rules are also left out where too many meet. This is a render pass, so nobody may hear of it yet.
            _losses.SkippedRules = skipped;
            _dispatcher.Post(() => NotAllShown?.Invoke(), DispatcherPriority.Background);
        }

        return LastFrame;
    }

    // While the worker is at something long it says nothing of the cells that are scrolled to or of another sheet. As long as anything waits any value there can be one that
    // does, and is drawn as such: a snapshot does not say which cells an array fills, so that goes for all of them.
    private BoxMark MarkOf(CellRef cell) =>
        KnownMarkOf(cell) is not BoxMark.None and var mark ? mark
        : ShowsWaiting && !Scene!.Facts.Tells(cell, (Scene.Sheet.FrozenFrom, Scene.Sheet.FrozenTo)) && Scene.Sheet.Cells.KindOf(cell.Row, cell.Col) != CellKind.Empty ? BoxMark.Waits
        : BoxMark.None;

    private BoxMark KnownMarkOf(CellRef cell) =>
        !Scene!.Facts.Marks.TryGetValue(cell, out var mark) ? BoxMark.None
        : mark != CellMark.Waiting ? BoxMark.Wrong
        : ShowsWaiting ? BoxMark.Waits
        : BoxMark.None;

    private CellRange CellsIn(in GridViewport viewport)
    {
        var (sheet, rows, columns) = (Scene!.Sheet, _geometry!.Rows, _geometry.Columns);
        var (top, bottom) = Lines(rows, sheet.FrozenFrom.Row, sheet.FrozenTo.Row, viewport.ScrollY, viewport.Height);
        var (left, right) = Lines(columns, sheet.FrozenFrom.Col, sheet.FrozenTo.Col, viewport.ScrollX, viewport.Width);
        return new CellRange(new CellRef(top, left), new CellRef(bottom, right));

        static (int First, int Last) Lines(AxisIndex axis, int frozenFrom, int frozenTo, double scroll, double room)
        {
            var behind = axis.Offset(Math.Min(frozenTo, axis.Count));
            var first = Math.Max(0, axis.IndexAt(behind + scroll));
            var end = axis.Offset(Math.Min(frozenFrom, axis.Count)) + scroll + room;
            return (first, Math.Max(first, axis.IndexAt(end)));
        }
    }

    /// <summary>The frame that says what is where now, also before it is drawn; null while there is nothing to see.</summary>
    private GridFrame? HitFrame()
    {
        if (Scene is null || _view.Width <= 0 || _view.Height <= 0)
        {
            return null;
        }

        var (viewport, scaling) = WantedFrame();
        return LastFrame is { } last && IsInPlace(viewport, scaling) ? last : CurrentFrame();
    }

    private (GridViewport Viewport, double Scaling) WantedFrame()
    {
        var (scaling, most) = (Scaling, MostScroll());
        return (Shown with { ScrollX = Whole(_shownX, most.X, scaling), ScrollY = Whole(_shownY, most.Y, scaling) }, scaling);
    }

    private bool IsInPlace(in GridViewport viewport, double scaling) => !_isStale && (viewport, scaling) == (_frameViewport, _frameScaling);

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

    private sealed class Losses
    {
        private int _hasFailed;

        public bool HasFailed => Volatile.Read(ref _hasFailed) != 0;

        /// <summary>Of the last frame. Belongs to the UI thread.</summary>
        public int SkippedRules { get; set; }

        /// <summary>False when it had failed before. Any thread.</summary>
        public bool Fail() => Interlocked.Exchange(ref _hasFailed, 1) == 0;
    }
}
