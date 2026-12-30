using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.Grid.SheetKit;

namespace Raffica.SheetsApp.Tests.Grid;

public sealed class GridKeysTests
{
    private const KeyModifiers None = KeyModifiers.None;
    private const KeyModifiers Shift = KeyModifiers.Shift;
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers Alt = KeyModifiers.Alt;
    private const KeyModifiers Meta = KeyModifiers.Meta;

    private static readonly KeyModifiers[] s_modifiers = [.. Enumerable.Range(0, 16).Select(i => (KeyModifiers)i)];

    // The table.

    [Fact]
    public void EveryKeyHasItsMoveOnBothPlatforms()
    {
        foreach (var mac in new[] { false, true })
        {
            var command = mac ? Meta : Ctrl;
            (Key Key, NavigationKey Move)[] arrows =
            [
                (Key.Left, NavigationKey.Left), (Key.Right, NavigationKey.Right), (Key.Up, NavigationKey.Up), (Key.Down, NavigationKey.Down),
                (Key.Home, NavigationKey.Home), (Key.End, NavigationKey.End),
            ];
            foreach (var (key, move) in arrows)
            {
                Assert.Equal(new GridMove(move), GridKeys.For(key, None, mac));
                Assert.Equal(new GridMove(move, Shift: true), GridKeys.For(key, Shift, mac));
                Assert.Equal(new GridMove(move, Control: true), GridKeys.For(key, command, mac));
                Assert.Equal(new GridMove(move, Shift: true, Control: true), GridKeys.For(key, command | Shift, mac));
                Assert.Null(GridKeys.For(key, mac ? Ctrl : Meta, mac));
            }

            (Key Key, NavigationKey Move)[] others =
                [(Key.PageUp, NavigationKey.PageUp), (Key.PageDown, NavigationKey.PageDown), (Key.Enter, NavigationKey.Enter), (Key.Tab, NavigationKey.Tab)];
            foreach (var (key, move) in others)
            {
                Assert.Equal(new GridMove(move), GridKeys.For(key, None, mac));
                Assert.Equal(new GridMove(move, Shift: true), GridKeys.For(key, Shift, mac));

                // The other sheet, the other document, the other app.
                Assert.Null(GridKeys.For(key, Ctrl, mac));
                Assert.Null(GridKeys.For(key, Ctrl | Shift, mac));
                Assert.Null(GridKeys.For(key, Meta, mac));
            }

            // With the Ctrl key also on a Mac, where the command key and Space belong to the system.
            Assert.Equal(new GridMove(NavigationKey.SelectColumn), GridKeys.For(Key.Space, Ctrl, mac));
            Assert.Equal(new GridMove(NavigationKey.SelectRow), GridKeys.For(Key.Space, Shift, mac));
            Assert.Null(GridKeys.For(Key.Space, None, mac));
            Assert.Null(GridKeys.For(Key.Space, Meta, mac));
            Assert.Null(GridKeys.For(Key.F6, None, mac));
            Assert.Null(GridKeys.For(Key.Escape, None, mac));
        }
    }

    // AltGr arrives as Ctrl and Alt: the key types a character. Alt alone belongs to the key tips and to macOS.
    [Fact]
    public void NoKeyWithAltIsAMove()
    {
        foreach (var modifiers in s_modifiers.Where(m => m.HasFlag(Alt)))
        {
            Assert.All(Enum.GetValues<Key>(), key => Assert.Null(GridKeys.For(key, modifiers, macOs: false) ?? GridKeys.For(key, modifiers, macOs: true)));
        }
    }

    [Fact]
    public void EveryKeyOfTheMacKeepsAwayFromTheReservedList()
    {
        var taken = Enum.GetValues<Key>().Distinct().SelectMany(key => s_modifiers.Select(m => (Key: key, Modifiers: m))).Where(k => GridKeys.For(k.Key, k.Modifiers, macOs: true) is not null).ToList();
        Assert.True(taken.Count >= 30, $"{taken.Count} keys");
        Assert.All(taken, k => Assert.False(ReservedShortcuts.IsReserved(k.Key, k.Modifiers), $"{k.Modifiers}+{k.Key}"));
    }

    // What the keys do.

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ControlDownGoesToTheEndOfTheDataAndScrollsThere(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Scene(), macOs);
        var (selections, positions) = (0, 0);
        grid.View.SelectionChanged += () => selections++;
        grid.View.PositionChanged += () => positions++;

        grid.Press(PhysicalKey.ArrowDown, grid.Command);

        Assert.Equal(GridSelection.At(Cell("A3000")), grid.Selection);
        Assert.True(grid.IsWhole("A3000"));
        Assert.Equal((1, 1), (selections, positions));

        // No further than needed.
        Assert.Equal(2_999, grid.WholeRows()[^1]);
        grid.Press(PhysicalKey.ArrowUp, grid.Command | Avalonia.Input.RawInputModifiers.Shift);
        Assert.Equal((Range("A1:A3000"), 0.0), (grid.Selection.Primary, grid.Scroll.Y));
        grid.Press(PhysicalKey.End, grid.Command);
        Assert.Equal(Cell("A3000"), grid.Selection.Active);
        grid.Press(PhysicalKey.Home, grid.Command);
        Assert.Equal((Cell("A1"), 0.0), (grid.Selection.Active, grid.Scroll.Y));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectingAColumnDoesNotScroll(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Set("BA3000", 1).Scene(), macOs);
        grid.View.GoTo(Range("C2000:D2001"));
        grid.View.ScrollBy(300, 5_000);
        var place = grid.Scroll;

        grid.Press(PhysicalKey.Space, RawInputModifiers.Control);
        Assert.Equal((Range("C1:D1048576"), place), (grid.Selection.Primary, grid.Scroll));
        grid.View.GoTo(Range("C2000:D2001"));
        grid.View.ScrollBy(300, 5_000);
        place = grid.Scroll;
        grid.Press(PhysicalKey.Space, RawInputModifiers.Shift);
        Assert.Equal((Range("A2000:XFD2001"), place), (grid.Selection.Primary, grid.Scroll));
        grid.View.SelectAll();
        grid.View.SelectAll();
        Assert.Equal((Range("A1:XFD1048576"), place), (grid.Selection.Primary, grid.Scroll));
    }

    // Whole columns end in the last row of the sheet and whole rows in its last column: a key that adds one shows that one and does not go there.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddingToWholeColumnsAndRowsScrollsOnlyAcrossThem(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Set("BA3000", 1).Scene(), macOs);
        grid.View.ScrollBy(0, 5_000);
        var place = grid.Scroll;
        grid.Click(grid.Column(1));
        grid.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.Equal((Range("B1:C1048576"), place), (grid.Selection.Primary, grid.Scroll));
        for (var i = 0; i < 15; i++)
        {
            grid.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        }

        Assert.Equal((Range("B1:R1048576"), place.Y), (grid.Selection.Primary, grid.Scroll.Y));
        Assert.True(grid.Scroll.X > 0);
        Assert.InRange(grid.Column(17, 1).X, 0, grid.View.Bounds.Width);

        place = grid.Scroll;
        var rows = grid.WholeRows();
        grid.Click(grid.Row(rows[^2]));
        grid.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal((rows[^1], place), (grid.Selection.Primary.Last.Row, grid.Scroll));
        grid.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal((rows[^1] + 1, rows[^1] + 1), (grid.Selection.Primary.Last.Row, grid.WholeRows()[^1]));
        Assert.Equal(place.X, grid.Scroll.X);

        grid.View.SelectAll();
        grid.View.SelectAll();
        place = grid.Scroll;
        grid.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.Equal((Range("A1:XFD1048576"), place), (grid.Selection.Primary, grid.Scroll));
    }

    // A column that is filled to the last row of the sheet is whole columns once it is selected, and still the corner that moved is what the key shows.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectionThatAKeyMakesWholeShowsTheCornerThatMoved(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Set("A1", 1).Set("A1048576", 1).Scene(), macOs);
        var extend = grid.Command | RawInputModifiers.Shift;
        foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.End })
        {
            grid.Press(PhysicalKey.Home, grid.Command);
            Assert.Equal(0, grid.Scroll.Y);
            grid.Press(key, extend);
            Assert.Equal((Range("A1:A1048576"), CellRef.MaxRows - 1), (grid.Selection.Primary, grid.WholeRows()[^1]));
        }

        foreach (var key in new[] { PhysicalKey.ArrowUp, PhysicalKey.Home })
        {
            grid.Press(PhysicalKey.End, grid.Command);
            Assert.True(grid.IsWhole("A1048576"));
            grid.Press(key, extend);
            Assert.Equal((Range("A1:A1048576"), 0.0), (grid.Selection.Primary, grid.Scroll.Y));
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void APageKeyOnWholeRowsTurnsThePageAndStaysAcross(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Set("BA3000", 1).Scene(), macOs);
        grid.View.ScrollBy(300, 20_000);
        var (place, rows) = (grid.Scroll, grid.WholeRows());
        var (page, row) = (rows.Count, rows[2]);
        Assert.Equal((300.0, 20_000.0), place);
        grid.Click(grid.Row(row));

        grid.Press(PhysicalKey.PageDown, RawInputModifiers.Shift);
        Assert.Equal((new CellRange(new CellRef(row, 0), new CellRef(row + page, CellRef.MaxColumns - 1)), (300.0, 20_000.0 + (page * Row))), (grid.Selection.Primary, grid.Scroll));
        grid.Press(PhysicalKey.PageUp, RawInputModifiers.Shift);
        Assert.Equal((row, row, place), (grid.Selection.Primary.First.Row, grid.Selection.Primary.Last.Row, grid.Scroll));
        grid.Press(PhysicalKey.PageUp, RawInputModifiers.Shift);
        Assert.Equal((new CellRange(new CellRef(row - page, 0), new CellRef(row, CellRef.MaxColumns - 1)), (300.0, 20_000.0 - (page * Row))), (grid.Selection.Primary, grid.Scroll));

        // Rows that are out of view have no place to keep: the one that was added last is shown.
        grid.View.ScrollBy(0, 20_000);
        grid.Press(PhysicalKey.PageUp, RawInputModifiers.Shift);
        Assert.Equal((row - (2 * page), 300.0), (grid.Selection.Primary.First.Row, grid.Scroll.X));
        Assert.Contains(row - (2 * page), grid.WholeRows());
    }

    // The columns are not the range that was added last, but Enter went into them.
    [AvaloniaFact]
    public void AddingToWholeColumnsBesideAnotherRangeStaysInPlace()
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Scene());
        grid.Click(grid.Column(1));
        grid.Click(grid.At("E5"), RawInputModifiers.Control);
        grid.Press(PhysicalKey.Enter);
        Assert.Equal(Cell("B1"), grid.Selection.Input);

        grid.Press(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.Equal((Range("B1:C1048576"), 0.0), (grid.Selection.Primary, grid.Scroll.Y));
    }

    // The first time the filled cells around, the second time the whole sheet.
    [AvaloniaFact]
    public void AllIsFirstTheDataAndThenTheSheet()
    {
        using var grid = new GridWindow(new SheetKit().Fill(30).Scene());
        grid.View.SelectAll();
        Assert.Equal(Range("A1:A30"), grid.Selection.Primary);
        grid.View.SelectAll();
        Assert.Equal(Range("A1:XFD1048576"), grid.Selection.Primary);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void PageDownMovesByTheRowsInView(bool macOs)
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Scene(), macOs);
        var page = grid.WholeRows().Count;
        Assert.InRange(page, 20, 23);
        grid.View.GoTo(Range("A5:A5"));
        var positions = 0;
        grid.View.PositionChanged += () => positions++;

        // The cell keeps its place on screen, so a page is a page and not one row more.
        grid.Press(PhysicalKey.PageDown);
        Assert.Equal(1, positions);
        Assert.Equal((new CellRef(4 + page, 0), (double)page * Row), (grid.Selection.Active, grid.Scroll.Y));
        grid.Press(PhysicalKey.PageDown);
        Assert.Equal((new CellRef(4 + (2 * page), 0), 2.0 * page * Row), (grid.Selection.Active, grid.Scroll.Y));
        grid.Press(PhysicalKey.PageUp);
        grid.Press(PhysicalKey.PageUp);
        Assert.Equal((Cell("A5"), 0.0), (grid.Selection.Active, grid.Scroll.Y));
        grid.Press(PhysicalKey.PageDown, RawInputModifiers.Shift);
        Assert.Equal((new CellRange(Cell("A5"), new CellRef(4 + page, 0)), (double)page * Row), (grid.Selection.Primary, grid.Scroll.Y));

        // From a cell that is out of view only the cell counts.
        grid.View.GoTo(Range("A2000:A2000"));
        grid.View.ScrollBy(0, -20_000);
        grid.Press(PhysicalKey.PageUp);
        Assert.Equal(new CellRef(1_999 - page, 0), grid.Selection.Active);
        Assert.Contains(1_999 - page, grid.WholeRows());
    }

    [AvaloniaFact]
    public void APageCountsTheRowsThatAreShownWhole()
    {
        var kit = new SheetKit().Fill(200);
        kit.Sheet.View = kit.Sheet.View with { FrozenRows = 2 };
        for (var row = 10; row < 15; row++)
        {
            kit.Height(row, 15, isHidden: true);
        }

        using var grid = new GridWindow(kit.Height(5, 45).Scene());
        grid.View.GoTo(Range("A4:A4"));
        grid.View.ScrollBy(0, Row / 2);
        var rows = grid.WholeRows();
        Assert.Equal(3, rows[0]);
        Assert.DoesNotContain(12, rows);

        grid.Press(PhysicalKey.PageDown);
        Assert.Equal(rows[^1] + 1, grid.Selection.Active.Row);
    }

    [AvaloniaFact]
    public void TabAndEnterMoveAndStayInTheGrid()
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Set("BA1", 1).Scene());
        grid.Press(PhysicalKey.Tab);
        Assert.Equal((Cell("B1"), true), (grid.Selection.Active, grid.View.IsFocused));

        // Enter goes to the next row, below the cell where the way with Tab began.
        grid.Press(PhysicalKey.Enter);
        Assert.Equal((Cell("A2"), true), (grid.Selection.Active, grid.View.IsFocused));
        grid.Press(PhysicalKey.ArrowRight);
        grid.Press(PhysicalKey.Enter);
        Assert.Equal((Cell("B3"), true), (grid.Selection.Active, grid.View.IsFocused));
        grid.Press(PhysicalKey.ArrowUp);
        grid.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        grid.Press(PhysicalKey.Enter, RawInputModifiers.Shift);
        Assert.Equal((Cell("A1"), true), (grid.Selection.Active, grid.View.IsFocused));

        // Inside a selection the cell with the input goes round, and that one is shown.
        grid.View.GoTo(Range("A1:A100"));
        Assert.Equal(0, grid.Scroll.Y);
        grid.Press(PhysicalKey.Enter, RawInputModifiers.Shift);
        Assert.Equal((Range("A1:A100"), Cell("A100")), (grid.Selection.Primary, grid.Selection.Start));
        Assert.True(grid.IsWhole("A100"));
        grid.Press(PhysicalKey.Enter);
        Assert.Equal((Cell("A1"), 0.0), (grid.Selection.Start, grid.Scroll.Y));
    }

    [AvaloniaFact]
    public void AMovedCellIsShownWithTheLeastScroll()
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Scene());
        var last = grid.WholeRows()[^1];
        grid.View.GoTo(new CellRange(new CellRef(last, 0), new CellRef(last, 0)));
        Assert.Equal(0, grid.Scroll.Y);
        grid.Press(PhysicalKey.ArrowDown);
        Assert.InRange(grid.Scroll.Y, 1, Row);
        Assert.Equal(last + 1, grid.WholeRows()[^1]);
        var shown = grid.Scroll.Y;
        grid.Press(PhysicalKey.ArrowUp);
        Assert.Equal(shown, grid.Scroll.Y);

        // The corner that moves is the one that is shown.
        for (var i = 0; i < 30; i++)
        {
            grid.Press(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        }

        Assert.Equal((last, last + 30), (grid.Selection.Primary.First.Row, grid.WholeRows()[^1]));
    }

    [AvaloniaFact]
    public void AltGrDoesNotRunACommand()
    {
        using var grid = new GridWindow(new SheetKit().Fill(3_000).Scene());
        grid.View.GoTo(Range("B7:B7"));
        var before = grid.View.Position;
        foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.Home, PhysicalKey.End, PhysicalKey.Space, PhysicalKey.PageDown, PhysicalKey.A, PhysicalKey.Enter })
        {
            grid.Press(key, RawInputModifiers.Control | RawInputModifiers.Alt);
        }

        Assert.Equal((before.Selection, before.ScrollY), (grid.Selection, grid.Scroll.Y));
    }

    // Between a sheet and its first picture.
    [AvaloniaFact]
    public void AKeyBeforeTheFirstPictureOfASheetIsNotLost()
    {
        using var grid = new GridWindow(new SheetKit().Fill(100).Scene());
        var other = new SheetKit().Fill(3_000);
        other.Sheet.View = other.Sheet.View with { ActiveCell = Cell("C3") };
        grid.View.Show(other.Scene(), null);
        Assert.Null(grid.View.LastFrame);

        grid.View.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down, Source = grid.View });
        Assert.Equal(Cell("C4"), grid.Selection.Active);
        grid.View.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.PageDown, Source = grid.View });
        Assert.InRange(grid.Selection.Active.Row, 20, 30);
    }

    // What is not read yet is not there for the keys, and nothing jumps when it comes.
    [AvaloniaFact]
    public void RowsThatComeLaterMoveNothingAfterAKey()
    {
        var kit = new SheetKit().Fill(200);
        kit.Sheet.View = kit.Sheet.View with { ScrollStart = Cell("A1001") };
        using var grid = new GridWindow(kit.Scene(200));
        grid.Press(PhysicalKey.ArrowDown, RawInputModifiers.Control);
        Assert.Equal(Cell("A200"), grid.Selection.Active);
        Assert.True(grid.IsWhole("A200"));
        var rows = grid.WholeRows();
        kit.Fill(3_000);
        grid.View.Update(kit.Scene());
        Assert.Equal(Cell("A200"), grid.Selection.Active);
        Assert.Equal(rows, grid.WholeRows());

        // The same for the keys that scroll nothing.
        grid.View.Show(kit.Scene(200), null);
        rows = grid.WholeRows();
        grid.Press(PhysicalKey.Space, RawInputModifiers.Control);
        grid.View.Update(kit.Scene());
        Assert.Equal(rows, grid.WholeRows());

        // And a cell that was to be shown gives way to the key.
        grid.View.Show(kit.Scene(200), null);
        grid.View.GoTo(Range("B2500:B2500"));
        grid.Press(PhysicalKey.Home, RawInputModifiers.Control);
        grid.View.Update(kit.Scene());
        Assert.Equal((Cell("A1"), 0.0), (grid.Selection.Active, grid.Scroll.Y));
    }

    [AvaloniaFact]
    public void KeysWithoutASheetDoNothing()
    {
        using var grid = new GridWindow(new SheetKit().Scene());
        grid.View.Clear();
        grid.Press(PhysicalKey.ArrowDown);
        grid.Press(PhysicalKey.Tab);
        grid.Press(PhysicalKey.PageDown);
        grid.View.SelectAll();
        Assert.Equal((GridSelection.At(default), true), (grid.Selection, grid.View.IsFocused));
    }

    // A cell that the file names far behind the grid of a small sheet.
    [AvaloniaFact]
    public void AKeyComesBackFromACellBehindTheGrid()
    {
        var kit = new SheetKit().Fill(10);
        kit.Sheet.View = kit.Sheet.View with { ActiveCell = new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1) };
        using var grid = new GridWindow(kit.Scene());
        foreach (var key in new[] { PhysicalKey.PageUp, PhysicalKey.PageDown, PhysicalKey.ArrowLeft, PhysicalKey.Enter })
        {
            grid.Press(key);
            grid.Press(key, RawInputModifiers.Shift);
        }

        grid.Press(PhysicalKey.Home, RawInputModifiers.Control);
        Assert.Equal(GridSelection.At(Cell("A1")), grid.Selection);
    }
}
