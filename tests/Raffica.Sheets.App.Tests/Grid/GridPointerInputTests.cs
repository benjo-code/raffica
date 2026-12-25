using System.Collections;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Xunit;
using static Raffica.SheetsApp.Tests.Grid.SheetKit;

namespace Raffica.SheetsApp.Tests.Grid;

public sealed class GridPointerInputTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void APressSelectsWhatIsUnderThePointer(bool macOs)
    {
        var kit = new SheetKit().Fill(300);
        kit.Sheet.Merges.Add(Range("B5:C6"));
        using var grid = new GridWindow(kit.Scene(), macOs);
        var selections = 0;
        grid.View.SelectionChanged += () => selections++;

        grid.Click(grid.At("D3"));
        Assert.Equal((GridSelection.At(Cell("D3")).Primary, 1), (grid.Selection.Primary, selections));
        grid.Click(grid.At("F8"), RawInputModifiers.Shift);
        Assert.Equal(Range("D3:F8"), grid.Selection.Primary);
        grid.Click(grid.At("A1"), grid.Command);
        Assert.Equal((Range("A1"), Range("D3:F8")), (grid.Selection.Primary, Assert.Single(grid.Selection.Others)));
        grid.Click(grid.At("C6"));
        Assert.Equal((Range("B5:C6"), 0), (grid.Selection.Primary, grid.Selection.Others.Count));
        grid.Click(grid.Column(3));
        Assert.Equal(Range("D1:D1048576"), grid.Selection.Primary);
        grid.Click(grid.Row(6));
        Assert.Equal(Range("A7:XFD7"), grid.Selection.Primary);
        grid.Click(new Point(4, 4));
        Assert.Equal(Range("A1:XFD1048576"), grid.Selection.Primary);
        Assert.Equal((0.0, 0.0), grid.Scroll);

        // Neither the right button nor the bars beside the sheet select anything.
        var before = grid.Selection;
        grid.Window.MouseDown(grid.At("D3"), MouseButton.Right);
        grid.Window.MouseUp(grid.At("D3"), MouseButton.Right);
        grid.Click(new Point(grid.View.Bounds.Width - 4, 200));
        grid.Click(new Point(grid.View.Bounds.Width - 4, grid.View.Bounds.Height - 4));
        Assert.Same(before, grid.Selection);
        Assert.False(grid.View.IsDragging);
    }

    [AvaloniaFact]
    public void APressScrollsOnlyAsFarAsItsCellIsCutOff()
    {
        using var grid = new GridWindow(new SheetKit().Fill(300).Set("AZ300", 1).Scene());
        grid.View.ScrollBy(0, 10);
        var cut = grid.WholeRows()[^1] + 1;
        var cell = new CellRef(cut, 0).ToString();

        // The pointer rests over the next row afterwards, and that is no drag.
        var point = grid.At(cell, y: 0.1);
        grid.Window.MouseDown(point, MouseButton.Left);
        Assert.InRange(grid.Scroll.Y, 11, 10 + Row);
        Assert.True(grid.IsWhole(cell));
        grid.DragTo(new Point(point.X + 1, point.Y));
        grid.Window.MouseUp(new Point(point.X + 1, point.Y), MouseButton.Left);
        Assert.Equal(Range(cell), grid.Selection.Primary);

        // Whole columns and rows are never brought into view, and what was selected before is not either.
        grid.View.ScrollBy(30, 5);
        var place = grid.Scroll;
        grid.Click(grid.Column(0, 0.9));
        Assert.Equal((Range("A1:A1048576"), place), (grid.Selection.Primary, grid.Scroll));
        grid.Click(grid.Row(grid.WholeRows()[0] - 1, 0.9));
        Assert.Equal(place, grid.Scroll);
        grid.Click(grid.At(new CellRef(grid.WholeRows()[3], 2).ToString()), RawInputModifiers.Control);
        Assert.Equal(place, grid.Scroll);
    }

    // The merge is a cell higher than the view, or cut by its edge: only the row and the column under the pointer count.
    [AvaloniaFact]
    public void APressOnAMergeShowsOnlyWhatIsUnderThePointer()
    {
        var kit = new SheetKit().Fill(300).Set("BA300", 1);
        kit.Sheet.Merges.Add(Range("B10:C60"));
        kit.Sheet.Merges.Add(Range("F70:P71"));
        using var grid = new GridWindow(kit.Scene());
        grid.View.ScrollBy(0, 1_000);
        grid.Click(grid.At("B55"));
        Assert.Equal((Range("B10:C60"), (0.0, 1_000.0)), (grid.Selection.Primary, grid.Scroll));
        grid.Click(grid.At("A56"));
        grid.Click(grid.At("C55"), RawInputModifiers.Shift);
        Assert.Equal((Range("A10:C60"), (0.0, 1_000.0)), (grid.Selection.Primary, grid.Scroll));

        // Nor does the end of a drag go to the corner of the selection.
        grid.Window.MouseDown(grid.At("A55"), MouseButton.Left);
        grid.DragTo(grid.At("B56"));
        grid.Window.MouseUp(grid.At("B56"), MouseButton.Left);
        Assert.Equal((Range("A10:C60"), (0.0, 1_000.0)), (grid.Selection.Primary, grid.Scroll));

        // A column of the merge that is whole scrolls nothing, the one that is cut as far as it is cut.
        grid.Click(grid.At("G70"));
        Assert.Equal((Range("F70:P71"), (0.0, 1_000.0)), (grid.Selection.Primary, grid.Scroll));
        var headers = grid.Frame.Regions.Single(r => r.Kind == RegionKind.ColumnHeaders);
        var cut = headers.Cells.Single(b => b.Bounds.Left < headers.Clip.Right && b.Bounds.Right > headers.Clip.Right);
        grid.Click(new Point(cut.Bounds.Left + 5, grid.Row(69).Y));
        Assert.Equal((cut.Bounds.Right - headers.Clip.Right, 1_000.0), grid.Scroll);
    }

    [AvaloniaFact]
    public void ARowHigherThanTheViewStaysWhereItIsPressed()
    {
        using var grid = new GridWindow(new SheetKit().Fill(300).Height(5, 400).Scene(), height: 300);
        grid.Click(grid.At("B6", y: 0.1));
        Assert.Equal((Cell("B6"), (0.0, 0.0)), (grid.Selection.Active, grid.Scroll));
        grid.View.ScrollBy(0, 300);
        grid.Click(grid.At("B6", y: 0.8));
        Assert.Equal((0.0, 300.0), grid.Scroll);
    }

    // The edge of a header is for dragging its size, which this version cannot do.
    [AvaloniaTheory]
    [InlineData(0.02)]
    [InlineData(0.1)]
    [InlineData(0.19)]
    [InlineData(0.97)]
    public void AHeaderIsTakenOverAllOfItsLength(double at)
    {
        var kit = new SheetKit().Fill(300);
        for (var row = 10; row < 15; row++)
        {
            kit.Height(row, 15, isHidden: true);
        }

        using var grid = new GridWindow(kit.Scene());
        grid.Click(grid.Row(6, at));
        Assert.Equal(Range("A7:XFD7"), grid.Selection.Primary);
        grid.Click(grid.Column(3, at));
        Assert.Equal(Range("D1:D1048576"), grid.Selection.Primary);

        // On both sides of hidden rows.
        grid.Click(grid.Row(15, at));
        Assert.Equal(Range("A16:XFD16"), grid.Selection.Primary);
        grid.Click(grid.Row(9, at));
        Assert.Equal(Range("A10:XFD10"), grid.Selection.Primary);

        grid.Window.MouseDown(grid.Row(2, at), MouseButton.Left);
        grid.DragTo(grid.Row(8, at));
        grid.Window.MouseUp(grid.Row(8, at), MouseButton.Left);
        Assert.Equal(Range("A3:XFD9"), grid.Selection.Primary);
        grid.Window.MouseDown(grid.Column(5, at), MouseButton.Left);
        grid.DragTo(grid.Column(2, at));
        grid.Window.MouseUp(grid.Column(2, at), MouseButton.Left);
        Assert.Equal(Range("C1:F1048576"), grid.Selection.Primary);
    }

    [AvaloniaFact]
    public void APressBeforeTheFirstPictureOfASheetFindsItsCell()
    {
        using var grid = new GridWindow(new SheetKit().Fill(100).Scene());
        var point = grid.At("B4");
        var other = new SheetKit().Fill(3_000);
        other.Sheet.View = other.Sheet.View with { ScrollStart = Cell("A11") };
        grid.View.Show(other.Scene(), null);
        Assert.Null(grid.View.LastFrame);

        grid.View.PressAt(point, KeyModifiers.None);
        Assert.Equal(Cell("B14"), grid.Selection.Active);

        // And without a sheet there is nothing to press on.
        grid.View.Clear();
        grid.Click(point);
        Assert.Equal(GridSelection.At(default), grid.Selection);
    }

    // Drags.

    [AvaloniaFact]
    public void ADragSelectsFromCellToCell()
    {
        using var grid = new GridWindow(new SheetKit().Fill(300).Scene());
        var (selections, to) = (0, grid.At("E9"));
        grid.View.SelectionChanged += () => selections++;
        grid.Window.MouseDown(grid.At("B3"), MouseButton.Left);
        Assert.True(grid.View.IsDragging);
        grid.DragTo(to);
        grid.DragTo(new Point(to.X + 2, to.Y + 2));
        Assert.Equal((Range("B3:E9"), Cell("B3"), 2), (grid.Selection.Primary, grid.Selection.Start, selections));
        grid.DragTo(grid.At("A2"));
        Assert.Equal(Range("A2:B3"), grid.Selection.Primary);
        grid.Window.MouseUp(grid.At("A2"), MouseButton.Left);
        Assert.False(grid.View.IsDragging);
        grid.DragTo(to);
        Assert.Equal(Range("A2:B3"), grid.Selection.Primary);
    }

    [AvaloniaFact]
    public void ADragOverTheEdgeScrollsAndExtends()
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Set("AZ3000", 1).Scene());

        // Every look at the rows runs the dispatcher, in which the timer would take steps of its own between two values that are compared.
        grid.View.DragScrollTime = TimeSpan.FromHours(1);
        var last = grid.WholeRows()[^1];
        var below = new Point(grid.At("B3").X, grid.View.Bounds.Height + 60);
        grid.Window.MouseDown(grid.At("B3"), MouseButton.Left);
        grid.DragTo(grid.At("B9"));
        Assert.False(grid.View.IsDragScrolling);
        grid.DragTo(below);
        Assert.True(grid.View.IsDragScrolling);
        Assert.InRange(grid.Selection.Primary.Last.Row, last, last + 1);

        for (var i = 0; i < 20; i++)
        {
            grid.View.DragTick();
        }

        Assert.True(grid.Scroll.Y > 20 * 8, $"{grid.Scroll.Y}");
        Assert.Equal(0, grid.Scroll.X);
        Assert.Equal(Range("B3").First, grid.Selection.Primary.First);
        Assert.InRange(grid.Selection.Primary.Last.Row, grid.WholeRows()[^1], grid.WholeRows()[^1] + 1);

        // Back inside it stands still, over the row numbers it goes back, and the corner is shown whole in the end.
        grid.DragTo(new Point(below.X, 200));
        Assert.False(grid.View.IsDragScrolling);
        grid.DragTo(new Point(grid.View.Bounds.Width + 40, below.Y));
        grid.View.DragTick();
        Assert.True(grid.Scroll.X > 0);
        grid.DragTo(new Point(3, 200));
        for (var i = 0; i < 20; i++)
        {
            grid.View.DragTick();
        }

        Assert.Equal((0.0, 0), (grid.Scroll.X, grid.Selection.Primary.First.Col));
        grid.DragTo(below);
        grid.Window.MouseUp(below, MouseButton.Left);
        Assert.Contains(grid.Selection.Primary.Last.Row, grid.WholeRows());
        var place = grid.Scroll;
        grid.View.DragTick();
        Assert.Equal((place, false), (grid.Scroll, grid.View.IsDragScrolling));
    }

    // The timer itself, once.
    [AvaloniaFact]
    public async Task ADragOverTheEdgeGoesOnWhileThePointerRests()
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Scene());
        grid.Window.MouseDown(grid.At("B3"), MouseButton.Left);
        grid.DragTo(new Point(100, grid.View.Bounds.Height + 60));
        await WindowFixture.WaitAsync(() => grid.Scroll.Y > 100);
        grid.Window.MouseUp(new Point(100, 200), MouseButton.Left);
        Assert.False(grid.View.IsDragScrolling);
    }

    public enum DragEnd
    {
        Release,
        Escape,
        LostCapture,
        Deactivation,
        AnotherSheet,
        NoSheet,
        Detach,
        Key,
    }

    [AvaloniaTheory]
    [InlineData(DragEnd.Release)]
    [InlineData(DragEnd.Escape)]
    [InlineData(DragEnd.LostCapture)]
    [InlineData(DragEnd.Deactivation)]
    [InlineData(DragEnd.AnotherSheet)]
    [InlineData(DragEnd.NoSheet)]
    [InlineData(DragEnd.Detach)]
    [InlineData(DragEnd.Key)]
    public void ADragEndsWhenTheCaptureIsLost(DragEnd end)
    {
        var kit = new SheetKit().Fill(3_000);
        using var grid = new GridWindow(kit.Scene());
        IPointer? pointer = null;
        grid.View.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Bubble, handledEventsToo: true);
        var outside = new Point(100, grid.View.Bounds.Height + 60);
        grid.Window.MouseDown(grid.At("B3"), MouseButton.Left);
        grid.DragTo(outside);
        Assert.Same(grid.View, pointer!.Captured);
        Assert.True(grid.View.IsDragScrolling);

        // Rows that were read meanwhile end nothing.
        grid.View.Update(kit.Scene());
        Assert.True(grid.View.IsDragScrolling);

        switch (end)
        {
            case DragEnd.Release: grid.Window.MouseUp(outside, MouseButton.Left); break;
            case DragEnd.Escape: grid.Press(PhysicalKey.Escape); break;
            case DragEnd.LostCapture: pointer.Capture(null); break;
            case DragEnd.Deactivation: grid.Deactivate(); break;
            case DragEnd.AnotherSheet: grid.View.Show(new SheetKit().Fill(400).Scene(), null); break;
            case DragEnd.NoSheet: grid.View.Clear(); break;
            case DragEnd.Detach: grid.Window.Content = null; break;
            case DragEnd.Key: grid.Press(PhysicalKey.ArrowRight); break;
        }

        Assert.Equal((false, false, null), (grid.View.IsDragging, grid.View.IsDragScrolling, pointer.Captured));
        var position = grid.View.Position;
        grid.View.DragTick();
        if (end != DragEnd.Detach)
        {
            grid.DragTo(new Point(300, 100));
        }

        Assert.Equal((position.Selection, position.ScrollY), (grid.Selection, grid.Scroll.Y));
    }

    // The right button that is still held is no drag.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADragEndsWithTheLeftButton(bool isReleaseSeen)
    {
        using var grid = new GridWindow(new SheetKit().Fill(300).Scene());
        grid.Window.MouseDown(grid.At("B3"), MouseButton.Left);
        grid.DragTo(grid.At("C5"));
        grid.Window.MouseDown(grid.At("C5"), MouseButton.Right, RawInputModifiers.LeftMouseButton);
        Assert.True(grid.View.IsDragging);
        if (isReleaseSeen)
        {
            grid.Window.MouseUp(grid.At("C5"), MouseButton.Left, RawInputModifiers.RightMouseButton);
            Assert.False(grid.View.IsDragging);
        }

        grid.Window.MouseMove(grid.At("E9"), RawInputModifiers.RightMouseButton);
        Assert.Equal((false, Range("B3:C5")), (grid.View.IsDragging, grid.Selection.Primary));
    }

    // The columns of the headers alone, as in Excel: the merge that reaches out of them is cut.
    [AvaloniaFact]
    public void ADragOnAHeaderStaysAmongTheHeaders()
    {
        var kit = new SheetKit().Fill(300);
        kit.Sheet.Merges.Add(Range("B5:F8"));
        using var grid = new GridWindow(kit.Scene());
        grid.Window.MouseDown(grid.Column(0), MouseButton.Left);
        grid.DragTo(grid.At("E6"));
        Assert.Equal(Range("A1:E1048576"), grid.Selection.Primary);
        grid.DragTo(new Point(grid.Column(6).X, grid.View.Bounds.Height + 50));
        Assert.Equal(Range("A1:G1048576"), grid.Selection.Primary);
        grid.View.DragTick();
        Assert.Equal((0.0, 0.0), grid.Scroll);
        grid.Window.MouseUp(grid.Column(6), MouseButton.Left);
        Assert.Equal((0.0, 0.0), grid.Scroll);

        grid.Window.MouseDown(grid.Row(1), MouseButton.Left);
        grid.DragTo(grid.At("E12"));
        Assert.Equal(Range("A2:XFD12"), grid.Selection.Primary);
        grid.DragTo(new Point(200, grid.View.Bounds.Height + 50));
        grid.View.DragTick();
        Assert.True(grid.Scroll.Y > 0);
        grid.Window.MouseUp(new Point(200, 100), MouseButton.Left);
    }

    [AvaloniaFact]
    public void ADragBehindTheLastCellStopsThere()
    {
        using var grid = new GridWindow(new SheetKit().Set("A1", 1).Scene(), height: 1_500);
        var end = grid.Frame.Regions.Single(r => r.Kind == RegionKind.RowHeaders).Cells[^1];
        Assert.True(end.Bounds.Bottom < 1_400);
        grid.Window.MouseDown(grid.At("B3"), MouseButton.Left);
        grid.DragTo(new Point(grid.At("C3").X, 1_450));
        Assert.Equal(new CellRange(Cell("B3"), new CellRef(end.Cell.Row, 2)), grid.Selection.Primary);
        grid.Window.MouseUp(new Point(100, 1_450), MouseButton.Left);
    }

    // Links.

    [AvaloniaFact]
    public void TheLinkOfACellIsFoundOnceTheSheetIsRead()
    {
        var kit = new SheetKit().Fill(300).Link("B2:C3", "https://example.org/").Link("E5", null, "A1");
        kit.Sheet.Merges.Add(Range("E5:F6"));
        using var grid = new GridWindow(kit.Scene(200));
        Assert.Null(grid.View.LinkAt(Cell("B2")));
        grid.View.Update(kit.Scene());
        Assert.Equal("https://example.org/", grid.View.LinkAt(Cell("C3"))?.Target);
        Assert.Equal("A1", grid.View.LinkAt(Cell("F6"))?.Location);
        Assert.Null(grid.View.LinkAt(Cell("D3")));
        grid.View.Clear();
        Assert.Null(grid.View.LinkAt(Cell("B2")));
    }

    // A sheet can have tens of thousands of links.
    [AvaloniaFact]
    public void TheLinksAreSearchedOnceForACell()
    {
        var links = new CountedLinks([new Hyperlink(Range("B2:B9"), "https://example.org/first", null, null, null), new Hyperlink(Range("B5"), "https://example.org/second", null, null, null)]);
        using var grid = new GridWindow(new SheetKit().Fill(300).Scene() with { Links = links });
        links.Searches = 0;
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("https://example.org/first", grid.View.LinkAt(Cell("B5"))?.Target);
        }

        Assert.Equal(1, links.Searches);
        Assert.Null(grid.View.LinkAt(Cell("C5")));
        Assert.Null(grid.View.LinkAt(Cell("C5")));
        Assert.Equal(2, links.Searches);

        // Another scene has links of its own.
        grid.View.Update(new SheetKit().Fill(300).Link("C5", null, "A1").Scene());
        Assert.Equal("A1", grid.View.LinkAt(Cell("C5"))?.Location);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheCommandKeyAloneFollowsALink(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Fill(300).Link("B2", "https://example.org/").Scene(), macOs);
        var asked = new List<Hyperlink>();
        grid.View.LinkRequested += asked.Add;
        grid.Click(grid.At("B2"));
        grid.Click(grid.At("B2"), grid.Command | RawInputModifiers.Shift);
        grid.Click(grid.At("B2"), grid.Command | RawInputModifiers.Alt);
        grid.Click(grid.At("B2"), macOs ? RawInputModifiers.Control : RawInputModifiers.Meta);
        grid.Click(grid.At("B3"), grid.Command);
        Assert.Empty(asked);

        // It selects nothing and begins no drag.
        var before = grid.Selection;
        grid.Window.MouseDown(grid.At("B2"), MouseButton.Left, grid.Command);
        Assert.Equal(("https://example.org/", false), (Assert.Single(asked).Target, grid.View.IsDragging));
        grid.Window.MouseUp(grid.At("B2"), MouseButton.Left, grid.Command);
        Assert.Same(before, grid.Selection);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHandShowsOverALinkWhileTheCommandKeyIsHeld(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Fill(300).Link("B2", "https://example.org/").Scene(), macOs);
        var key = macOs ? PhysicalKey.MetaLeft : PhysicalKey.ControlLeft;
        grid.Window.MouseMove(grid.At("C4"));
        grid.Window.MouseMove(grid.At("B2"));
        Assert.Equal((null, 0), (grid.View.CursorTypeNow, grid.View.LinkLookups));

        grid.Window.KeyPressQwerty(key, grid.Command);
        Assert.Equal(StandardCursorType.Hand, grid.View.CursorTypeNow);
        grid.Window.MouseMove(grid.At("C4"), grid.Command);
        Assert.Null(grid.View.CursorTypeNow);
        grid.Window.MouseMove(grid.At("B2"), grid.Command);
        Assert.Equal(StandardCursorType.Hand, grid.View.CursorTypeNow);
        grid.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Assert.Null(grid.View.CursorTypeNow);
        var looks = grid.View.LinkLookups;
        grid.Window.MouseMove(grid.At("B2", 0.6));
        Assert.Equal(looks, grid.View.LinkLookups);
    }

    // Names.

    [AvaloniaFact]
    public void TheGridAndItsBarsHaveNames()
    {
        TestCulture.Use("en");
        using var grid = new GridWindow(new SheetKit().Scene());
        Assert.True(grid.View.Focusable);
        Assert.Equal("Cells", Avalonia.Automation.AutomationProperties.GetName(grid.View));
        foreach (var (orientation, name) in new[] { (Orientation.Vertical, "Vertical scroll bar"), (Orientation.Horizontal, "Horizontal scroll bar") })
        {
            Assert.Equal(name, Avalonia.Automation.AutomationProperties.GetName(grid.View.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == orientation)));
        }
    }

    private sealed class CountedLinks(IReadOnlyList<Hyperlink> links) : IReadOnlyList<Hyperlink>
    {
        public int Searches { get; set; }

        public int Count => links.Count;

        public Hyperlink this[int index] => links[index];

        public IEnumerator<Hyperlink> GetEnumerator()
        {
            Searches++;
            return links.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
