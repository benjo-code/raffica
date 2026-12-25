using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.SheetsApp.Tests.Grid;

/// <summary>What a screen reader hears of a move.</summary>
public sealed class CellAnnouncerTests
{
    private static string Describe(SheetKit kit, GridSelection after, GridSelection? before = null, bool hasFormula = false, int loadedRows = int.MaxValue)
    {
        var scene = kit.Scene(loadedRows);
        return CellAnnouncer.Describe(scene.Sheet, scene.Styles, before ?? GridSelection.At(SheetKit.Cell("Z99")), after, hasFormula);
    }

    private static GridSelection At(string cell) => GridSelection.At(SheetKit.Cell(cell));

    private static GridSelection Of(string range, string? input = null, params string[] others)
    {
        var (first, last) = SheetKit.Range(range);
        return new GridSelection(last, first, [.. others.Select(SheetKit.Range)]) { Start = SheetKit.Cell(input ?? first.ToString()) };
    }

    private static SheetKit Kit()
    {
        var kit = new SheetKit()
            .Set("B2", 1234.5).Format("B2", 4)
            .Set("B3", 46381).Format("B3", 15)
            .Set("B4", 0.125).Format("B4", 9)
            .Set("B5", CellValue.Str("one\ntwo"))
            .Set("B6", CellValue.Err(CellError.Div0));
        kit.Sheet.Merges.Add(SheetKit.Range("D1:E2"));
        return kit;
    }

    [Theory]
    [InlineData("B2", false, "B2, 1,234.50")]
    [InlineData("B2", true, "B2, 1,234.50, formula")]
    [InlineData("B3", false, "B3, 25-Dec-26, date")]
    [InlineData("B4", true, "B4, 13%, formula, percentage")]
    [InlineData("B5", false, "B5, one two")]
    [InlineData("B6", false, "B6, #DIV/0!")]
    [InlineData("C7", false, "C7, empty")]
    public void ACellIsItsAddressItsValueAndItsKind(string cell, bool hasFormula, string expected) => Assert.Equal(expected, Describe(Kit(), At(cell), hasFormula: hasFormula));

    [Fact]
    public void ARangeIsItsCornersAndItsSize()
    {
        var kit = Kit();
        Assert.Equal("A1 to C5, 5 rows, 3 columns", Describe(kit, Of("A1:C5")));
        Assert.Equal("A1 to A2, 2 rows, 1 column", Describe(kit, Of("A1:A2")));
        Assert.Equal("A1 to XFD1, 1 row, 16,384 columns", Describe(kit, Of("A1:XFD1")));
        Assert.Equal("A1 to A2, 2 rows, 1 column, 3 ranges selected", Describe(kit, Of("A1:A2", null, "C1", "D7:E9")));
        Assert.Equal("B5, one two, 2 ranges selected", Describe(kit, Of("B5:B5", null, "C1")));

        // A merge is one cell.
        Assert.Equal("D1, empty", Describe(kit, Of("D1:E2")));

        // Enter and Tab move the input inside the range that is selected.
        Assert.Equal("B3, 25-Dec-26, date", Describe(kit, Of("B2:B4", "B3"), Of("B2:B4", "B2")));
        Assert.Equal("B2 to B4, 3 rows, 1 column", Describe(kit, Of("B2:B4", "B3"), Of("B2:B5", "B3")));
    }

    [Fact]
    public void ACellThatIsNotReadYetIsLoadingAndNeverEmpty()
    {
        var kit = Kit();
        Assert.Equal("C7, loading", Describe(kit, At("C7"), loadedRows: 6));
        Assert.Equal("C6, empty", Describe(kit, At("C6"), loadedRows: 6));
    }

    // "Empty" would be wrong: the cell holds something, and only its picture is empty.
    [Fact]
    public void ACellThatShowsNothingIsNotCalledEmpty()
    {
        var kit = Kit().Set("A1", CellValue.Str("   ")).Set("A2", CellValue.Str(string.Empty)).Set("A3", 5).Format("A3", ";;;")
            .Set("A4", CellValue.Str(new string(' ', 600) + "end")).Set("A5", 0.5).Format("A5", "[<1]0%;0").Set("A6", 5).Format("A6", "[<1]0%;0");
        Assert.Equal("A1, shows nothing", Describe(kit, At("A1")));
        Assert.Equal("A2, shows nothing, formula", Describe(kit, At("A2"), hasFormula: true));
        Assert.Equal("A3, shows nothing", Describe(kit, At("A3")));
        Assert.Equal("A4, end", Describe(kit, At("A4")));
        Assert.Equal("C9, shows nothing, formula", Describe(kit, At("C9"), hasFormula: true));
        Assert.Equal("C9, empty", Describe(kit, At("C9")));

        // The kind is that of this number.
        Assert.Equal("A5, 50%, percentage", Describe(kit, At("A5")));
        Assert.Equal("A6, 5", Describe(kit, At("A6")));
    }

    [Fact]
    public void ALongTextIsCutBetweenCharacters()
    {
        var kit = new SheetKit();
        for (var first = 0; first < 2; first++)
        {
            kit.Set("A1", CellValue.Str(new string('x', first) + string.Concat(Enumerable.Repeat("😀", 5_000))));
            var said = Describe(kit, At("A1"), hasFormula: true);
            Assert.InRange(said.Length, CellAnnouncer.MaxLength - 1, CellAnnouncer.MaxLength);
            Assert.StartsWith("A1, ", said, StringComparison.Ordinal);
            Assert.EndsWith("😀, formula", said, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ItSpeaksGerman()
    {
        TestCulture.Use("de");
        var kit = Kit();
        Assert.Equal("B4, 13%, Formel, Prozent", Describe(kit, At("B4"), hasFormula: true));
        Assert.Equal("A1 bis C5, 5 Zeilen, 3 Spalten", Describe(kit, Of("A1:C5")));
        Assert.Equal("C7, leer", Describe(kit, At("C7")));
    }

    // ---- the view ----

    [AvaloniaFact]
    public void AMoveIsAnnouncedOnce()
    {
        using var grid = new GridWindow(Kit().Fill(50).Scene());
        grid.View.Announcer.FirstDelay = TimeSpan.Zero;
        Assert.False(grid.View.Announcer.Exists);
        grid.Press(PhysicalKey.ArrowDown);
        Assert.Equal((1, "A2, 2"), (grid.View.Announcer.Count, grid.View.Announcer.RegionText));
        grid.Click(grid.At("B2"));
        Assert.Equal((2, "B2, 1,234.50"), (grid.View.Announcer.Count, grid.View.Announcer.Last));
        grid.Press(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
        Assert.Equal((3, "B1 to B2, 2 rows, 1 column"), (grid.View.Announcer.Count, grid.View.Announcer.Last));
        grid.View.GoTo(SheetKit.Range("A40"));
        Assert.Equal((4, "A40, 40"), (grid.View.Announcer.Count, grid.View.Announcer.Last));

        // Who asks for the place he is at hears it.
        grid.View.GoTo(SheetKit.Range("A40"));
        Assert.Equal(5, grid.View.Announcer.Count);

        // A key that goes no further is no move.
        grid.View.GoTo(SheetKit.Range("A1"));
        grid.Press(PhysicalKey.ArrowUp);
        Assert.Equal(6, grid.View.Announcer.Count);
    }

    // The cells on the way are not said: the press is one move and the range it ends with another.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADragSaysTheCellItBeginsInAndTheRangeItEndsWith(bool isEscaped)
    {
        using var grid = new GridWindow(Kit().Fill(50).Scene());
        grid.Window.MouseDown(grid.At("A3"), MouseButton.Left);
        Assert.Equal((1, "A3, 3"), (grid.View.Announcer.Count, grid.View.Announcer.Last));
        for (var row = 4; row < 10; row++)
        {
            grid.DragTo(grid.At($"B{row}"));
        }

        Assert.Equal(1, grid.View.Announcer.Count);
        if (isEscaped)
        {
            grid.Press(PhysicalKey.Escape);
        }

        grid.Window.MouseUp(grid.At("B9"), MouseButton.Left);
        Assert.Equal((2, "A3 to B9, 7 rows, 2 columns"), (grid.View.Announcer.Count, grid.View.Announcer.Last));
    }

    [AvaloniaFact]
    public void ADragWhosePointerIsTakenAwaySaysItsRange()
    {
        using var grid = new GridWindow(Kit().Fill(50).Scene());
        IPointer? pointer = null;
        grid.View.AddHandler(InputElement.PointerMovedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
        grid.Window.MouseDown(grid.At("A3"), MouseButton.Left);
        grid.DragTo(grid.At("B9"));
        Assert.Equal(1, grid.View.Announcer.Count);
        pointer!.Capture(null);
        Assert.False(grid.View.IsDragging);
        Assert.Equal((2, "A3 to B9, 7 rows, 2 columns"), (grid.View.Announcer.Count, grid.View.Announcer.Last));
        grid.Window.MouseUp(grid.At("B9"), MouseButton.Left);
        Assert.Equal(2, grid.View.Announcer.Count);
    }

    [AvaloniaFact]
    public void ScrollingAnnouncesNothing()
    {
        var kit = Kit().Fill(500);
        using var grid = new GridWindow(kit.Scene(300));
        grid.View.ScrollBy(0, 900);
        grid.View.ZoomTo(150);
        grid.Window.MouseWheel(new Point(100, 100), new Vector(0, -3));
        grid.View.Update(kit.Scene());
        grid.View.Show(kit.Scene(), new GridPosition(At("B3"), 0, 0, 100));
        grid.View.Clear();
        grid.View.Show(kit.Scene(), null);
        grid.Render();
        Assert.Equal((0, false), (grid.View.Announcer.Count, grid.View.Announcer.Exists));
        Assert.DoesNotContain(ControlAutomationPeer.CreatePeerForElement(grid.View).GetChildren(), c => c.GetAutomationControlType() == AutomationControlType.Text);
    }

    [AvaloniaFact]
    public async Task TheRegionIsThereForAReaderAndInNobodysWay()
    {
        using var grid = new GridWindow(Kit().Fill(50).Scene());
        var peer = ControlAutomationPeer.CreatePeerForElement(grid.View);
        var changes = 0;
        peer.ChildrenChanged += (_, _) => changes++;
        grid.Press(PhysicalKey.ArrowDown);
        grid.Render();
        Assert.Equal(1, changes);
        var region = grid.View.GetVisualChildren().OfType<TextBlock>().Single();
        Assert.Equal((new Size(1, 1), AutomationLiveSetting.Assertive), (region.Bounds.Size, AutomationProperties.GetLiveSetting(region)));
        Assert.Contains(peer.GetChildren(), c => c.GetAutomationControlType() == AutomationControlType.Text);
        Assert.True(peer.IsControlElement());

        // The first word waits until the reader has found the region; the newest one is said then.
        Assert.Null(grid.View.Announcer.RegionText);
        grid.Press(PhysicalKey.ArrowDown);
        await WindowFixture.WaitAsync(() => grid.View.Announcer.RegionText is not null);
        Assert.Equal(("A3, 3", 1), (grid.View.Announcer.RegionText, grid.View.Announcer.Speaks));
    }
}
