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
}
