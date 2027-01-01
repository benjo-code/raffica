using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using SkiaSharp;

namespace Raffica.Sheets.Grid;

// Selecting with the pointer, and the links under it. What the square and the edge of the selection do is in GridView.Handles.
internal sealed partial class GridView
{
    // Made once by the first place the pointer shows one for.
    private static readonly Dictionary<StandardCursorType, Cursor> s_cursors = [];

    private Drag? _drag;
    private DispatcherTimer? _dragTimer;
    private Point _pointer;
    private bool _isFollowKeyHeld;
    private WindowBase? _window;

    // Whether the last click followed a link. The second press of a double click then meets the place that it went to.
    private bool _hasFollowedLink;

    // The answer for the cell that was asked about last: the buttons and a resting pointer ask for the same one again and again.
    private (CellRef Cell, Hyperlink? Link)? _lastLink;

    /// <summary>The user asked for the link of a cell: a click on it with Ctrl, on macOS Cmd. Nothing was opened, and the address comes from the file.</summary>
    public event Action<Hyperlink>? LinkRequested;

    internal bool IsDragging => _drag is not null;

    /// <summary>Whether the pointer of a drag is outside and the view scrolls after it.</summary>
    internal bool IsDragScrolling => _dragTimer?.IsEnabled == true;

    /// <summary>How long the view waits between two steps of that scroll (tests that take the steps themselves make it long).</summary>
    internal TimeSpan DragScrollTime { get; set; } = TimeSpan.FromMilliseconds(50);

    /// <summary>How often the links were asked because of the pointer: never while it moves without the key that follows a link.</summary>
    internal int LinkLookups { get; private set; }

    internal StandardCursorType? CursorTypeNow { get; private set; }

    private KeyModifiers CommandKey => MacOsKeys ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>The link of a cell or of the merge it is in; null also for as long as the sheet is not read to its end.</summary>
    public Hyperlink? LinkAt(CellRef cell)
    {
        if (Scene is not { Links.Count: > 0 } scene)
        {
            return null;
        }

        var first = FirstOf(scene, cell);
        if (_lastLink is not { } last || last.Cell != first)
        {
            _lastLink = last = (first, scene.Links.FirstOrDefault(link => link.Range.Contains(first)));
        }

        return last.Link;
    }

    /// <summary>A press of the left button at a point of the view: what a drag would go on with, <see cref="GridHitKind.None"/> when there is none.</summary>
    internal GridHitKind PressAt(Point point, KeyModifiers modifiers)
    {
        if (HitFrame() is not { } frame || GridHit.Under(frame, ToPoint(point)) is not { Kind: not GridHitKind.None } hit)
        {
            return GridHitKind.None;
        }

        if (modifiers == CommandKey && hit.Kind == GridHitKind.Cell && FindLink(hit.Cell) is { } link)
        {
            _hasFollowedLink = true;
            LinkRequested?.Invoke(link);
            return GridHitKind.None;
        }

        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        var pressed = hit.Kind == GridHitKind.Cell ? hit with { Cell = FirstOf(Scene!, hit.Cell) } : hit;
        var to = GridPointer.Press(Scene!.Sheet, _selection, pressed, shift, modifiers.HasFlag(CommandKey) && !modifiers.HasFlag(KeyModifiers.Alt));
        Select(to, () =>
        {
            // Whole rows, columns and the sheet are in view as far as they need to be.
            if (hit.Kind == GridHitKind.Cell)
            {
                Uncover(hit.Cell);
            }
            else
            {
                Stay();
            }
        });
        return hit.Kind == GridHitKind.Corner ? GridHitKind.None : hit.Kind;
    }

    /// <summary>One step of the scroll after a pointer that is outside.</summary>
    internal void DragTick()
    {
        if (_drag is not { } drag || HitFrame() is not { } frame)
        {
            _dragTimer?.Stop();
            return;
        }

        var outside = Outside(frame, drag);
        ScrollBy(Step(outside.X), Step(outside.Y));
        ExtendDrag(drag);

        // The further outside the faster, up to twenty rows of the usual height a step.
        static double Step(double outside) => outside == 0 ? 0 : Math.Sign(outside) * Math.Clamp(8 + (Math.Abs(outside) * 0.8), 8, 400);
    }

    /// <summary>Ends a drag where it is; without one nothing happens.</summary>
    internal void EndDrag()
    {
        _dragTimer?.Stop();
        if (_drag is { } drag)
        {
            _drag = null;
            drag.Pointer.Capture(null);
            if (drag.Handle is not null)
            {
                InvalidateVisual();
                UpdateCursor();
            }
        }
    }

    // The drag is over. The cells on its way were not said, the range is. Selected cells that were not let go stay where they are.
    private void FinishDrag()
    {
        var (hasMoved, choosesReference) = (_drag is { HasMoved: true }, _drag is { ChoosesReference: true });
        EndDrag();
        if (hasMoved && !choosesReference)
        {
            Announce(_selection);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);

        // A press on a scroll bar comes by here too.
        if (e.Handled || IsDragging || point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed || !new Rect(_view).Contains(point.Position))
        {
            return;
        }

        e.Handled = true;
        Acts++;
        if (_hasFollowedLink && e.ClickCount > 1)
        {
            return;
        }

        _hasFollowedLink = false;
        HideNote();
        if (HandleOf(point.Position, e.KeyModifiers) is { } handle)
        {
            handle.IsSecondClick = e.ClickCount == 2;
            _drag = new Drag(e.Pointer, GridHitKind.Cell, point.Position) { Handle = handle };
            e.Pointer.Capture(this);
            UpdateCursor();
            return;
        }

        var choosesReference = _entry?.Edit.WantsReference == true;
        if (!choosesReference && !MayLeave())
        {
            return;
        }

        var input = _selection.Input;
        var kind = choosesReference ? ChooseAt(point.Position, e.KeyModifiers) : PressAt(point.Position, e.KeyModifiers);
        if (kind == GridHitKind.Cell && e.ClickCount == 2 && e.KeyModifiers == KeyModifiers.None && !choosesReference && _selection.Input == input)
        {
            EntryRequested?.Invoke(null);
            return;
        }

        if (_entry is not null && !choosesReference)
        {
            // The cell has an entry that was refused, and its box is open now.
            return;
        }

        if (kind != GridHitKind.None && HitFrame() is { } frame)
        {
            _drag = new Drag(e.Pointer, kind, point.Position) { ChoosesReference = choosesReference };
            _drag.Over = Over(frame, _drag);
            e.Pointer.Capture(this);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        if (_drag is null)
        {
            _isFollowKeyHeld = e.KeyModifiers.HasFlag(CommandKey);
            UpdateCursor();
        }
        else if (_drag.Pointer == e.Pointer)
        {
            e.Handled = true;
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                // It went up unseen, while another button is still down.
                FinishDrag();
                return;
            }

            _drag.At = _pointer;
            if (_drag.Handle is { } handle)
            {
                handle.IsCopy = IsCopyKey(e.KeyModifiers);
                UpdateCursor();
            }

            ExtendDrag(_drag);
            UpdateDragScroll(_drag);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is not { } drag || drag.Pointer != e.Pointer || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        drag.At = e.GetPosition(this);
        if (drag.Handle is { } handle)
        {
            FinishHandle(drag, handle, e.KeyModifiers);
            return;
        }

        ExtendDrag(drag);
        FinishDrag();
        if (drag is { HasMoved: true, Kind: GridHitKind.Cell, Over: { } over })
        {
            Uncover(over);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_drag?.Pointer == e.Pointer)
        {
            // What was selected by now stays selected.
            FinishDrag();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as WindowBase;
        if (_window is not null)
        {
            _window.Deactivated += OnDeactivated;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        EndDrag();
        if (_window is not null)
        {
            _window.Deactivated -= OnDeactivated;
            _window = null;
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        EndDrag();
        _isFollowKeyHeld = false;
        UpdateCursor();
    }

    private void ExtendDrag(Drag drag)
    {
        if (drag.Handle is { } handle)
        {
            ExtendHandle(drag, handle);
            return;
        }

        if (HitFrame() is not { } frame || Over(frame, drag) is not { } over || over == drag.Over)
        {
            return;
        }

        drag.Over = over;
        drag.HasMoved = true;
        var cell = drag.Kind == GridHitKind.Cell ? FirstOf(Scene!, over) : over;
        if (!drag.ChoosesReference)
        {
            Select(GridPointer.Drag(Scene!.Sheet, _selection, drag.Kind, cell), static () => { }, isSaid: false);
        }
        else if (_entry is { } entry)
        {
            Choose(entry, GridPointer.Drag(Scene!.Sheet, ChosenFrom(), drag.Kind, cell));
        }
    }

    private void UpdateDragScroll(Drag drag)
    {
        if (HitFrame() is not { } frame || Outside(frame, drag) == default)
        {
            _dragTimer?.Stop();
            return;
        }

        if (_dragTimer is null)
        {
            _dragTimer = new DispatcherTimer(DispatcherPriority.Input, _dispatcher) { Interval = DragScrollTime };
            _dragTimer.Tick += (_, _) => DragTick();
        }

        _dragTimer.Start();
    }

    /// <summary>
    /// The cell of a drag: the nearest one in view, wherever the pointer is. A drag that began on a header is asked for the header.
    /// </summary>
    private static CellRef? Over(GridFrame frame, Drag drag)
    {
        var cells = CellsOf(frame);
        var (right, bottom) = (cells.Left, cells.Top);
        foreach (var region in frame.Regions)
        {
            // Behind the last row and column there is nothing.
            if (region is { Kind: RegionKind.ColumnHeaders, Cells.Count: > 0 })
            {
                right = Math.Max(right, Math.Min(cells.Right, region.Cells[^1].Bounds.Right));
            }
            else if (region is { Kind: RegionKind.RowHeaders, Cells.Count: > 0 })
            {
                bottom = Math.Max(bottom, Math.Min(cells.Bottom, region.Cells[^1].Bounds.Bottom));
            }
        }

        if (right <= cells.Left || bottom <= cells.Top)
        {
            return null;
        }

        var at = ToPoint(drag.At);
        var inside = new SKPoint(Math.Clamp(at.X, cells.Left, MathF.BitDecrement(right)), Math.Clamp(at.Y, cells.Top, MathF.BitDecrement(bottom)));
        var hit = GridHit.Under(frame, drag.IsColumns ? inside with { Y = cells.Top / 2 } : drag.IsRows ? inside with { X = cells.Left / 2 } : inside);
        return hit.Kind == GridHitKind.None ? null : hit.Cell;
    }

    /// <summary>How far the pointer is outside the cells, in the directions that the drag can scroll in.</summary>
    private static Vector Outside(GridFrame frame, Drag drag)
    {
        var cells = CellsOf(frame);
        return new Vector(drag.IsRows ? 0 : Beyond(drag.At.X, cells.Left, cells.Right), drag.IsColumns ? 0 : Beyond(drag.At.Y, cells.Top, cells.Bottom));

        static double Beyond(double at, double from, double to) => at < from ? at - from : at >= to ? at - to + 1 : 0;
    }

    /// <summary>What the headers leave of a frame.</summary>
    private static SKRect CellsOf(GridFrame frame)
    {
        var headers = frame.Regions.FirstOrDefault(r => r.Kind == RegionKind.HeaderCorner)?.Clip ?? default;
        return new SKRect(headers.Right, headers.Bottom, Math.Max(headers.Right, frame.Width), Math.Max(headers.Bottom, frame.Height));
    }

    /// <summary>A merge is selected, and has its link, by its first cell.</summary>
    private static CellRef FirstOf(SheetScene scene, CellRef cell) => scene.Sheet.MergeAt(cell)?.First ?? cell;

    private static SKPoint ToPoint(Point point) => new((float)point.X, (float)point.Y);

    // Links. The hand shows only while the key is held, as over the links of Write: a click without it selects.

    private Hyperlink? FindLink(CellRef cell)
    {
        LinkLookups++;
        return LinkAt(cell);
    }

    private void OnFollowKey(Key key, bool isHeld)
    {
        if (MacOsKeys ? key is Key.LWin or Key.RWin : key is Key.LeftCtrl or Key.RightCtrl)
        {
            _isFollowKeyHeld = isHeld;
            UpdateCursor();
        }
    }

    private void UpdateCursor()
    {
        var isOverLink = _isFollowKeyHeld && IsPointerOver && !IsDragging && new Rect(_view).Contains(_pointer)
            && HitFrame() is { } frame && GridHit.Under(frame, ToPoint(_pointer)) is { Kind: GridHitKind.Cell } hit && FindLink(hit.Cell) is not null;
        var type = isOverLink ? StandardCursorType.Hand : CursorOfHandle();
        if (type == CursorTypeNow)
        {
            return;
        }

        CursorTypeNow = type;
        Cursor? cursor = null;
        if (type is { } shown && !s_cursors.TryGetValue(shown, out cursor))
        {
            s_cursors[shown] = cursor = new Cursor(shown);
        }

        Cursor = cursor;
    }

    /// <summary>A press that is held.</summary>
    private sealed class Drag(IPointer pointer, GridHitKind kind, Point at)
    {
        public IPointer Pointer { get; } = pointer;

        /// <summary>What was pressed: rows stay rows and columns stay columns.</summary>
        public GridHitKind Kind { get; } = kind;

        public bool IsColumns => Kind == GridHitKind.ColumnHeader;

        public bool IsRows => Kind == GridHitKind.RowHeader;

        public Point At { get; set; } = at;

        /// <summary>The cell that the selection goes to. The press may have scrolled the next one under the pointer, which is no move.</summary>
        public CellRef? Over { get; set; }

        public bool HasMoved { get; set; }

        /// <summary>What of the selected cells is dragged, null while cells are being selected.</summary>
        public Handle? Handle { get; init; }

        /// <summary>The cells go into the formula that is typed and are not selected.</summary>
        public bool ChoosesReference { get; init; }
    }
}
