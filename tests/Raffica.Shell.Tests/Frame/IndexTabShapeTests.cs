using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The one clipped-corner geometry of the index tabs and the current chip (milestone 1.3.2).</summary>
public sealed class IndexTabShapeTests
{
    [Fact]
    public void TheOutlineOfATopTab()
    {
        var size = new Size(80, 29);

        var fill = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Fill));
        Assert.True(fill.IsClosed);
        Assert.Equal([new Point(0, 0), new Point(70, 0), new Point(80, 10), new Point(80, 29), new Point(0, 29)], Points(fill));

        var edge = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Edge));
        Assert.False(edge.IsClosed);
        Assert.Equal([new Point(0, 29), new Point(0, 0), new Point(70, 0), new Point(80, 10), new Point(80, 29)], Points(edge));

        var top = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Top));
        Assert.False(top.IsClosed);
        Assert.Equal([new Point(0, 1), new Point(70, 1)], Points(top));
    }

    [Fact]
    public void AClipWiderThanTheTabIsClampedToTheWidth()
    {
        var fill = Figure(IndexTabShape.Outline(new Size(6, 29), 10, IndexTabPart.Fill));

        Assert.Equal([new Point(0, 0), new Point(0, 0), new Point(6, 6), new Point(6, 29), new Point(0, 29)], Points(fill));
    }

    [Fact]
    public void TheShapeDefaultsToAClipOfTen()
    {
        var shape = new IndexTabShape();

        Assert.Equal(10, shape.Clip);
        Assert.Equal(IndexTabPart.Fill, shape.Part);
    }

    [AvaloniaFact]
    public void ARenderedShapeUsesItsBoundsClipAndPart()
    {
        var shape = new IndexTabShape { Clip = 4, Part = IndexTabPart.Edge };
        var host = new Border { Width = 40, Height = 20, Child = shape };
        host.Measure(new Size(100, 100));
        host.Arrange(new Rect(0, 0, 40, 20));

        var figure = Figure(shape.DefiningGeometry!);
        Assert.Equal([new Point(0, 20), new Point(0, 0), new Point(36, 0), new Point(40, 4), new Point(40, 20)], Points(figure));
    }

    [Fact]
    public void TheOutlineOfASideTab()
    {
        var size = new Size(25, 100);

        var leftFill = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Fill, IndexTabSide.Left));
        Assert.True(leftFill.IsClosed);
        Assert.Equal([new Point(10, 0), new Point(25, 0), new Point(25, 100), new Point(0, 100), new Point(0, 10)], Points(leftFill));

        var leftEdge = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Edge, IndexTabSide.Left));
        Assert.False(leftEdge.IsClosed);
        Assert.Equal([new Point(25, 100), new Point(0, 100), new Point(0, 10), new Point(10, 0), new Point(25, 0)], Points(leftEdge));

        var leftTop = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Top, IndexTabSide.Left));
        Assert.False(leftTop.IsClosed);
        Assert.Equal([new Point(1, 10), new Point(1, 100)], Points(leftTop));

        var rightFill = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Fill, IndexTabSide.Right));
        Assert.True(rightFill.IsClosed);
        Assert.Equal([new Point(0, 0), new Point(15, 0), new Point(25, 10), new Point(25, 100), new Point(0, 100)], Points(rightFill));

        var rightEdge = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Edge, IndexTabSide.Right));
        Assert.False(rightEdge.IsClosed);
        Assert.Equal([new Point(0, 0), new Point(15, 0), new Point(25, 10), new Point(25, 100), new Point(0, 100)], Points(rightEdge));

        var rightTop = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Top, IndexTabSide.Right));
        Assert.False(rightTop.IsClosed);
        Assert.Equal([new Point(24, 10), new Point(24, 100)], Points(rightTop));
    }

    [Fact]
    public void TheOutlineOfABottomTabIsThatOfATopTabUpsideDown()
    {
        var size = new Size(80, 29);

        var fill = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Fill, IndexTabSide.Bottom));
        Assert.True(fill.IsClosed);
        Assert.Equal([new Point(0, 29), new Point(70, 29), new Point(80, 19), new Point(80, 0), new Point(0, 0)], Points(fill));

        var edge = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Edge, IndexTabSide.Bottom));
        Assert.False(edge.IsClosed);
        Assert.Equal([new Point(0, 0), new Point(0, 29), new Point(70, 29), new Point(80, 19), new Point(80, 0)], Points(edge));

        var line = Figure(IndexTabShape.Outline(size, 10, IndexTabPart.Top, IndexTabSide.Bottom));
        Assert.Equal([new Point(0, 28), new Point(70, 28)], Points(line));
    }

    [Fact]
    public void TheSideDefaultsToTop()
    {
        Assert.Equal(IndexTabSide.Top, new IndexTabShape().Side);
    }

    [AvaloniaFact]
    public void ARenderedSideShapeFollowsItsSide()
    {
        var shape = new IndexTabShape { Clip = 4, Part = IndexTabPart.Fill, Side = IndexTabSide.Left };
        var host = new Border { Width = 25, Height = 40, Child = shape };
        host.Measure(new Size(100, 100));
        host.Arrange(new Rect(0, 0, 25, 40));

        var figure = Figure(shape.DefiningGeometry!);
        Assert.Equal([new Point(4, 0), new Point(25, 0), new Point(25, 40), new Point(0, 40), new Point(0, 4)], Points(figure));
    }

    private static PathFigure Figure(Geometry geometry) => Assert.Single(Assert.IsType<PathGeometry>(geometry).Figures!);

    private static IReadOnlyList<Point> Points(PathFigure figure) =>
        [figure.StartPoint, .. figure.Segments!.Cast<LineSegment>().Select(s => s.Point)];
}
