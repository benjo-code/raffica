using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace Raffica.Shell.Frame;

/// <summary>
/// Drag to reorder the chips of a <see cref="DocumentChipRow"/> (author's call 7), a small machine: <see cref="Phase.Idle"/>, then
/// <see cref="Phase.Pressed"/> on a left press on a chip (the pointer is captured), then <see cref="Phase.Dragging"/> once the pointer
/// moved <see cref="Threshold"/> DIP from the press (as <c>ObjectDrag</c> of Write). While dragging, a 2 px line in the app's ink (an
/// adorner over the row, never part of it) stands in the gap nearest the pointer; the release asks for the move to that gap and nothing
/// changes before it. Esc, a lost capture, the window losing focus or any change of the chips (<see cref="Cancel"/>) end the drag
/// without a move. The machine is made by the first left press on a chip (<see cref="DocumentTabs"/>), the line by the first drag.
/// </summary>
internal sealed class DocumentChipDrag
{
    /// <summary>How far the pointer moves (in DIP) before a press becomes a drag.</summary>
    public const double Threshold = 4;

    private const double LineWidth = 2;

    private readonly DocumentChipRow _row;
    private readonly Action<DocumentTab, int> _move;
    private Phase _phase;
    private DocumentTabItem? _chip;
    private IPointer? _pointer;
    private Point _start;
    private int _gap = -1;
    private TopLevel? _topLevel;

    public DocumentChipDrag(DocumentChipRow row, Action<DocumentTab, int> move)
    {
        _row = row;
        _move = move;
    }

    private enum Phase
    {
        Idle,
        Pressed,
        Dragging,
    }

    public bool IsDragging => _phase == Phase.Dragging;

    /// <summary>The drop line; null until the first drag.</summary>
    public Border? Line { get; private set; }

    /// <summary>Ends a press or a drag without a move.</summary>
    public void Cancel()
    {
        if (_phase == Phase.Idle)
        {
            return;
        }

        End();
    }

    /// <summary>A left press on <paramref name="chip"/>: the machine is pressed and captures the pointer.</summary>
    public void Press(DocumentTabItem chip, PointerPressedEventArgs e)
    {
        Cancel();
        _phase = Phase.Pressed;
        _chip = chip;
        _pointer = e.Pointer;
        _start = e.GetPosition(_row);
        e.Pointer.Capture(chip);
    }

    /// <summary>A move of the captured pointer: past the threshold the drag begins, and the line follows the nearest gap.</summary>
    public void Move(PointerEventArgs e)
    {
        if (_phase == Phase.Idle || !ReferenceEquals(e.Pointer, _pointer))
        {
            return;
        }

        var at = e.GetPosition(_row);
        if (_phase == Phase.Pressed)
        {
            var dx = at.X - _start.X;
            var dy = at.Y - _start.Y;
            if (Math.Sqrt((dx * dx) + (dy * dy)) < Threshold)
            {
                return;
            }

            Begin();
        }

        ShowLineAt(NearestGap(at.X));
    }

    /// <summary>The release: a drag asks for the move to the gap of the line, a press without a drag does nothing more.</summary>
    public void Release(PointerReleasedEventArgs e)
    {
        if (_phase == Phase.Idle || !ReferenceEquals(e.Pointer, _pointer))
        {
            return;
        }

        var chip = _chip;
        var target = _phase == Phase.Dragging && chip is not null ? TargetIndex(chip, _gap) : -1;
        End();
        if (chip is not null && target >= 0)
        {
            _move(chip.Model, target);
        }
    }

    private void Begin()
    {
        _phase = Phase.Dragging;
        _topLevel = TopLevel.GetTopLevel(_row);
        if (_topLevel is not null)
        {
            _topLevel.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            if (_topLevel is WindowBase window)
            {
                window.Deactivated += OnDeactivated;
            }
        }
    }

    private void End()
    {
        var pointer = _pointer;
        _phase = Phase.Idle;
        _chip = null;
        _pointer = null;
        _gap = -1;
        if (Line is not null)
        {
            Line.IsVisible = false;
        }

        if (_topLevel is not null)
        {
            _topLevel.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            if (_topLevel is WindowBase window)
            {
                window.Deactivated -= OnDeactivated;
            }

            _topLevel = null;
        }

        // Releasing the capture raises a capture-lost event; the machine is idle by then, so it does nothing.
        if (pointer?.Captured is not null)
        {
            pointer.Capture(null);
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _phase == Phase.Dragging)
        {
            e.Handled = true;
            Cancel();
        }
    }

    private void OnDeactivated(object? sender, EventArgs e) => Cancel();

    // The gap of the shown chips nearest to x: 0 before the first chip, k between chip k - 1 and chip k, Shown.Count after the last.
    private int NearestGap(double x)
    {
        var shown = _row.Shown;
        var best = 0;
        var distance = double.MaxValue;
        for (var gap = 0; gap <= shown.Count; gap++)
        {
            var d = Math.Abs(GapX(gap) + (LineWidth / 2) - x);
            if (d < distance)
            {
                distance = d;
                best = gap;
            }
        }

        return best;
    }

    // Where the line of a gap starts: at the left edge of the first chip, in the 2 px between two chips, at the right edge of the last.
    private double GapX(int gap)
    {
        var shown = _row.Shown;
        if (shown.Count == 0)
        {
            return 0;
        }

        return gap == 0 ? shown[0].Bounds.X
            : gap == shown.Count ? shown[^1].Bounds.Right
            : shown[gap].Bounds.X - DocumentChipRow.Gap;
    }

    // The index in the document list the dragged chip gets when dropped in a gap of the shown chips, or -1 when it would stay where it is.
    private int TargetIndex(DocumentTabItem chip, int gap)
    {
        var shown = _row.Shown;
        var chips = _row.Children.OfType<DocumentTabItem>().ToList();
        var from = chips.IndexOf(chip);
        if (gap < 0 || from < 0 || shown.Count == 0)
        {
            return -1;
        }

        var insert = gap < shown.Count ? chips.IndexOf(shown[gap]) : chips.IndexOf(shown[^1]) + 1;
        var target = insert > from ? insert - 1 : insert;
        return target == from ? -1 : target;
    }

    private void ShowLineAt(int gap)
    {
        _gap = gap;
        var line = Line ??= CreateLine();
        if (line.Parent is null && AdornerLayer.GetAdornerLayer(_row) is { } layer)
        {
            AdornerLayer.SetAdornedElement(line, _row);
            AdornerLayer.SetIsClipEnabled(line, false);
            layer.Children.Add(line);
        }

        var top = _row.Shown.Count > 0 ? _row.Shown[0].Bounds.Y : 0;
        var height = _row.Shown.Count > 0 ? _row.Shown[0].Bounds.Height : _row.Bounds.Height;
        line.Height = height;
        line.Margin = new Thickness(GapX(gap), top, 0, 0);
        line.IsVisible = true;
    }

    private static Border CreateLine()
    {
        var line = new Border
        {
            Name = "PART_DropLine",
            Width = LineWidth,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        };
        line.Classes.Add("document-chip-drop");
        return line;
    }
}
