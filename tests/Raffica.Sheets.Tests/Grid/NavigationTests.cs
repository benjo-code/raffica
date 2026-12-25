using System.Diagnostics;
using System.Globalization;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using SkiaSharp;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

[Collection(WallClockGroup.Name)]
public sealed class NavigationTests
{
    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;

    public NavigationTests() => _sheet = _workbook.AddSheet("S");

    private sealed class NoFonts : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => null;
    }

    private static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private void Fill(string range)
    {
        var (first, last) = Range(range);
        for (var row = first.Row; row <= last.Row; row++)
        {
            for (var col = first.Col; col <= last.Col; col++)
            {
                _sheet.SetValue(new CellRef(row, col), CellValue.Num(1));
            }
        }
    }

    private void Merge(params string[] ranges)
    {
        foreach (var range in ranges)
        {
            _sheet.Merges.Add(Range(range));
        }
    }

    private void HideRows(int first, int last)
    {
        for (var row = first; row <= last; row++)
        {
            _sheet.SetRow(row - 1, new RowInfo(null, false, true, null, 0, false, []));
        }
    }

    private void HideColumn(int col) => _sheet.Columns.Add(new ColumnInfo(col, col, 9, true, true, 0, []));

    private GridSheet Capture() => GridSheet.Capture(_workbook, _sheet, int.MaxValue);

    /// <summary>Presses keys one after another: "S" in front of a name is Shift, "C" Ctrl, as in "C+S+Down".</summary>
    private GridSelection Press(GridSelection selection, params string[] keys)
    {
        var sheet = Capture();
        foreach (var key in keys)
        {
            var parts = key.Split('+');
            selection = GridNavigator.Move(sheet, selection, Enum.Parse<NavigationKey>(parts[^1]), parts.Contains("S"), parts.Contains("C"), 10);
        }

        return selection;
    }

    private GridSelection Press(string from, params string[] keys) => Press(GridSelection.At(Cell(from)), keys);

    private static void AssertAt(string cell, GridSelection selection) =>
        Assert.Equal((cell, cell, 0), (selection.Active.ToString(), selection.Anchor.ToString(), selection.Others.Count));

    [Fact]
    public void ControlDownStopsAtTheEndOfTheData()
    {
        Fill("A1:A5");
        Fill("A9:A3000");

        AssertAt("A5", Press("A1", "C+Down"));
        AssertAt("A9", Press("A5", "C+Down"));
        AssertAt("A9", Press("A7", "C+Down"));
        AssertAt("A3000", Press("A9", "C+Down"));
        AssertAt("A9", Press("A3000", "C+Up"));
        AssertAt("A5", Press("A9", "C+Up"));
        AssertAt("A1", Press("B7", "C+Up", "C+Left", "C+Up"));

        // Without more data to the end of the grid, which is a little behind the used cells.
        AssertAt("A3050", Press("A3000", "C+Down", "Down"));
    }

    [Fact]
    public void ControlRightStopsAtTheEndOfTheData()
    {
        Fill("B2:D2");
        Fill("H2");

        AssertAt("B2", Press("A2", "C+Right"));
        AssertAt("D2", Press("B2", "C+Right"));
        AssertAt("H2", Press("D2", "C+Right"));
        AssertAt("D2", Press("H2", "C+Left"));
        AssertAt("AB2", Press("H2", "C+Right"));
    }

    [Fact]
    public void ControlDownDoesNotCountHiddenRows()
    {
        Fill("A1:A3");
        Fill("A6:A8");
        Fill("A12");
        Fill("A20");
        HideRows(4, 5);
        HideRows(12, 12);

        AssertAt("A8", Press("A1", "C+Down"));
        AssertAt("A20", Press("A8", "C+Down"));
        AssertAt("A1", Press("A8", "C+Up"));
    }

    [Fact]
    public void ArrowsSkipHiddenRows()
    {
        HideRows(2, 4);
        HideColumn(1);

        AssertAt("A5", Press("A1", "Down"));
        AssertAt("A1", Press("A5", "Up"));
        AssertAt("C1", Press("A1", "Right"));
        AssertAt("A1", Press("C1", "Left"));
        AssertAt("A1", Press("A1", "Up", "Left"));
    }

    [Fact]
    public void ArrowsStepOverAMerge()
    {
        Merge("B2:D4");

        AssertAt("B2", Press("A2", "Right"));
        AssertAt("E2", Press("A2", "Right", "Right"));
        AssertAt("B2", Press("E3", "Left"));
        AssertAt("A2", Press("E3", "Left", "Left"));
        AssertAt("B5", Press("C1", "Down", "Down"));
        AssertAt("B1", Press("C5", "Up", "Up"));
    }

    [Fact]
    public void ShiftExtendsAndKeepsTheAnchor()
    {
        var selection = Press("C3", "S+Down", "S+Down", "S+Right");

        Assert.Equal((Cell("C3"), Cell("D5")), (selection.Anchor, selection.Active));
        Assert.Equal(Range("C3:D5"), selection.Primary);

        var turned = Press(selection, "S+Up", "S+Up", "S+Up");
        Assert.Equal((Cell("C3"), Cell("D2")), (turned.Anchor, turned.Active));

        // The cell the selection was begun in is the one a plain move leaves.
        AssertAt("C4", Press(selection, "Down"));
    }

    [Fact]
    public void ShiftGrowsOverWholeMergesAndBack()
    {
        Merge("A5:D6");

        var down = Press("B2", "S+Down", "S+Down");
        var over = Press(down, "S+Down");
        Assert.Equal((Range("B2:B4"), Range("A2:D6")), (down.Primary, over.Primary));
        Assert.Equal(Cell("B2"), over.Start);
        Assert.Equal(Range("A2:D7"), Press(over, "S+Down").Primary);
        Assert.Equal(Range("A2:D6"), Press(over, "S+Down", "S+Up").Primary);
        Assert.Equal(Range("B2:B4"), Press(over, "S+Up").Primary);
        Assert.Equal(Range("B2:B4"), Press(over, "S+Down", "S+Up", "S+Up").Primary);

        // The other way round the merge is the cell that stays.
        Assert.Equal(Range("A5:D7"), Press("A5", "S+Down").Primary);
        Assert.Equal(Range("A4:D6"), Press("A5", "S+Down", "S+Up", "S+Up").Primary);
    }

    [Fact]
    public void EveryExtendingKeyMovesAnEdgeAndCutsNoMerge()
    {
        var random = new Random(4242);
        for (var round = 0; round < 60; round++)
        {
            _sheet.Merges.Clear();
            var taken = new HashSet<CellRef>();
            for (var i = 0; i < 25; i++)
            {
                var first = new CellRef(random.Next(16), random.Next(10));
                var merge = new CellRange(first, new CellRef(first.Row + random.Next(4), first.Col + random.Next(3)));
                CellRef[] cells = [.. Enumerable.Range(first.Row, merge.Last.Row - first.Row + 1).SelectMany(r => Enumerable.Range(first.Col, merge.Last.Col - first.Col + 1).Select(c => new CellRef(r, c)))];
                if (cells.Length > 1 && !cells.Any(taken.Contains))
                {
                    taken.UnionWith(cells);
                    _sheet.Merges.Add(merge);
                }
            }

            var sheet = Capture();
            var selection = GridNavigator.Move(sheet, GridSelection.At(new CellRef(random.Next(1, 20), random.Next(1, 12))), NavigationKey.Up, false, false, 1);
            var start = selection.Active;
            for (var press = 0; press < 40; press++)
            {
                var key = (NavigationKey)random.Next(4);
                var next = GridNavigator.Move(sheet, selection, key, true, false, 1);
                var isAtTheEnd = key switch
                {
                    NavigationKey.Up => selection.Primary.First.Row == 0,
                    NavigationKey.Left => selection.Primary.First.Col == 0,
                    _ => false,
                };

                Assert.True(isAtTheEnd || next.Primary != selection.Primary, $"Round {round}, press {press}: {key} left {selection.Primary} as it was.");
                Assert.Equal(start, next.Start ?? next.Active);
                Assert.True(next.Primary.Contains(start));
                Assert.All(sheet.Merges, m => Assert.True(
                    m.First.Row > next.Primary.Last.Row || m.Last.Row < next.Primary.First.Row || m.First.Col > next.Primary.Last.Col || m.Last.Col < next.Primary.First.Col
                    || next.Primary == new CellRange(start, start)
                    || (next.Primary.Contains(m.First) && next.Primary.Contains(m.Last))));
                selection = next;
            }
        }
    }

    [Fact]
    public void ControlShiftExtendsToTheEdgeOfTheDataOfTheFirstCell()
    {
        Fill("A1:A9");
        Fill("B1:B4");

        Assert.Equal(Range("A1:B9"), Press("A1", "S+Right", "C+S+Down").Primary);
        Assert.Equal(Range("A1:B9"), Press("A1", "C+S+End").Primary);
        Assert.Equal(Range("A1:B4"), Press("B4", "C+S+Home").Primary);
        Assert.Equal(Range("A4:C4"), Press("C4", "S+Home").Primary);
    }

    [Fact]
    public void HomeGoesToTheFirstCellThatIsNotFrozen()
    {
        Fill("H9");
        AssertAt("A7", Press("F7", "Home"));
        AssertAt("A1", Press("F7", "C+Home"));

        _sheet.View = new SheetView(2, 1, 100, true, false, null);
        AssertAt("B7", Press("F7", "Home"));
        AssertAt("B3", Press("F7", "C+Home"));

        HideRows(3, 3);
        AssertAt("B4", Press("F7", "C+Home"));
    }

    [Fact]
    public void ControlHomeGoesToTheFirstCellThatScrolls()
    {
        Fill("H40");
        _sheet.View = new SheetView(3, 1, 100, true, false, null) { FrozenFrom = Cell("C5"), ScrollStart = Cell("F20") };

        AssertAt("D8", Press("F30", "C+Home"));
        AssertAt("D30", Press("F30", "Home"));

        // The keys still reach what is not shown before the frozen cells.
        AssertAt("C4", Press("C5", "Up"));
        AssertAt("A1", Press("C5", "C+Up", "C+Left"));
    }

    [Fact]
    public void ControlEndGoesToTheLastUsedCell()
    {
        AssertAt("A1", Press("C3", "C+End"));

        Fill("B7");
        Fill("E2");
        AssertAt("E7", Press("A1", "C+End"));
        AssertAt("E2", Press("A2", "End"));
        AssertAt("C3", Press("C3", "End"));

        HideRows(7, 7);
        AssertAt("E6", Press("A1", "C+End"));
    }

    [Fact]
    public void PagesCountShownRowsAndStopAtTheEnds()
    {
        HideRows(5, 6);

        AssertAt("A13", Press("A1", "PageDown"));
        AssertAt("A1", Press("A13", "PageUp"));
        AssertAt("A1", Press("A4", "PageUp"));
        AssertAt("A50", Press("A45", "PageDown"));
        Assert.Equal(Range("A1:A13"), Press("A1", "S+PageDown").Primary);

        // With Ctrl it is the key for the next sheet.
        AssertAt("A1", Press("A1", "C+PageDown"));
    }

    [Fact]
    public void EnterAndTabMoveInsideASelection()
    {
        AssertAt("B3", Press("B2", "Enter"));
        AssertAt("B1", Press("B2", "S+Enter"));
        AssertAt("C2", Press("B2", "Tab"));
        AssertAt("A2", Press("B2", "S+Tab"));

        var selection = new GridSelection(Cell("C3"), Cell("B2"), [Range("F1")]);
        Assert.Equal(["B3", "C2", "C3", "F1", "B2"], Starts(selection, "Enter", 5));
        Assert.Equal(["C2", "B3", "C3", "F1", "B2"], Starts(selection, "Tab", 5));
        Assert.Equal(["F1", "C3", "C2", "B3", "B2"], Starts(selection, "S+Enter", 5));

        var moved = Press(selection, "Enter", "Enter");
        Assert.Equal((selection.Primary, selection.Others), (moved.Primary, moved.Others));

        // A plain move goes on from there.
        AssertAt("D2", Press(moved, "Right"));
    }

    [Fact]
    public void EnterVisitsAMergeOnceAndNoHiddenRow()
    {
        Merge("A2:B3");
        HideRows(5, 5);
        var selection = new GridSelection(Cell("B6"), Cell("A1"), []);

        Assert.Equal(["A2", "A4", "A6", "B1", "B4", "B6", "A1"], Starts(selection, "Enter", 7));
        Assert.Equal(["B6", "B4", "B1", "A6", "A4", "A2", "A1"], Starts(selection, "S+Enter", 7));
    }

    // A merge has its turn in the first of its lines that is shown, and the next key goes on from there and not from its first cell, which is hidden.
    [Theory]
    [InlineData("Enter", "B2:C2", "A2 A3 C1 B2 C3 D1 D2 D3 A1")]
    [InlineData("Tab", "B2:C2", "C1 D1 A2 B2 D2 A3 C3 D3 A1")]
    [InlineData("Enter", "A2:C2", "A2 A3 C1 C3 D1 D2 D3 A1")]
    [InlineData("Enter", "B1:C3", "A2 A3 B1 D1 D2 D3 A1")]
    public void AMergeThatBeginsInAHiddenColumnHasOneTurn(string key, string merge, string round)
    {
        Merge(merge);
        HideColumn(1);
        AssertRound(new GridSelection(Cell("D3"), Cell("A1"), []), key, round);
    }

    [Theory]
    [InlineData("Tab", "B2:B3", "B1 C1 A3 B2 C3 A4 B4 C4 A1")]
    [InlineData("Enter", "B2:B3", "A3 A4 B1 B2 B4 C1 C3 C4 A1")]
    [InlineData("Tab", "A2:C3", "B1 C1 A2 A4 B4 C4 A1")]
    public void AMergeThatBeginsInAHiddenRowHasOneTurn(string key, string merge, string round)
    {
        Merge(merge);
        HideRows(2, 2);
        AssertRound(new GridSelection(Cell("C4"), Cell("A1"), []), key, round);
    }

    private void AssertRound(GridSelection selection, string key, string round)
    {
        var cells = round.Split(' ');
        Assert.Equal(cells, Starts(selection, key, cells.Length));
        Assert.Equal(cells.Reverse().Skip(1).Append("A1"), Starts(selection, "S+" + key, cells.Length));
    }

    [Fact]
    public void EnterGoesThroughRangesThatOverlap()
    {
        var selection = new GridSelection(Cell("C3"), Cell("B2"), [Range("A1:B2")]);

        // The cell in both ranges comes once each time round.
        Assert.Equal(["B1", "A2", "A1", "C3", "C2", "B3", "B2", "B1"], Starts(selection, "S+Enter", 8));
        Assert.Equal(["B3", "C2", "C3", "A1", "A2", "B1", "B2", "B3"], Starts(selection, "Enter", 8));
    }

    [Fact]
    public void EnterPassesOverWideMergesAtOnce()
    {
        for (var row = 0; row < 5000; row++)
        {
            _sheet.Merges.Add(new CellRange(new CellRef(row, 0), new CellRef(row, 7999)));
            _sheet.Merges.Add(new CellRange(new CellRef(row, 8000), new CellRef(row, CellRef.MaxColumns - 1)));
        }

        var sheet = Capture();
        var selection = new GridSelection(new CellRef(4999, CellRef.MaxColumns - 1), default, []);
        GridNavigator.Move(sheet, selection, NavigationKey.Down, false, false, 10);

        var watch = Stopwatch.StartNew();
        var last = GridNavigator.Move(sheet, selection, NavigationKey.Enter, true, false, 10);
        var first = GridNavigator.Move(sheet, last, NavigationKey.Enter, false, false, 10);
        var second = GridNavigator.Move(sheet, selection with { Start = new CellRef(4999, 0) }, NavigationKey.Enter, false, false, 10);
        var back = GridNavigator.Move(sheet, second, NavigationKey.Enter, true, false, 10);
        var tab = GridNavigator.Move(sheet, second, NavigationKey.Tab, false, false, 10);
        watch.Stop();

        Assert.Equal((new CellRef(4999, 8000), new CellRef(0, 0)), (last.Start, first.Start));
        Assert.Equal((new CellRef(0, 8000), new CellRef(4999, 0), new CellRef(1, 0)), (second.Start, back.Start, tab.Start));
        Assert.InRange(watch.ElapsedMilliseconds, 0, 200);
    }

    [Fact]
    public void EnterFindsTheSameCellsAsAWalkOverEveryCell()
    {
        var random = new Random(77);
        for (var round = 0; round < 80; round++)
        {
            _sheet.Merges.Clear();
            var taken = new HashSet<CellRef>();
            for (var i = 0; i < 30; i++)
            {
                var first = new CellRef(random.Next(8), random.Next(8));
                var merge = new CellRange(first, new CellRef(Math.Min(7, first.Row + random.Next(4)), Math.Min(7, first.Col + random.Next(6))));
                CellRef[] cells = [.. Enumerable.Range(first.Row, merge.Last.Row - first.Row + 1).SelectMany(r => Enumerable.Range(first.Col, merge.Last.Col - first.Col + 1).Select(c => new CellRef(r, c)))];
                if (cells.Length > 1 && !cells.Any(taken.Contains))
                {
                    taken.UnionWith(cells);
                    _sheet.Merges.Add(merge);
                }
            }

            var inner = _sheet.Merges.SelectMany(m => taken.Where(c => m.Contains(c) && c != m.First)).ToHashSet();
            var cellsInOrder = Enumerable.Range(0, 64).Select(i => new CellRef(i % 8, i / 8)).Where(c => !inner.Contains(c)).Select(c => c.ToString()).ToArray();
            var selection = new GridSelection(new CellRef(7, 7), default, []);

            Assert.Equal(cellsInOrder.Skip(1).Append("A1"), Starts(selection, "Enter", cellsInOrder.Length));
            Assert.Equal(cellsInOrder.Reverse(), Starts(selection, "S+Enter", cellsInOrder.Length));

            // Whole columns by their headers cut merges: the part inside has its turn in its first cell.
            var cut = new CellRange(new CellRef(2, 2), new CellRef(5, 5));
            var parts = Enumerable.Range(0, 16).Select(i => new CellRef(2 + (i % 4), 2 + (i / 4))).Where(IsFirstOfItsPart).Select(c => c.ToString()).ToArray();
            selection = new GridSelection(cut.Last, cut.First, []);

            Assert.Equal(parts.Skip(1).Append("C3"), Starts(selection, "Enter", parts.Length));
            Assert.Equal(parts.Reverse(), Starts(selection, "S+Enter", parts.Length));

            bool IsFirstOfItsPart(CellRef cell) => _sheet.Merges.Where(m => m.Contains(cell)).All(m =>
                cell == new CellRef(Math.Max(m.First.Row, cut.First.Row), Math.Max(m.First.Col, cut.First.Col)));
        }
    }

    private string[] Starts(GridSelection selection, string key, int count)
    {
        var starts = new string[count];
        for (var i = 0; i < count; i++)
        {
            selection = Press(selection, key);
            starts[i] = (selection.Start ?? selection.Active).ToString();
        }

        return starts;
    }

    [Fact]
    public void WholeColumnsAndRowsKeepTheCell()
    {
        var column = Press("B7", "SelectColumn");
        Assert.Equal((Range("B1:B1048576"), Cell("B7")), (column.Primary, column.Start));
        AssertAt("B8", Press(column, "Down"));
        Assert.Equal(Range("B1:C1048576"), Press(column, "S+Right").Primary);
        Assert.Equal(Range("A1:B1048576"), Press(column, "S+Left").Primary);

        var row = Press("B7", "S+Down", "SelectRow");
        Assert.Equal((Range("A7:XFD8"), Cell("B7")), (row.Primary, row.Start));
        Assert.Equal(Range("A7:XFD9"), Press(row, "S+Down").Primary);
        Assert.Equal(Range("A1:XFD1048576"), Press(row, "SelectColumn").Primary);

        Merge("B9:D9");
        Assert.Equal(Range("B1:D1048576"), Press("B7", "SelectColumn").Primary);
    }

    [Fact]
    public void SelectAllTakesTheFilledCellsAroundFirst()
    {
        Fill("B2:D5");
        Fill("E6");
        Fill("H1");

        var region = Press("C3", "C+SelectAll");
        Assert.Equal((Range("B2:E6"), Cell("C3")), (region.Primary, region.Start));
        Assert.Equal(Range("A1:XFD1048576"), Press(region, "C+SelectAll").Primary);
        Assert.Equal(Range("A1:XFD1048576"), Press("C3", "SelectAll").Primary);
        Assert.Equal(Range("A1:XFD1048576"), Press("K20", "C+SelectAll").Primary);
    }

    [Fact]
    public void NothingMovesWhenAllRowsAreHidden()
    {
        HideRows(1, 50);

        foreach (var key in Enum.GetNames<NavigationKey>())
        {
            AssertAt("B2", Press("B2", key, "C+" + key, "S+" + key));
        }
    }

    [Fact]
    public void HostileMergesAndSelectionsNeitherThrowNorHang()
    {
        Fill("C3:F9");
        Merge("A1:C3", "B2:D4", "C3:C3", "D1:D20", "A4:XFD5", "B1:B1048576", "C9:A2");
        _sheet.Merges.Add(new CellRange(new CellRef(-3, -3), new CellRef(int.MaxValue, 2)));
        var far = new CellRange(new CellRef(int.MaxValue, 5), new CellRef(-1, -1));

        foreach (var key in Enum.GetNames<NavigationKey>())
        {
            foreach (var modifiers in new[] { string.Empty, "C+", "S+", "C+S+" })
            {
                foreach (var start in new[] { GridSelection.At(Cell("C3")), new GridSelection(new CellRef(-1, int.MaxValue), new CellRef(int.MaxValue, -9), [far]) })
                {
                    var selection = Press(start, [.. Enumerable.Repeat(modifiers + key, 5)]);
                    Assert.InRange((selection.Start ?? selection.Active).Row, start.Active.Row < 0 ? -1 : 0, CellRef.MaxRows - 1);
                }
            }
        }

        // Every plain step leads on, also out of merges that lie over each other.
        Assert.Equal(new GridLines(Capture(), isRows: true).End(1), Press("E1", [.. Enumerable.Repeat("Down", 9), "C+Down", "C+Down"]).Active.Row);
    }

    [Fact]
    public void AKeyOnASheetOfAMillionRowsIsFast()
    {
        for (var row = 0; row < CellRef.MaxRows; row++)
        {
            _sheet.Cells.Set(row, 0, CellValue.Num(row));
        }

        _sheet.Cells.Set(CellRef.MaxRows - 1, 5, CellValue.Num(1));
        for (var row = 0; row < 100_000; row++)
        {
            _sheet.Merges.Add(new CellRange(new CellRef(row * 2, 7), new CellRef(row * 2, 8)));
        }

        var sheet = Capture();
        var selection = GridSelection.At(default);
        GridNavigator.Move(sheet, selection, NavigationKey.Down, false, false, 10);

        var watch = Stopwatch.StartNew();
        var down = GridNavigator.Move(sheet, selection, NavigationKey.Down, false, true, 10);
        var gap = GridNavigator.Move(sheet, GridSelection.At(new CellRef(0, 5)), NavigationKey.Down, true, true, 10);
        var region = GridNavigator.Move(sheet, selection, NavigationKey.SelectAll, false, true, 10);
        watch.Stop();

        Assert.Equal((CellRef.MaxRows - 1, CellRef.MaxRows - 1), (down.Active.Row, gap.Active.Row));
        Assert.Equal(Range("A1:A1048576"), region.Primary);
        Assert.InRange(watch.ElapsedMilliseconds, 0, 500);
    }

    private GridFrame Frame(GridSelection? selection = null, double scrollX = 0, double scrollY = 0)
    {
        var sheet = Capture();
        var styles = new CellStyles(_workbook.Styles, null, CultureInfo.InvariantCulture);
        var shaper = new TextShaper(FontCatalog.CreateShipped(new NoFonts()));
        return new FrameBuilder(sheet, styles, GridGeometry.Of(sheet, 1, 7), shaper, null)
            .Build(new GridViewport(600, 400, scrollX, scrollY), selection ?? GridSelection.At(default));
    }

    private static string Hit(GridFrame frame, float x, float y)
    {
        var hit = GridHit.At(frame, new SKPoint(x, y));
        return hit.Kind + " " + hit.Cell;
    }

    // Row header 31 wide, column header 20 high, columns 64 and rows 20.
    [Fact]
    public void AHitOnAHeaderNamesItsColumn()
    {
        HideColumn(2);
        var frame = Frame();

        Assert.Equal("ColumnHeader A1", Hit(frame, 60, 10));
        Assert.Equal("ColumnHeader B1", Hit(frame, 120, 10));
        Assert.Equal("ColumnHeader D1", Hit(frame, 190, 10));
        Assert.Equal("RowHeader A3", Hit(frame, 10, 70));
        Assert.Equal("Corner A1", Hit(frame, 10, 10));

        // An edge is taken from both sides and belongs to the column in front of it; the first column has none on its left.
        Assert.Equal(("ColumnEdge A1", "ColumnEdge A1"), (Hit(frame, 93, 10), Hit(frame, 97, 10)));
        Assert.Equal("ColumnEdge B1", Hit(frame, 161, 10));
        Assert.Equal("ColumnHeader A1", Hit(frame, 32, 10));
        Assert.Equal(("RowEdge A1", "RowEdge A1"), (Hit(frame, 10, 38), Hit(frame, 10, 42)));

        var scrolled = Frame(scrollX: 64, scrollY: 20);
        Assert.Equal(("ColumnHeader B1", "RowHeader A2"), (Hit(scrolled, 32, 10), Hit(scrolled, 10, 21)));
    }

    [Fact]
    public void AHitOnACellFindsEmptyOnesMergesAndFrozenOnes()
    {
        Merge("B2:C3");
        _sheet.View = new SheetView(1, 1, 100, true, false, null);
        var frame = Frame();

        Assert.Equal("Cell D5", Hit(frame, 240, 110));
        Assert.Equal("Cell B2", Hit(frame, 170, 70));
        Assert.Equal("Cell A1", Hit(frame, 40, 30));

        var scrolled = Frame(scrollX: 128, scrollY: 40);
        Assert.Equal(("Cell A1", "Cell D1", "Cell A4", "Cell D4"), (Hit(scrolled, 40, 30), Hit(scrolled, 100, 30), Hit(scrolled, 40, 45), Hit(scrolled, 100, 45)));

        // The edge of the frozen column is taken from both sides, that of the one scrolled out is not there.
        Assert.Equal(("ColumnEdge A1", "ColumnEdge A1"), (Hit(scrolled, 93, 10), Hit(scrolled, 96, 10)));
    }

    // For a view whose headers cannot be dragged, and that scrolls to what the pointer is on.
    [Fact]
    public void WhatIsUnderAPointIsNeitherAnEdgeNorTheStartOfAMerge()
    {
        HideColumn(2);
        _sheet.Merges.Add(new CellRange(new CellRef(4, 0), new CellRef(8, 1)));
        var frame = Frame();

        // Both sides of the edges between A and B, B and D (C is hidden), and rows 1 and 2.
        Assert.Equal(("ColumnHeader A1", "ColumnHeader B1"), (Under(94, 10), Under(96, 10)));
        Assert.Equal(("ColumnHeader B1", "ColumnHeader D1"), (Under(158, 10), Under(160, 10)));
        Assert.Equal(("RowHeader A1", "RowHeader A2"), (Under(10, 39), Under(10, 41)));
        Assert.Equal(("Cell B8", "Corner A1", "None A1"), (Under(100, 170), Under(5, 5), Under(-1, 10)));

        // The edge is still there for whoever asks for it.
        Assert.Equal(("ColumnEdge A1", "ColumnEdge B1", "RowEdge A1", "Cell A5"), (Hit(frame, 96, 10), Hit(frame, 160, 10), Hit(frame, 10, 41), Hit(frame, 100, 170)));

        string Under(float x, float y)
        {
            var hit = GridHit.Under(frame, new SKPoint(x, y));
            return hit.Kind + " " + hit.Cell;
        }
    }

    [Fact]
    public void AHitOutsideTheCellsIsNothing()
    {
        var frame = Frame(scrollX: 20 * 64, scrollY: 50 * 20);

        Assert.Equal(GridHitKind.None, GridHit.At(frame, new SKPoint(300, 300)).Kind);
        Assert.Equal(GridHitKind.None, GridHit.At(frame, new SKPoint(-1, 10)).Kind);
        Assert.Equal(GridHitKind.None, GridHit.At(frame, new SKPoint(float.NaN, 10)).Kind);
        Assert.Equal(GridHitKind.None, GridHit.At(frame, new SKPoint(600, 400)).Kind);
    }

    [Fact]
    public void TheFrameShowsTheCellASelectionWasBegunIn()
    {
        var selection = Press("B2", "S+Down", "S+Right");

        Assert.Equal(SKRect.Create(31 + 64, 40, 64, 20), Frame(selection).ActiveRect);
    }
}
