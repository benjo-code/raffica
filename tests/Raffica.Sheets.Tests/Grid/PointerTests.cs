using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class PointerTests
{
    private readonly Workbook _workbook = new();
    private readonly Worksheet _sheet;

    public PointerTests() => _sheet = _workbook.AddSheet("S");

    private static CellRef Cell(string text) => CellRef.TryParse(text, out var cell) ? cell : throw new ArgumentException("Not a cell.", nameof(text));

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));

    private GridSheet Sheet() => GridSheet.Capture(_workbook, _sheet, int.MaxValue);

    private static GridHit On(string cell) => new(GridHitKind.Cell, Cell(cell));

    private static GridHit Column(string column) => new(GridHitKind.ColumnHeader, Cell(column + "1"));

    private static GridHit RowHeader(int number) => new(GridHitKind.RowHeader, new CellRef(number - 1, 0));

    private static GridSelection Press(GridSheet sheet, GridSelection selection, GridHit hit, bool shift = false, bool control = false) =>
        GridPointer.Press(sheet, selection, hit, shift, control);

    private static GridSelection Drag(GridSheet sheet, GridSelection selection, string over, GridHitKind pressed = GridHitKind.Cell) =>
        GridPointer.Drag(sheet, selection, pressed, Cell(over));

    private static GridSelection Start => GridSelection.At(Cell("F9"));

    [Fact]
    public void APressSelectsTheCellAndAPressOnAMergeItsWholeBlock()
    {
        _sheet.Merges.Add(Range("B2:C3"));
        var sheet = Sheet();

        var cell = Press(sheet, Start, On("D4"));
        var merge = Press(sheet, Start, On("B2"));

        Assert.Equal((Range("D4"), 0), (cell.Primary, cell.Others.Count));
        Assert.Equal(Cell("D4"), cell.Active);
        Assert.Equal(Range("B2:C3"), merge.Primary);
        Assert.Equal(Cell("B2"), merge.Start ?? merge.Active);
    }

    [Fact]
    public void APressOnNothingChangesNothing()
    {
        var selection = Start;

        Assert.Same(selection, Press(Sheet(), selection, default, shift: true));
    }

    [Fact]
    public void ADragOverAPartOfAMergeTakesAllOfIt()
    {
        _sheet.Merges.Add(Range("B2:C3"));
        var sheet = Sheet();

        var selection = Drag(sheet, Press(sheet, Start, On("A1")), "B2");

        Assert.Equal(Range("A1:C3"), selection.Primary);
        Assert.Equal(Cell("A1"), selection.Start ?? selection.Anchor);
    }

    [Fact]
    public void ADragFromAMergeKeepsAllOfIt()
    {
        _sheet.Merges.Add(Range("B2:C3"));
        var sheet = Sheet();

        var selection = Drag(sheet, Press(sheet, Start, On("B2")), "A1");

        Assert.Equal(Range("A1:C3"), selection.Primary);
        Assert.Equal((Cell("A1"), Cell("B2")), (selection.Active, selection.Start));
    }

    [Fact]
    public void ShiftExtendsFromTheAnchor()
    {
        var sheet = Sheet();
        var pressed = Press(sheet, Start, On("C3"));

        var down = Press(sheet, pressed, On("E5"), shift: true);
        var up = Press(sheet, down, On("A1"), shift: true);

        Assert.Equal((Range("C3:E5"), Cell("E5"), Cell("C3")), (down.Primary, down.Active, down.Anchor));
        Assert.Equal((Range("A1:C3"), Cell("A1"), Cell("C3")), (up.Primary, up.Active, up.Anchor));
    }

    [Fact]
    public void ControlAddsARange()
    {
        var sheet = Sheet();

        var first = Press(sheet, Start, On("A1"));
        var added = Press(sheet, first, On("C3"), control: true);
        var dragged = Drag(sheet, added, "D4");

        Assert.Equal(Range("C3:D4"), dragged.Primary);
        Assert.Equal([Range("A1")], dragged.Others);
    }

    [Fact]
    public void AHeaderSelectsWholeColumnsAndADragSeveral()
    {
        var sheet = Sheet();

        var column = Press(sheet, Start, Column("B"));
        var columns = GridPointer.Drag(sheet, column, GridHitKind.ColumnHeader, Cell("D20"));
        var back = GridPointer.Drag(sheet, columns, GridHitKind.ColumnEdge, Cell("A7"));
        var row = Press(sheet, Start, RowHeader(3));
        var rows = GridPointer.Drag(sheet, row, GridHitKind.RowHeader, Cell("H5"));

        Assert.Equal((Range("B1:B1048576"), Cell("B1")), (column.Primary, column.Start));
        Assert.Equal(Range("B1:D1048576"), columns.Primary);
        Assert.Equal(Range("A1:B1048576"), back.Primary);
        Assert.Equal(Range("A3:XFD3"), row.Primary);
        Assert.Equal(Range("A3:XFD5"), rows.Primary);
    }

    [Fact]
    public void AHeaderExtendsWithShiftAndAddsWithControl()
    {
        var sheet = Sheet();
        var pressed = Press(sheet, Start, On("B2"));

        var extended = Press(sheet, pressed, Column("D"), shift: true);
        var added = Press(sheet, pressed, new GridHit(GridHitKind.RowEdge, Cell("A5")), control: true);

        Assert.Equal((Range("B1:D1048576"), Cell("B2")), (extended.Primary, extended.Start));
        Assert.Equal(Range("A5:XFD5"), added.Primary);
        Assert.Equal([Range("B2")], added.Others);
    }

    [Fact]
    public void ARowPressedInASheetWithAHiddenFirstColumnBeginsInTheSecond()
    {
        _sheet.Columns.Add(new ColumnInfo(0, 0, 9, true, true, 0, []));

        var row = Press(Sheet(), Start, RowHeader(2));

        Assert.Equal(Cell("B2"), row.Start);
    }

    [Fact]
    public void TheCornerSelectsTheSheet()
    {
        var sheet = Sheet();

        var all = Press(sheet, Start, new GridHit(GridHitKind.Corner, default));

        Assert.Equal(Range("A1:XFD1048576"), all.Primary);
        Assert.Equal(Cell("F9"), all.Start);
        Assert.Same(all, GridPointer.Drag(sheet, all, GridHitKind.Corner, Cell("B2")));
    }

    [Fact]
    public void ADragBackToTheAnchorIsOneCellAgain()
    {
        var sheet = Sheet();
        var pressed = Press(sheet, Start, On("C3"));

        var back = Drag(sheet, Drag(sheet, pressed, "A5"), "C3");

        Assert.Equal((Range("C3"), Cell("C3"), Cell("C3")), (back.Primary, back.Active, back.Anchor));
        Assert.Null(back.Start);
    }

    // What Excel does beside the merges B2:D2 and F5:F7 (Docs/sheets-excel-check.md, "Headers beside merged cells"): the pointer takes exactly the lines whose
    // headers it was on, the keys take in whole merges, also when they go on from a header.
    [Theory]
    [InlineData("press D", "D1:D1048576", "D1")]
    [InlineData("press D, Shift+Right", "B1:E1048576", "D1")]
    [InlineData("press C", "C1:C1048576", "C1")]
    [InlineData("press C, Shift+Left", "A1:D1048576", "C1")]
    [InlineData("press B", "B1:B1048576", "B1")]
    [InlineData("press D, drag E", "D1:E1048576", "D1")]
    [InlineData("press A, drag B", "A1:B1048576", "A1")]
    [InlineData("press D, shift E", "D1:E1048576", "D1")]
    [InlineData("press E, control C", "E1:E1048576 C1:C1048576", "C1")]
    [InlineData("press 6", "A6:XFD6", "A6")]
    [InlineData("press 6, drag 8", "A6:XFD8", "A6")]
    [InlineData("press D9, Ctrl+Space", "B1:D1048576", "D9")]
    [InlineData("press D9, Ctrl+Space, Shift+Right", "B1:E1048576", "D9")]
    [InlineData("press A6, Shift+Space", "A5:XFD7", "A6")]
    public void HeadersBesideMergesAreTakenAsInExcel(string steps, string expected, string input)
    {
        var selection = Do(BesideMerges(), steps);

        Assert.Equal(expected, string.Join(' ', selection.Others.Append(selection.Primary)));
        Assert.Equal(Cell(input), selection.Input);
    }

    [Theory]
    [InlineData("press D, drag E, drag D", "D1:D1048576", "D1")]
    [InlineData("press D, drag A, drag D", "D1:D1048576", "D1")]
    [InlineData("press 6, drag 4, drag 8, drag 6", "A6:XFD6", "A6")]
    [InlineData("press D, shift B, shift D", "D1:D1048576", "D1")]
    public void ADragOverHeadersThatGoesBackToItsStartIsThatLineAlone(string steps, string expected, string input)
    {
        var selection = Do(BesideMerges(), steps);

        Assert.Equal((Range(expected), Cell(input)), (selection.Primary, selection.Input));
    }

    // A key that makes the selection smaller works on what is seen, so the merge comes in and goes as a whole.
    [Fact]
    public void KeysGoOnFromHeadersThatCutAMerge()
    {
        var sheet = BesideMerges();

        Assert.Equal(Range("B1:D1048576"), Do(sheet, "press D, drag E, Shift+Left").Primary);
        Assert.Equal(Range("E1:E1048576"), Do(sheet, "press E, drag C, Shift+Right").Primary);
        Assert.Equal(Range("A5:XFD8"), Do(sheet, "press 6, Shift+Down").Primary);
        Assert.Equal(Cell("B2"), Do(sheet, "press D, Down").Input);
    }

    [Fact]
    public void KeysGoOnFromAPressOnAMerge()
    {
        _sheet.Merges.Add(Range("B2:C3"));
        var sheet = Sheet();
        var merge = Press(sheet, Start, On("C3"));

        Assert.Equal(Range("B2:C4"), Key(merge, NavigationKey.Down, shift: true).Primary);
        Assert.Equal(Range("B2:D3"), Key(merge, NavigationKey.Right, shift: true).Primary);
        Assert.Equal(Range("B1:C3"), Key(merge, NavigationKey.Up, shift: true).Primary);
        Assert.Equal(GridSelection.At(Cell("B4")), Key(merge, NavigationKey.Enter));
        Assert.Equal(GridSelection.At(Cell("D2")), Key(merge, NavigationKey.Tab));

        GridSelection Key(GridSelection from, NavigationKey key, bool shift = false) => GridNavigator.Move(sheet, from, key, shift, control: false, pageRows: 10);
    }

    // The side that was dragged is the one that a key moves on.
    [Fact]
    public void KeysGoOnFromTheHeaderThatADragEndedOn()
    {
        var sheet = Sheet();
        var columns = Drag(sheet, Press(sheet, Start, Column("D")), "B1", GridHitKind.ColumnHeader);
        Assert.Equal(Range("B1:D1048576"), columns.Primary);
        Assert.Equal(Range("A1:D1048576"), Key(columns, NavigationKey.Left).Primary);
        Assert.Equal(Range("C1:D1048576"), Key(columns, NavigationKey.Right).Primary);

        var rows = Drag(sheet, Press(sheet, Start, RowHeader(6)), "A4", GridHitKind.RowHeader);
        Assert.Equal(Range("A4:XFD6"), rows.Primary);
        Assert.Equal(Range("A3:XFD6"), Key(rows, NavigationKey.Up).Primary);
        Assert.Equal(Range("A5:XFD6"), Key(rows, NavigationKey.Down).Primary);

        GridSelection Key(GridSelection from, NavigationKey key) => GridNavigator.Move(sheet, from, key, shift: true, control: false, pageRows: 10);
    }

    [Fact]
    public void EnterAndTabStayInALineThatCutsAMerge()
    {
        var sheet = BesideMerges();

        // The part of a merge that is selected has one turn, in both directions.
        var column = Do(sheet, "press D");
        Assert.Equal(["D2", "D3", "D2", "D1"], Inputs(sheet, column, "Enter", "Enter", "Shift+Enter", "Shift+Enter"));
        var row = Do(sheet, "press 6");
        Assert.Equal(["B6", "C6", "D6", "E6", "F6", "G6", "F6", "E6"], Inputs(sheet, row, "Tab", "Tab", "Tab", "Tab", "Tab", "Tab", "Shift+Tab", "Shift+Tab"));
        var rows = Do(sheet, "press 6, drag 8") with { Start = Cell("E8") };
        Assert.Equal(["F6", "F8", "G6", "F8", "F6", "E8"], Inputs(sheet, rows, "Enter", "Enter", "Enter", "Shift+Enter", "Shift+Enter", "Shift+Enter"));
    }

    // The value of a merge is in its first cell, so it counts for the column of that cell alone.
    [Fact]
    public void TheFiguresOfAColumnLeaveTheValueOfAMergeToItsFirstColumn()
    {
        _sheet.Cells.Set(1, 1, CellValue.Num(5));
        _sheet.Cells.Set(2, 3, CellValue.Num(7));
        var sheet = BesideMerges();

        Assert.Equal((1, 7.0), Figures("press D"));
        Assert.Equal((1, 5.0), Figures("press B"));
        Assert.Equal((2, 12.0), Figures("press D9, Ctrl+Space"));

        (long, double) Figures(string steps)
        {
            var stats = SelectionStats.Of(sheet, Do(sheet, steps), TestContext.Current.CancellationToken);
            return (stats.Count, stats.Sum);
        }
    }

    private GridSheet BesideMerges()
    {
        _sheet.Merges.Add(Range("B2:D2"));
        _sheet.Merges.Add(Range("F5:F7"));
        return Sheet();
    }

    private static string[] Inputs(GridSheet sheet, GridSelection selection, params string[] keys) =>
        [.. keys.Select(key => (selection = Step(sheet, selection, key)).Input.ToString())];

    private static GridSelection Do(GridSheet sheet, string steps) => steps.Split(", ").Aggregate(Start, (selection, step) => Step(sheet, selection, step));

    /// <summary>A key, or "press", "shift", "control" or "drag" with a column, a row or a cell.</summary>
    private static GridSelection Step(GridSheet sheet, GridSelection selection, string step)
    {
        if (step.Split(' ') is [var verb, var place])
        {
            var hit = int.TryParse(place, out var number) ? RowHeader(number) : char.IsDigit(place[^1]) ? On(place) : Column(place);
            return verb == "drag"
                ? GridPointer.Drag(sheet, selection, hit.Kind, hit.Cell)
                : Press(sheet, selection, hit, shift: verb == "shift", control: verb == "control");
        }

        var (key, shift) = step switch
        {
            "Ctrl+Space" => (NavigationKey.SelectColumn, false),
            "Shift+Space" => (NavigationKey.SelectRow, false),
            _ => (Enum.Parse<NavigationKey>(step.Split('+')[^1]), step.StartsWith("Shift+", StringComparison.Ordinal)),
        };
        return GridNavigator.Move(sheet, selection, key, shift, control: false, pageRows: 10);
    }
}
