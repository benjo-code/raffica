using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Bars;

// A tab that is dragged puts its sheet to another place, as the chips of the files do in the title bar.
internal sealed partial class SheetTabStrip
{
    private TabDrag? _drag;

    /// <summary>A sheet was dragged to a place among all sheets, the hidden ones included, counted without it.</summary>
    public event Action<SheetId, int>? MoveRequested;

    /// <summary>Whether a tab was pressed ever.</summary>
    internal bool HasDrag => _drag is not null;

    internal bool IsDragging => _drag is { IsDragging: true };

    /// <summary>The line at the place where a dragged tab would go, null before the first drag.</summary>
    internal Border? DropLine => _drag?.Line;

    private void AttachDrag()
    {
        List.AddHandler(
            PointerPressedEvent,
            (_, e) =>
            {
                // A finger that moves scrolls the tabs.
                if (e.Pointer.Type != PointerType.Touch && e.GetCurrentPoint(List).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed && SheetOf(e.Source) is { } sheet)
                {
                    (_drag ??= new TabDrag(this)).Press(sheet, e);
                }
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        List.AddHandler(PointerMovedEvent, (_, e) => _drag?.Move(e), RoutingStrategies.Bubble, handledEventsToo: true);
        List.AddHandler(PointerReleasedEvent, (_, e) => _drag?.Release(e), RoutingStrategies.Bubble, handledEventsToo: true);
        List.PointerCaptureLost += (_, _) => _drag?.Cancel();
    }

    /// <summary>
    /// A press on a tab, and a drag once the pointer has moved far enough from it. The line stands in the gap that is nearest to the pointer, and nothing changes before the button is released.
    /// Esc, another window, a lost pointer and other tabs end it.
    /// </summary>
    private sealed class TabDrag(SheetTabStrip strip)
    {
        // As the chips of the title bar.
        private const double Threshold = 4;
        private const double LineWidth = 2;

        private SheetId? _sheet;
        private IPointer? _pointer;
        private Point _start;

        // In front of which tab the line stands; the number of tabs behind the last one.
        private int _gap = -1;
        private TopLevel? _window;

        public bool IsDragging => _window is not null;

        public Border? Line { get; private set; }

        public void Press(SheetId sheet, PointerEventArgs e)
        {
            Cancel();
            (_sheet, _pointer, _start) = (sheet, e.Pointer, e.GetPosition(strip.List));
        }

        public void Move(PointerEventArgs e)
        {
            if (_sheet is null || e.Pointer != _pointer)
            {
                return;
            }

            var at = e.GetPosition(strip.List);
            if (!IsDragging)
            {
                if (((Vector)(at - _start)).Length < Threshold || TopLevel.GetTopLevel(strip) is not { } window)
                {
                    return;
                }

                _window = window;
                window.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
                if (window is WindowBase host)
                {
                    host.Deactivated += OnDeactivated;
                }

                // Not with the tab, which is used for another sheet when it is scrolled away.
                e.Pointer.Capture(strip.List);
            }

            ShowLine(at.X);
        }

        public void Release(PointerEventArgs e)
        {
            if (_sheet is not { } sheet || e.Pointer != _pointer)
            {
                return;
            }

            var to = IsDragging ? strip.PlaceAt(sheet, _gap) : -1;
            Cancel();
            if (to >= 0)
            {
                strip.MoveRequested?.Invoke(sheet, to);
            }
        }

        public void Cancel()
        {
            var (pointer, window) = (_pointer, _window);
            (_sheet, _pointer, _window, _gap) = (null, null, null, -1);
            if (window is null)
            {
                return;
            }

            Line?.IsVisible = false;
            window.RemoveHandler(KeyDownEvent, OnKey);
            if (window is WindowBase host)
            {
                host.Deactivated -= OnDeactivated;
            }

            // Told that it is lost, this is at rest already.
            if (pointer?.Captured == strip.List)
            {
                pointer.Capture(null);
            }
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Cancel();
            }
        }

        private void OnDeactivated(object? sender, EventArgs e) => Cancel();

        private void ShowLine(double x)
        {
            var room = strip.List.Bounds.Width;
            var (gap, left, distance) = (-1, 0.0, double.MaxValue);
            foreach (var tab in strip.List.GetRealizedContainers())
            {
                // The list keeps the current tab also when it is far outside.
                var start = tab.TranslatePoint(default, strip.List)?.X ?? 0;
                var index = strip.List.IndexFromContainer(tab);
                Try(index, start);
                Try(index + 1, start + tab.Bounds.Width);
            }

            _gap = gap;
            if (gap < 0)
            {
                return;
            }

            Line ??= CreateLine();
            Line.Margin = new Thickness((strip.List.TranslatePoint(default, strip._parts)?.X ?? 0) + Math.Clamp(left - (LineWidth / 2), 0, Math.Max(room - LineWidth, 0)), 0, 0, 0);
            Line.IsVisible = true;

            void Try(int index, double place)
            {
                if (place > -1 && place < room + 1 && Math.Abs(place - x) < distance)
                {
                    (gap, left, distance) = (index, place, Math.Abs(place - x));
                }
            }
        }

        private Border CreateLine()
        {
            var line = new Border { Width = LineWidth, Height = 27, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            line.Bind(Border.BackgroundProperty, line.GetResourceObservable("Raffica.Brush.Ink"));
            strip._parts.Children.Add(line);
            return line;
        }
    }

    // The place among all sheets without the sheet itself, as the edit counts it, or -1 when it stays where it is. In front of a tab it is in front of that sheet and behind the hidden ones before
    // it; behind the last tab it is directly behind that sheet.
    private int PlaceAt(SheetId sheet, int gap)
    {
        var from = _tabs.FindIndex(tab => tab.Sheet == sheet);
        if (gap < 0 || from < 0 || gap == from || gap == from + 1)
        {
            return -1;
        }

        List<SheetId> others = [.. _sheets!.Select(each => each.Id).Where(id => id != sheet)];
        return gap < _tabs.Count ? others.IndexOf(_tabs[gap].Sheet) : others.IndexOf(_tabs[^1].Sheet) + 1;
    }
}
