using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

// Scroll, zoom, wheel and scroll bars.
internal sealed partial class GridView
{
    // Three rows of the usual height.
    private const double WheelNotch = 60;

    // The arrows of the scroll bars go by a row and by a column of the usual size.
    private const double RowStep = 20;
    private const double ColumnStep = 64;

    // Closer than this to the start of a cell the scroll is meant to be at it.
    private const double Near = 0.001;

    private readonly ScrollBar _vertical = NewBar(Orientation.Vertical);
    private readonly ScrollBar _horizontal = NewBar(Orientation.Horizontal);

    private Size _view;
    private double _shownX;
    private double _shownY;
    private bool _isSyncingBars;

    // The parts of a notch that a touchpad gave towards the next step of the zoom.
    private double _wheelZoomRemainder;

    private GridViewport Shown => new((float)_view.Width, (float)_view.Height, _shownX, _shownY);

    /// <summary>Scrolls the cells behind the frozen ones. In a direction without room for them nothing happens.</summary>
    public void ScrollBy(double dx, double dy) => ScrollTo(dx is 0 or double.NaN ? null : _shownX + dx, dy is 0 or double.NaN ? null : _shownY + dy);

    /// <summary>Scrolls by notches of the wheel, up when positive, as the wheel says it. False when nothing moved.</summary>
    internal bool ScrollByWheel(double notches)
    {
        var before = _shownY;
        ScrollBy(0, -WheelNotch * notches);
        return _shownY != before;
    }

    /// <summary>How far the view scrolls down until the last row with something in it that was read stands at its bottom. The empty rows behind it do not count.</summary>
    internal double ScrollRoomBelow
    {
        get
        {
            if (Scene is not { } scene || _geometry is not { Rows: var rows })
            {
                return 0;
            }

            var empty = rows.Total - rows.Offset(Math.Min(scene.Sheet.UsedRows, rows.Count));
            return Math.Max(0, MostScroll().Y - empty - _shownY);
        }
    }

    /// <summary>The scroll of so many notches of the wheel.</summary>
    internal static double ScrollOf(int notches) => WheelNotch * notches;

    /// <summary>Zooms and keeps the cell under a point of the view where it is, or without a point the first one in view.</summary>
    public void ZoomTo(int percent, Point? around = null)
    {
        percent = Math.Clamp(percent, ZoomSteps.Least, ZoomSteps.Most);
        if (Scene is not { } scene || _geometry is not { } from || percent == _zoom)
        {
            return;
        }

        Change(() =>
        {
            var to = Measure(scene, percent);
            var (before, after) = (GridScroll.Room(from, scene.Sheet, Shown), GridScroll.Room(to, scene.Sheet, Shown));
            var kept = around is { } point ? GridScroll.ZoomAround(from, to, scene.Sheet, Shown, new SKPoint((float)point.X, (float)point.Y)) : default;

            // The place where the file was saved is behind what was read so far. What is shown until then is only the end of that.
            var waits = scene.Sheet.IsComplete ? default : (X: _wantedX > _shownX, Y: _wantedY > _shownY);
            Carry(from, to, scene.Sheet);
            if (around is not null)
            {
                // Without room nothing is under the point that could be kept, and the wanted place would be lost.
                _wantedX = before.X > 0 && after.X > 0 && !waits.X ? kept.X : _wantedX;
                _wantedY = before.Y > 0 && after.Y > 0 && !waits.Y ? kept.Y : _wantedY;
            }

            _zoom = percent;
            SetScene(scene, to);
        });
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _vertical.Measure(availableSize);
        _horizontal.Measure(availableSize);
        _liveRegion?.Measure(availableSize);
        _boxFrame?.Measure(new Size(Math.Max(1, _view.Width), double.PositiveInfinity));
        _note?.Measure(availableSize);
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 0, double.IsFinite(availableSize.Height) ? availableSize.Height : 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (right, bottom) = (Math.Max(0, finalSize.Width - _vertical.DesiredSize.Width), Math.Max(0, finalSize.Height - _horizontal.DesiredSize.Height));
        _vertical.Arrange(new Rect(right, 0, finalSize.Width - right, bottom));
        _horizontal.Arrange(new Rect(0, bottom, right, finalSize.Height - bottom));
        _liveRegion?.Arrange(new Rect(0, 0, 1, 1));

        // The bars were put on whole device pixels, and the sheet ends where they begin.
        var view = new Size(Math.Max(0, _vertical.Bounds.X), Math.Max(0, _horizontal.Bounds.Y));
        if (view != _view || Scaling != _frameScaling)
        {
            _view = view;
            var before = (_wantedX, _wantedY);
            Settle();
            InvalidateVisual();
            if (before != (_wantedX, _wantedY))
            {
                _dispatcher.Post(() => PositionChanged?.Invoke());
            }
        }

        ArrangeBox();
        ArrangeNote();
        return finalSize;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        e.Handled = true;
        var command = MacOsKeys ? KeyModifiers.Control | KeyModifiers.Meta : KeyModifiers.Control;
        if ((e.KeyModifiers & command) != 0)
        {
            ZoomTo(ZoomByWheel(e.Delta.Y), e.GetPosition(this));
            return;
        }

        _wheelZoomRemainder = 0;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            // Some systems turn the wheel themselves because of the key.
            ScrollBy(-WheelNotch * (e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X), 0);
        }
        else
        {
            ScrollBy(-WheelNotch * e.Delta.X, -WheelNotch * e.Delta.Y);
        }
    }

    private static ScrollBar NewBar(Orientation orientation) =>
        new() { Orientation = orientation, Visibility = ScrollBarVisibility.Visible, AllowAutoHide = false, Focusable = false };

    private void AddScrollBars()
    {
        _vertical.ValueChanged += (_, e) => OnBarMoved(null, e.NewValue);
        _horizontal.ValueChanged += (_, e) => OnBarMoved(e.NewValue, null);
        AutomationProperties.SetName(_vertical, SheetsStrings.VerticalBarName);
        AutomationProperties.SetName(_horizontal, SheetsStrings.HorizontalBarName);
        foreach (var bar in new[] { _vertical, _horizontal })
        {
            VisualChildren.Add(bar);
            LogicalChildren.Add(bar);
        }
    }

    private void OnBarMoved(double? x, double? y)
    {
        if (!_isSyncingBars)
        {
            ScrollTo(x, y);
        }
    }

    /// <summary>A scroll of the user in one or both directions. It gives up what was wanted there, also when nothing moves because the end is shown already.</summary>
    private void ScrollTo(double? x, double? y)
    {
        if (Scene is not { } scene || (x is null && y is null))
        {
            return;
        }

        Change(() =>
        {
            var room = GridScroll.Room(_geometry!, scene.Sheet, Shown);
            var to = GridScroll.Clamp(_geometry!, scene.Sheet, Shown with { ScrollX = x ?? _shownX, ScrollY = y ?? _shownY });
            _wantedX = x is not null && room.X > 0 ? to.X : _wantedX;
            _wantedY = y is not null && room.Y > 0 ? to.Y : _wantedY;
            _target = null;
        });
    }

    /// <summary>The zoom after a turn of the wheel: a step for each whole notch.</summary>
    private int ZoomByWheel(double delta)
    {
        if (!double.IsFinite(delta))
        {
            return _zoom;
        }

        // More notches than there are steps change nothing more.
        var turned = Math.Clamp(_wheelZoomRemainder + delta, -20, 20);
        var steps = (int)turned;
        _wheelZoomRemainder = turned - steps;
        var zoom = _zoom;
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            zoom = steps > 0 ? ZoomSteps.Next(zoom) : ZoomSteps.Previous(zoom);
        }

        return zoom;
    }

    /// <summary>Brings the target into view if there is one, and works out the shown scroll and the scroll bars from the wanted one.</summary>
    private void Settle()
    {
        if (Scene is not { } scene || _geometry is not { } geometry)
        {
            return;
        }

        var sheet = scene.Sheet;
        var shown = GridScroll.Clamp(geometry, sheet, Shown with { ScrollX = _wantedX, ScrollY = _wantedY });
        if (_target is { } cell)
        {
            var viewport = Shown with { ScrollX = shown.X, ScrollY = shown.Y };
            var room = GridScroll.Room(geometry, sheet, viewport);
            var revealed = GridScroll.Reveal(geometry, sheet, viewport, cell);
            _wantedX = room.X > 0 ? revealed.X : _wantedX;
            _wantedY = room.Y > 0 ? revealed.Y : _wantedY;
            shown = revealed;

            // The end of what was read stands in for a row behind it.
            var isRead = sheet.IsComplete || (cell.Row < sheet.LoadedRows && cell.Row < geometry.Rows.Count && cell.Col < geometry.Columns.Count);
            _target = isRead && room is { X: > 0, Y: > 0 } ? null : cell;
        }

        if (shown != (_shownX, _shownY))
        {
            (_shownX, _shownY) = shown;
            InvalidateVisual();
            PlaceBox();
        }

        UpdateBars(geometry, sheet);
    }

    private void UpdateBars(GridGeometry geometry, GridSheet sheet)
    {
        var (most, room) = (MostScroll(), GridScroll.Room(geometry, sheet, Shown));
        var zoom = _zoom / 100.0;
        SetBars(new Vector(most.X, most.Y), new Vector(room.X, room.Y), new Vector(ColumnStep * zoom, RowStep * zoom));
    }

    private void ClearBars()
    {
        (_shownX, _shownY) = (0, 0);
        SetBars(default, default, default);
    }

    private void SetBars(Vector most, Vector room, Vector step)
    {
        _isSyncingBars = true;
        try
        {
            Set(_vertical, most.Y, room.Y, _shownY, step.Y);
            Set(_horizontal, most.X, room.X, _shownX, step.X);
        }
        finally
        {
            _isSyncingBars = false;
        }

        static void Set(ScrollBar bar, double most, double room, double value, double step)
        {
            bar.Maximum = most;
            bar.ViewportSize = room;
            bar.SmallChange = step;
            bar.LargeChange = Math.Max(step, room - step);
            bar.Value = value;
            bar.IsEnabled = most > 0;
        }
    }

    /// <summary>The scroll at which the last row and column stand at the edges of the view.</summary>
    private (double X, double Y) MostScroll() => (
        GridScroll.Clamp(_geometry!, Scene!.Sheet, Shown with { ScrollX = double.PositiveInfinity }).X,
        GridScroll.Clamp(_geometry!, Scene.Sheet, Shown with { ScrollY = double.PositiveInfinity }).Y);

    /// <summary>Takes the wanted scroll over into other sizes: the first cell in view stays the first, at the same place.</summary>
    private void Carry(GridGeometry from, GridGeometry to, GridSheet sheet)
    {
        _wantedX = Carry(from.Columns, to.Columns, sheet.FrozenTo.Col, _wantedX);
        _wantedY = Carry(from.Rows, to.Rows, sheet.FrozenTo.Row, _wantedY);
    }

    private static double Carry(AxisIndex from, AxisIndex to, int frozen, double scroll)
    {
        var (old, body) = (from.Offset(Math.Min(frozen, from.Count)), to.Offset(Math.Min(frozen, to.Count)));
        var index = Math.Min(from.IndexAt(old + scroll + Near), to.Count - 1);
        if (index < 0)
        {
            return 0;
        }

        var (size, now) = (from.Size(index), to.Size(index));
        var inside = Math.Clamp(old + scroll - from.Offset(index), 0, size);
        var moved = size == now || size <= 0 ? 0 : (inside * now / size) - inside;

        // As differences, so that sizes that did not change give the very same scroll.
        return Math.Max(0, scroll + (to.Offset(index) - from.Offset(index)) - (body - old) + moved);
    }
}
