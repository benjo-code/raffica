using Avalonia;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace Raffica.Shell.Frame;

/// <summary>Which line of the index tab outline a <see cref="IndexTabShape"/> draws.</summary>
public enum IndexTabPart
{
    /// <summary>The closed outline, for the sheet fill.</summary>
    Fill,

    /// <summary>The open outline: left, top, clipped corner and right side, no bottom side, for the sheet edge.</summary>
    Edge,

    /// <summary>The straight outer side only, one pixel in, for the 2 px accent line (a 2 px stroke centred on it covers the two outermost pixel rows or columns). On a top tab that is the top side.</summary>
    Top,
}

/// <summary>The side an index tab hangs from: its cut corner and its open side follow it.</summary>
public enum IndexTabSide
{
    /// <summary>A tab of the tab row: the top right corner is cut and the bottom is open.</summary>
    Top,

    /// <summary>A side tab of the left index: the top left corner is cut and the right side is open.</summary>
    Left,

    /// <summary>A side tab of the right index: the top right corner is cut and the left side is open.</summary>
    Right,

    /// <summary>A tab below what it belongs to (a sheet tab): a top tab upside down, with the bottom right corner cut and the top open.</summary>
    Bottom,
}

/// <summary>
/// The clipped-corner outline of an index tab (a command tab of the ribbon, the current chip of the title bar, a side tab of a side index), one
/// geometry for every user (spec 7): the top right corner is cut by <see cref="Clip"/> pixels, the other corners are square and the bottom is open in the
/// <see cref="IndexTabPart.Edge"/> part, so the tab joins the band beneath it. A side tab (<see cref="Side"/>) is the same outline stood on its side: the
/// top corner at the window edge is cut and the side towards the pane is open. A bottom tab is the outline upside down. The colours and the stroke are the caller's.
/// </summary>
public sealed class IndexTabShape : Shape
{
    /// <summary>The size of the cut corner in pixels (<c>Raffica.Size.IndexClip</c>), clamped to the width of the shape. It hides <c>Visual.Clip</c> (the clip geometry) on purpose.</summary>
    public static new readonly StyledProperty<double> ClipProperty =
        AvaloniaProperty.Register<IndexTabShape, double>(nameof(Clip), 10);

    /// <summary>The line this shape draws.</summary>
    public static readonly StyledProperty<IndexTabPart> PartProperty =
        AvaloniaProperty.Register<IndexTabShape, IndexTabPart>(nameof(Part));

    /// <summary>The side the tab hangs from; a top tab by default.</summary>
    public static readonly StyledProperty<IndexTabSide> SideProperty =
        AvaloniaProperty.Register<IndexTabShape, IndexTabSide>(nameof(Side));

    static IndexTabShape()
    {
        AffectsGeometry<IndexTabShape>(ClipProperty, PartProperty, SideProperty);
    }

    /// <summary>The size of the cut corner in pixels.</summary>
    public new double Clip
    {
        get => GetValue(ClipProperty);
        set => SetValue(ClipProperty, value);
    }

    /// <summary>The line this shape draws.</summary>
    public IndexTabPart Part
    {
        get => GetValue(PartProperty);
        set => SetValue(PartProperty, value);
    }

    /// <summary>The side the tab hangs from.</summary>
    public IndexTabSide Side
    {
        get => GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    /// <summary>
    /// The outline of a tab of the given size. A clip wider than the tab is clamped to the width (a side tab: also to its height), a negative
    /// one to 0. On a side tab <see cref="IndexTabPart.Top"/> is the straight outer side, from the end of the cut to the bottom.
    /// </summary>
    public static Geometry Outline(Size size, double clip, IndexTabPart part, IndexTabSide side = IndexTabSide.Top)
    {
        var width = size.Width;
        var height = size.Height;
        var isSideTab = side is IndexTabSide.Left or IndexTabSide.Right;
        var cut = Math.Clamp(clip, 0, isSideTab ? Math.Min(width, height) : width);

        if (isSideTab)
        {
            return SideOutline(width, height, cut, part, side == IndexTabSide.Left);
        }

        var figure = new PathFigure { IsFilled = part == IndexTabPart.Fill, IsClosed = part == IndexTabPart.Fill };
        switch (part)
        {
            case IndexTabPart.Fill:
                figure.StartPoint = At(0, 0);
                AddLines(figure, At(width - cut, 0), At(width, cut), At(width, height), At(0, height));
                break;
            case IndexTabPart.Edge:
                figure.StartPoint = At(0, height);
                AddLines(figure, At(0, 0), At(width - cut, 0), At(width, cut), At(width, height));
                break;
            default:
                figure.StartPoint = At(0, 1);
                AddLines(figure, At(width - cut, 1));
                break;
        }

        var geometry = new PathGeometry();
        geometry.Figures!.Add(figure);
        return geometry;

        // A bottom tab is a top tab upside down.
        Point At(double x, double y) => new(x, side == IndexTabSide.Bottom ? height - y : y);
    }

    /// <inheritdoc />
    protected override Geometry CreateDefiningGeometry() => Outline(Bounds.Size, Clip, Part, Side);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
        {
            InvalidateGeometry();
        }
    }

    private static PathGeometry SideOutline(double width, double height, double cut, IndexTabPart part, bool left)
    {
        var figure = new PathFigure { IsFilled = part == IndexTabPart.Fill, IsClosed = part == IndexTabPart.Fill };
        switch (part)
        {
            case IndexTabPart.Fill when left:
                figure.StartPoint = new Point(cut, 0);
                AddLines(figure, new Point(width, 0), new Point(width, height), new Point(0, height), new Point(0, cut));
                break;
            case IndexTabPart.Edge when left:
                figure.StartPoint = new Point(width, height);
                AddLines(figure, new Point(0, height), new Point(0, cut), new Point(cut, 0), new Point(width, 0));
                break;
            case IndexTabPart.Top when left:
                figure.StartPoint = new Point(1, cut);
                AddLines(figure, new Point(1, height));
                break;
            case IndexTabPart.Top:
                figure.StartPoint = new Point(width - 1, cut);
                AddLines(figure, new Point(width - 1, height));
                break;
            default:
                // The fill and the open edge of a right tab run through the same points; only the fill closes.
                figure.StartPoint = new Point(0, 0);
                AddLines(figure, new Point(width - cut, 0), new Point(width, cut), new Point(width, height), new Point(0, height));
                break;
        }

        var geometry = new PathGeometry();
        geometry.Figures!.Add(figure);
        return geometry;
    }

    private static void AddLines(PathFigure figure, params Point[] points)
    {
        foreach (var point in points)
        {
            figure.Segments!.Add(new LineSegment { Point = point });
        }
    }
}
