using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;

namespace GridSpike;

/// <summary>
/// The grid: a bare Avalonia control that draws itself. <see cref="Render"/> (the UI render pass) builds an immutable
/// <see cref="ViewportSnapshot"/> and hands it to a <see cref="GridDrawOperation"/>, which the render thread draws with SkiaSharp. Input
/// (wheel, keys, the scroll bars it draws itself) changes the <see cref="GridView"/> and invalidates. A sort or filter replaces the
/// view's row order (<see cref="SortFilter"/>), never the cells.
/// </summary>
public sealed class GridControl : Control
{
    readonly TextCache _cache;
    readonly GridRenderer _renderer;
    readonly DrawGate _gate = new();
    int _sequence, _draws;
    enum DragKind { None, Vertical, Horizontal }
    DragKind _drag;
    double _dragGrab;

    public GridView View { get; private set; }
    /// <summary>The sequence number of the last snapshot the render pass made.</summary>
    public int Sequence => _sequence;
    public int DrawCount => Volatile.Read(ref _draws);
    public ViewportSnapshot? LastSnapshot { get; private set; }
    /// <summary>The time of the last sort or filter permutation alone, in milliseconds.</summary>
    public double LastOrderMs { get; private set; }
    /// <summary>Raised on the UI thread after each render pass: (sequence, start, end) in stopwatch ticks.</summary>
    public event Action<int, long, long>? RenderPassDone;
    /// <summary>Raised on the render thread after each draw: (sequence, start, end) in stopwatch ticks.</summary>
    public event Action<int, long, long>? Drawn;
    /// <summary>Raised on the UI thread when a key or command changed the order (sort, filter, reset), with a short label.</summary>
    public event Action<string>? OrderChanged;

    public GridControl(GridView view)
    {
        View = view;
        _cache = new TextCache(TextCache.DefaultFaces());
        _renderer = new GridRenderer(_cache);
        Focusable = true;
        ClipToBounds = true;
    }

    public TextCache TextCache => _cache;

    /// <summary>A window without a theme has no template; this one shows the grid alone.</summary>
    public static void ApplyBareTemplate(Window window, Control content) =>
        window.Template = new FuncControlTemplate<Window>((_, _) => content);

    public RectD Body => ViewportSnapshot.BodyRect(View, Bounds.Width, Bounds.Height);

    public override void Render(DrawingContext context)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var snap = ViewportSnapshot.Build(View, Bounds.Width, Bounds.Height, ++_sequence);
        LastSnapshot = snap;
        context.Custom(new GridDrawOperation(new Rect(Bounds.Size), snap, _renderer, _gate, OnDrawn));
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        RenderPassDone?.Invoke(snap.Sequence, t0, t1);
    }

    void OnDrawn(int sequence, long start, long end)
    {
        Interlocked.Increment(ref _draws);
        Drawn?.Invoke(sequence, start, end);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _gate.Close(_cache.Dispose);
    }

    // ---- scrolling ------------------------------------------------------------------------------------------------------

    public void ScrollRows(int rows)
    {
        var b = Body;
        View.ScrollRows(rows, b.W, b.H);
        InvalidateVisual();
    }

    public void ScrollColumns(int cols)
    {
        var b = Body;
        int left = Math.Clamp(View.ColAxis.IndexAt(View.FrozenWidth + View.ScrollX) + cols, View.Sheet.FrozenCols, Math.Max(View.Sheet.FrozenCols, View.DisplayCols - 1));
        View.ScrollTo(View.ColAxis.Offset(left) - View.FrozenWidth, View.ScrollY, b.W, b.H);
        InvalidateVisual();
    }

    public void JumpEnd()
    {
        var b = Body;
        View.ScrollToEnd(b.W, b.H);
        InvalidateVisual();
    }

    public void JumpHome()
    {
        View.ScrollToHome();
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        bool horizontal = (e.KeyModifiers & KeyModifiers.Shift) != 0 || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y);
        double d = horizontal ? (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) : e.Delta.Y;
        int steps = -(int)Math.Round(d * 3, MidpointRounding.AwayFromZero);
        if (steps == 0) steps = d > 0 ? -1 : 1;
        if (horizontal) ScrollColumns(steps); else ScrollRows(steps);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        bool ctrl = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        var b = Body;
        int page = Math.Max(1, (int)(b.H / GridSheet.DefaultRowHeight) - 1);
        switch (e.Key)
        {
            case Key.End when ctrl: JumpEnd(); break;
            case Key.Home when ctrl: JumpHome(); break;
            case Key.PageDown: ScrollRows(page); break;
            case Key.PageUp: ScrollRows(-page); break;
            case Key.Down: ScrollRows(1); break;
            case Key.Up: ScrollRows(-1); break;
            case Key.Right: ScrollColumns(1); break;
            case Key.Left: ScrollColumns(-1); break;
            // the spike's commands for the look (README): sort by address or hit count, filter "10.0." on the address, reset
            case Key.S when ctrl && shift: Sort(5); break;
            case Key.N when ctrl && shift: Sort(12); break;
            case Key.C when ctrl && shift && SortCulture is not null: Sort(5, SortCulture); break;
            case Key.F when ctrl && shift: Filter(5, "10.0."); break;
            case Key.R when ctrl && shift: SetOrder(null, "source order"); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>The collation of Ctrl+Shift+C (a culture sort of F); null in the invariant build, where no culture exists.</summary>
    public System.Globalization.CompareInfo? SortCulture { get; set; }

    /// <summary>Sorts the data rows (ascending, stable) by a column of the current order: text ordinal ignoring case, or by a culture's collation.</summary>
    public void Sort(int col, System.Globalization.CompareInfo? culture = null)
    {
        var rows = View.Order ?? SortFilter.DataRows(View.Sheet);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var order = SortFilter.Sort(View.Sheet.Store, View.Sheet.Sheet, col, rows, culture: culture);
        LastOrderMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        SetOrder(order, "sorted by " + ViewportSnapshot.Letters(col) + (culture is null ? "" : " (" + culture.Name + ")"));
    }

    /// <summary>Keeps the rows of the current order whose shown text in <paramref name="col"/> contains <paramref name="needle"/>.</summary>
    public void Filter(int col, string needle)
    {
        var rows = View.Order ?? SortFilter.DataRows(View.Sheet);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var order = SortFilter.Filter(View.Sheet, col, rows, needle);
        LastOrderMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        SetOrder(order, "filtered on " + ViewportSnapshot.Letters(col));
    }

    public void SetOrder(int[]? order, string label)
    {
        View.SetOrder(order);
        InvalidateVisual();
        OrderChanged?.Invoke(label);
    }

    // ---- the scroll bars ------------------------------------------------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var (vTrack, vThumb, hTrack, hThumb) = ViewportSnapshot.ScrollBars(View, Bounds.Width, Bounds.Height);
        var b = Body;
        if (Inside(vThumb, p)) { _drag = DragKind.Vertical; _dragGrab = p.Y - vThumb.Y; e.Pointer.Capture(this); }
        else if (Inside(hThumb, p)) { _drag = DragKind.Horizontal; _dragGrab = p.X - hThumb.X; e.Pointer.Capture(this); }
        else if (Inside(vTrack, p)) ScrollRows((p.Y < vThumb.Y ? -1 : 1) * Math.Max(1, (int)(b.H / GridSheet.DefaultRowHeight) - 1));
        else if (Inside(hTrack, p)) ScrollColumns(p.X < hThumb.X ? -5 : 5);
        else return;
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == DragKind.None) return;
        DragTo(e.GetPosition(this));
        e.Handled = true;
    }

    /// <summary>The body position for a thumb dragged to <paramref name="p"/>: the thumb's travel maps linearly onto the scroll range.</summary>
    void DragTo(Point p)
    {
        var (vTrack, vThumb, hTrack, hThumb) = ViewportSnapshot.ScrollBars(View, Bounds.Width, Bounds.Height);
        var b = Body;
        if (_drag == DragKind.Vertical)
        {
            double travel = vTrack.H - vThumb.H;
            double f = travel <= 0 ? 0 : Math.Clamp((p.Y - _dragGrab - vTrack.Y) / travel, 0, 1);
            View.ScrollTo(View.ScrollX, f * View.MaxScrollY(b.H), b.W, b.H);
        }
        else
        {
            double travel = hTrack.W - hThumb.W;
            double f = travel <= 0 ? 0 : Math.Clamp((p.X - _dragGrab - hTrack.X) / travel, 0, 1);
            View.ScrollTo(f * View.MaxScrollX(b.W), View.ScrollY, b.W, b.H);
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == DragKind.None) return;
        _drag = DragKind.None;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = DragKind.None;
    }

    static bool Inside(RectD r, Point p) => !r.IsEmpty && p.X >= r.X && p.X < r.Right && p.Y >= r.Y && p.Y < r.Bottom;
}
