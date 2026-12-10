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

    /// <summary>The straight top side only, one pixel in, for the 2 px accent line (a 2 px stroke centred on it covers rows 0 and 1).</summary>
    Top,
}

/// <summary>
/// The clipped-corner outline of an index tab (a command tab of the ribbon, the current chip of the title bar), one geometry for every
/// user (spec 7): the top right corner is cut by <see cref="Clip"/> pixels, the other corners are square and the bottom is open in the
/// <see cref="IndexTabPart.Edge"/> part, so the tab joins the band beneath it. The colours and the stroke are the caller's.
/// </summary>
public sealed class IndexTabShape : Shape
{
    /// <summary>The size of the cut corner in pixels (<c>Raffica.Size.IndexClip</c>), clamped to the width of the shape. It hides <c>Visual.Clip</c> (the clip geometry) on purpose.</summary>
    public static new readonly StyledProperty<double> ClipProperty =
        AvaloniaProperty.Register<IndexTabShape, double>(nameof(Clip), 10);

    /// <summary>The line this shape draws.</summary>
    public static readonly StyledProperty<IndexTabPart> PartProperty =
        AvaloniaProperty.Register<IndexTabShape, IndexTabPart>(nameof(Part));

    static IndexTabShape()
    {
        AffectsGeometry<IndexTabShape>(ClipProperty, PartProperty);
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

    /// <summary>The outline of a tab of the given size. A clip wider than the tab is clamped to the width, a negative one to 0.</summary>
    public static Geometry Outline(Size size, double clip, IndexTabPart part)
    {
        var width = size.Width;
        var height = size.Height;
        var cut = Math.Clamp(clip, 0, width);

        var figure = new PathFigure { IsFilled = part == IndexTabPart.Fill, IsClosed = part == IndexTabPart.Fill };
        switch (part)
        {
            case IndexTabPart.Fill:
                figure.StartPoint = new Point(0, 0);
                AddLines(figure, new Point(width - cut, 0), new Point(width, cut), new Point(width, height), new Point(0, height));
                break;
            case IndexTabPart.Edge:
                figure.StartPoint = new Point(0, height);
                AddLines(figure, new Point(0, 0), new Point(width - cut, 0), new Point(width, cut), new Point(width, height));
                break;
            default:
                figure.StartPoint = new Point(0, 1);
                AddLines(figure, new Point(width - cut, 1));
                break;
        }

        var geometry = new PathGeometry();
        geometry.Figures!.Add(figure);
        return geometry;
    }

    /// <inheritdoc />
    protected override Geometry CreateDefiningGeometry() => Outline(Bounds.Size, Clip, Part);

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

    private static void AddLines(PathFigure figure, params Point[] points)
    {
        foreach (var point in points)
        {
            figure.Segments!.Add(new LineSegment { Point = point });
        }
    }
}
