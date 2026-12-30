using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

/// <summary>What a drag does with the selected cells.</summary>
internal enum CellDragKind
{
    /// <summary>Goes on with what they hold, in one direction.</summary>
    Fill,
    Move,
    Copy,
}

/// <summary>The selected cells were dragged to another place.</summary>
/// <param name="Source">The cells.</param>
/// <param name="Target">Where they go; for a fill with the cells themselves.</param>
internal sealed record CellDrag(CellDragKind Kind, CellRange Source, CellRange Target);

// The small square at the corner of the selection, which fills, and the edge around it, which moves. Nothing is changed here: whoever listens does it.
internal sealed partial class GridView
{
    // How far from the corner and from the edge the pointer still has them, and how large the square is.
    private const double CornerReach = 4;
    private const double EdgeReach = 2;

    // How far it goes until it drags. A click beside the edge is in another cell than what it would drag, and must not take it there.
    private const double DragStart = 4;

    private const double SquareSize = 6;

    // In smaller cells there would be no place left to press for anything else.
    private const double LeastSize = 12;

    private static readonly IBrush s_square = new ImmutableSolidColorBrush((uint)GridPalette.Light.Selection);

    /// <summary>The selected cells were dragged and let go somewhere else.</summary>
    public event Action<CellDrag>? DragMade;

    /// <summary>Where the cells would go if they were let go now; null without such a drag, and as long as they would stay.</summary>
    internal CellRange? Outline => _drag?.Handle?.Target;

    /// <summary>The square at the corner of the selection; null when there is none in view.</summary>
    internal Rect? HandlePlace
    {
        get
        {
            var range = _selection.Primary;
            if (!HasHandles || range.Last.Row >= _geometry!.Rows.Count || range.Last.Col >= _geometry.Columns.Count)
            {
                return null;
            }

            var (place, region) = PlaceOf(range);
            return IsLargeEnough(place) && region.Inflate(1).Contains(place.BottomRight)
                ? new Rect(place.Right - (SquareSize / 2) - 1, place.Bottom - (SquareSize / 2) - 1, SquareSize, SquareSize)
                : null;
        }
    }

    // Several ranges cannot be filled or moved as one, and over an open box they would be in the way.
    private bool HasHandles => Scene is not null && _entry is null && _selection.Others.Count == 0;

    /// <summary>Selects a range where it is: nothing scrolls.</summary>
    public void SelectRange(CellRange range)
    {
        if (Scene is { } scene)
        {
            Select(Taken(scene, range), static () => { });
        }
    }

    private static bool IsLargeEnough(Rect place) => place is { Width: >= LeastSize, Height: >= LeastSize };

    /// <summary>What a press at this point would drag, null for none.</summary>
    private CellDragKind? HandleAt(Point point)
    {
        if (!HasHandles || _view.Width <= 0 || _view.Height <= 0)
        {
            return null;
        }

        var (place, region) = PlaceOf(_selection.Primary);
        if (!IsLargeEnough(place) || !region.Contains(point) || !new Rect(_view).Contains(point))
        {
            return null;
        }

        if (HandlePlace is not null && IsNear(point.X, place.Right, CornerReach) && IsNear(point.Y, place.Bottom, CornerReach))
        {
            return CellDragKind.Fill;
        }

        var isBeside = (IsNear(point.X, place.X, EdgeReach) || IsNear(point.X, place.Right, EdgeReach)) && IsWithin(point.Y, place.Y, place.Bottom);
        var isAbove = (IsNear(point.Y, place.Y, EdgeReach) || IsNear(point.Y, place.Bottom, EdgeReach)) && IsWithin(point.X, place.X, place.Right);
        return isBeside || isAbove ? CellDragKind.Move : null;

        static bool IsNear(double at, double line, double reach) => Math.Abs(at - line) < reach;

        static bool IsWithin(double at, double from, double to) => at > from - EdgeReach && at < to + EdgeReach;
    }

    /// <summary>What a press begins to drag, null when it is none on the square or the edge. Shift extends the selection there too, and a link is followed.</summary>
    private Handle? HandleOf(Point point, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Shift) || HandleAt(point) is not { } kind || HitFrame() is not { } frame
            || (modifiers == CommandKey && GridHit.Under(frame, ToPoint(point)) is { Kind: GridHitKind.Cell } hit && FindLink(hit.Cell) is not null))
        {
            return null;
        }

        var source = _selection.Primary;
        var pressed = GridHit.Under(frame, ToPoint(point)).Cell;
        var grab = new CellRef(Math.Clamp(pressed.Row, source.First.Row, source.Last.Row), Math.Clamp(pressed.Col, source.First.Col, source.Last.Col));
        return new Handle(kind == CellDragKind.Fill, source, grab, point) { IsCopy = IsCopyKey(modifiers) };
    }

    // Option on a Mac, where Ctrl and a press are a right click.
    private bool IsCopyKey(KeyModifiers modifiers) => modifiers.HasFlag(MacOsKeys ? KeyModifiers.Alt : KeyModifiers.Control);

    private void ExtendHandle(Drag drag, Handle handle)
    {
        handle.IsUnderWay |= Point.Distance(handle.Start, drag.At) >= DragStart;
        if (!handle.IsUnderWay || HitFrame() is not { } frame || Over(frame, drag) is not { } over)
        {
            return;
        }

        var target = handle.IsFill ? Filled(handle.Source, over, drag.At) : Moved(handle, over);
        target = target == handle.Source ? null : target;
        if (target != handle.Target)
        {
            handle.Target = target;
            InvalidateVisual();
        }
    }

    // In one direction only: the one in which the pointer is further away.
    private CellRange? Filled(CellRange source, CellRef over, Point at)
    {
        var place = PlaceOf(source).Place;
        var (down, right) = (over.Row > source.Last.Row, over.Col > source.Last.Col);
        var (rows, columns) = (down || over.Row < source.First.Row, right || over.Col < source.First.Col);
        if (rows && columns)
        {
            rows = (down ? at.Y - place.Bottom : place.Y - at.Y) >= (right ? at.X - place.Right : place.X - at.X);
        }

        return rows ? (down ? source with { Last = source.Last with { Row = over.Row } } : source with { First = source.First with { Row = over.Row } })
            : !columns ? null
            : right ? source with { Last = source.Last with { Col = over.Col } }
            : source with { First = source.First with { Col = over.Col } };
    }

    // It stops at the ends of the sheet, so whole columns stay whole.
    private static CellRange? Moved(Handle handle, CellRef over)
    {
        var source = handle.Source;
        var down = Math.Clamp(over.Row - handle.Grab.Row, -source.First.Row, CellRef.MaxRows - 1 - source.Last.Row);
        var right = Math.Clamp(over.Col - handle.Grab.Col, -source.First.Col, CellRef.MaxColumns - 1 - source.Last.Col);
        return new CellRange(Shifted(source.First), Shifted(source.Last));

        CellRef Shifted(CellRef cell) => new(cell.Row + down, cell.Col + right);
    }

    private void FinishHandle(Drag drag, Handle handle, KeyModifiers modifiers)
    {
        ExtendHandle(drag, handle);
        handle.IsCopy = IsCopyKey(modifiers);
        EndDrag();
        if (handle.Target is { } target)
        {
            DragMade?.Invoke(new CellDrag(handle.IsFill ? CellDragKind.Fill : handle.IsCopy ? CellDragKind.Copy : CellDragKind.Move, handle.Source, target));
        }
        else if (!handle.IsUnderWay && !handle.IsFill && _selection.IsOneCell(Scene!.Sheet))
        {
            // A click that met the edge by chance.
            var input = _selection.Input;
            if (PressAt(drag.At, modifiers) == GridHitKind.Cell && handle.IsSecondClick && modifiers == KeyModifiers.None && _selection.Input == input)
            {
                EntryRequested?.Invoke(null);
            }
        }
    }

    private void OnCopyKey(Key key, bool isHeld)
    {
        if (_drag?.Handle is { } handle && (MacOsKeys ? key is Key.LeftAlt or Key.RightAlt : key is Key.LeftCtrl or Key.RightCtrl))
        {
            handle.IsCopy = isHeld;
            UpdateCursor();
        }
    }

    private StandardCursorType? CursorOfHandle()
    {
        var kind = _drag is { } drag ? drag.Handle is not { } handle ? null : handle.IsFill ? CellDragKind.Fill : handle.IsCopy ? CellDragKind.Copy : CellDragKind.Move
            : IsPointerOver ? HandleAt(_pointer)
            : (CellDragKind?)null;
        return kind switch
        {
            CellDragKind.Fill => StandardCursorType.Cross,
            CellDragKind.Move => StandardCursorType.SizeAll,
            CellDragKind.Copy => StandardCursorType.DragCopy,
            _ => null,
        };
    }

    // Part of a render pass: nothing but what is known already is read.
    private void DrawHandles(DrawingContext context)
    {
        if (HandlePlace is { } square)
        {
            using (context.PushClip(PlaceOf(_selection.Primary).Region))
            {
                context.FillRectangle(s_paper, square.Inflate(1));
                context.FillRectangle(s_square, square);
            }
        }

        if (Outline is { } outline)
        {
            var (place, region) = PlaceOf(outline);
            using (context.PushClip(region))
            {
                context.DrawRectangle(null, s_chosenEdge, place.Deflate(1));
            }
        }
    }

    /// <summary>What is dragged at the square or the edge of the selection.</summary>
    /// <param name="grab">The cell of the source that the pointer holds.</param>
    /// <param name="start">Where it was pressed.</param>
    private sealed class Handle(bool isFill, CellRange source, CellRef grab, Point start)
    {
        public bool IsFill { get; } = isFill;

        public CellRange Source { get; } = source;

        public CellRef Grab { get; } = grab;

        public Point Start { get; } = start;

        public CellRange? Target { get; set; }

        public bool IsCopy { get; set; }

        /// <summary>Whether it is a double click if it goes nowhere.</summary>
        public bool IsSecondClick { get; set; }

        /// <summary>Whether the pointer went far enough. A drag that comes back is no click.</summary>
        public bool IsUnderWay { get; set; }
    }
}
