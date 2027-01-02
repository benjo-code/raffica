using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>One typed text for every cell of the selected ranges, as Ctrl+Enter makes it.</summary>
public sealed class RangeEntryTests
{
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");

    private static EditBook NewBook(string cells = "", string after = "") => new(StructureTests.Open(new XlsxBuilder().Sheet(cells, after: after).Build()).Workbook);

    private static EditOutcome Enter(EditBook book, string at, string typed, params string[] ranges) =>
        book.Editor.Enter(Nth(0), [.. ranges.Select(Range)], At(at), typed, s_german);

    [Fact]
    public void EveryCellOfTheRangesHasTheValueInOneStep()
    {
        var book = NewBook("<row r=\"2\"><c r=\"B2\"><v>7</v></c></row>");
        var outcome = Enter(book, "A1", "1,5", "A1:B2", "D4");
        Done(outcome);
        Assert.Equal([(Nth(0), Range("A1:B2")), (Nth(0), Range("D4"))], outcome.Changed);
        Assert.All((string[])["A1", "B1", "A2", "B2", "D4"], cell => Assert.Equal(CellValue.Num(1.5), book[cell]));
        Assert.Equal(CellKind.Empty, book["C1"].Kind);
        Done(book.Editor.Undo());
        Assert.Equal((CellKind.Empty, CellValue.Num(7), CellKind.Empty), (book["A1"].Kind, book["B2"], book["D4"].Kind));
        Assert.False(book.Editor.CanUndo);
        Assert.Equal(0, book.Editor.Failures);
    }

    [Fact]
    public void AFormulaFollowsFromTheCellItWasTypedIn()
    {
        var book = NewBook("<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><v>2</v></c></row>");
        Done(Enter(book, "C2", "=A1+$B$1", "C2:D3"));
        Assert.Equal(("A1+$B$1", "B1+$B$1", "A2+$B$1", "B2+$B$1"), (book.FormulaOf("C2"), book.FormulaOf("D2"), book.FormulaOf("C3"), book.FormulaOf("D3")));
        book.Run();
        Assert.Equal((CellValue.Num(3), CellValue.Num(4)), (book["C2"], book["D2"]));
        HistoryTests.AssertCalculated(book);
    }

    // Each cell reads the text with the format it has.
    [Fact]
    public void ACellForTextsTakesATextAndADateItsFormat()
    {
        var book = NewBook();
        var text = EditedStyle(book, 49);
        Done(book.Style("A2", text));
        Done(Enter(book, "A1", "24.12.2026", "A1:A2"));
        Assert.Equal((CellKind.Number, CellValue.Str("24.12.2026")), (book["A1"].Kind, book["A2"]));
        Assert.NotEqual(0, book.StyleOf("A1"));
        Assert.Equal(text, book.StyleOf("A2"));
        Assert.True(Enter(book, "A1", "0443", "A1:B1").KeptAsText);
    }

    [Fact]
    public void AnEmptyTextEmptiesTheCells()
    {
        var book = NewBook("<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1</f><v>1</v></c></row>");
        Done(Enter(book, "A1", string.Empty, "A1:B1"));
        Assert.Equal((CellKind.Empty, CellKind.Empty, null), (book["A1"].Kind, book["B1"].Kind, book.FormulaOf("B1")));
    }

    [Fact]
    public void CellsUnderAMergedOneAreLeftOut()
    {
        var book = NewBook(after: "<mergeCells count=\"1\"><mergeCell ref=\"A1:B2\"/></mergeCells>");
        Done(Enter(book, "A1", "x", "A1:C2"));
        Assert.Equal((CellValue.Str("x"), CellKind.Empty, CellKind.Empty, CellValue.Str("x")), (book["A1"], book["B1"].Kind, book["B2"].Kind, book["C2"]));
    }

    [Fact]
    public void RowsThatAFilterHidesStayAsTheyAre()
    {
        var book = FillTests.Filtered();
        Done(book.Editor.Enter(Nth(0), [Range("K1:K6")], At("K1"), "9", s_german));
        Assert.Equal([9, 9, 3, 4, 9, 6], Enumerable.Range(1, 6).Select(row => book["K" + row].Number));
    }

    [Theory]
    [InlineData("=1+", "A1:A2", EditRefusal.BadFormula)]
    [InlineData("1", "A1:C1048576", EditRefusal.TooLarge)]
    [InlineData("1", "E1:E2", EditRefusal.PartOfArray)]
    public void ARefusalChangesNothing(string typed, string range, EditRefusal expected)
    {
        var book = NewBook("<row r=\"1\"><c r=\"E1\"><f t=\"array\" ref=\"E1:E3\">{1;2;3}</f><v>1</v></c></row><row r=\"2\"><c r=\"E2\"><v>2</v></c></row><row r=\"3\"><c r=\"E3\"><v>3</v></c></row>");
        var before = book.Marks();
        Assert.Equal(expected, Enter(book, "A1", typed, range).Refusal);
        Assert.Equal(before, book.Marks());
    }

    [Fact]
    public void OneCellIsAnOrdinaryEntry()
    {
        var book = NewBook();
        Done(Enter(book, "A1", "2", "A1"));
        Assert.Equal(CellValue.Num(2), book["A1"]);
        Assert.Throws<ArgumentException>(() => Enter(book, "A1", "2"));
    }

    private static int EditedStyle(EditBook book, int numberFormat)
    {
        if (book.Workbook.Styles.CellFormats.Count == 0)
        {
            book.Workbook.Styles.AddCellFormat(new CellFormat(0, 0, 0, 0, 0, "<xf/>"));
        }

        return book.Workbook.Styles.AddCellFormat(new CellFormat(numberFormat, 0, 0, 0, 0, "<xf/>"));
    }
}
