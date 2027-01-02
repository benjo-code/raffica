using Raffica.Sheets.Bars;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Xunit;

namespace Raffica.SheetsApp.Tests.Bars;

public sealed class NameBoxTargetTests
{
    private static readonly WorkbookOutline s_outline = new(
        [
            Sheet(0, "Sheet1"),
            Sheet(1, "Sheet2"),
            Sheet(2, "It's"),
            Sheet(3, "Q1!A2"),
        ],
        [
            new NameEntry("Rate", null, "Sheet2!$B$4", false),
            new NameEntry("Block", null, "'It''s'!$A$1:$C$9", false),
            new NameEntry("Local", Nth(1), "Sheet2!$D$1", false),
            new NameEntry("Local", null, "Sheet1!$E$1", false),
            new NameEntry("Sum", null, "SUM(Sheet1!$A$1:$A$5)", false),
            new NameEntry("Two", null, "Sheet1!$A$1,Sheet1!$C$1", false),
            new NameEntry("Number", null, "0.19", false),
            new NameEntry("Gone", null, "#REF!", false),
            new NameEntry("Chain", null, "Rate", false),
            new NameEntry("Here", null, "$C$3", false),
        ],
        [new TableEntry(Nth(2), "Orders", Range("B2:D20"))],
        [],
        0,
        true);

    [Theory]
    [InlineData("b12", 0, "B12")]
    [InlineData(" B12 ", 0, "B12")]
    [InlineData("A1:C5", 0, "A1:C5")]
    [InlineData("C5:A1", 0, "A1:C5")]
    [InlineData("$A$1:$C5", 0, "A1:C5")]
    [InlineData("XFD1048576", 0, "XFD1048576")]
    [InlineData("Sheet2!A1", 1, "A1")]
    [InlineData("sheet2!b2:$c$3", 1, "B2:C3")]
    [InlineData("'It''s'!$A$1", 2, "A1")]
    [InlineData("'Q1!A2'!B7", 3, "B7")]
    [InlineData("Sheet2!$B:$C", 1, "B1:C1048576")]
    [InlineData("A:A", 0, "A1:A1048576")]
    [InlineData("3:5", 0, "A3:XFD5")]
    [InlineData("rate", 1, "B4")]
    [InlineData("Block", 2, "A1:C9")]
    [InlineData("local", 0, "E1")]
    [InlineData("Sheet2!Local", 1, "D1")]
    [InlineData("Here", 0, "C3")]
    [InlineData("ORDERS", 2, "B2:D20")]
    public void WhatNamesAPlaceIsFound(string text, int sheet, string range) =>
        Assert.Equal(new GoToTarget(Nth(sheet), Range(range)), NameBoxTarget.Parse(text, s_outline, activeSheet: Nth(0)));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!")]
    [InlineData("!A1")]
    [InlineData("XFE1")]
    [InlineData("A0")]
    [InlineData("A1048577")]
    [InlineData("A")]
    [InlineData("1")]
    [InlineData("A1:")]
    [InlineData("A1:B")]
    [InlineData("A:3")]
    [InlineData("A1:B2:C3")]
    [InlineData("$$A1")]
    [InlineData("A$$1")]
    [InlineData("A1$")]
    [InlineData("0:3")]
    [InlineData("A:XFE")]
    [InlineData("Missing!A1")]
    [InlineData("Sheet2!")]
    [InlineData("Sheet2")]
    [InlineData("'Sheet2!A1")]
    [InlineData("''!A1")]
    [InlineData("'Sheet2'A1")]
    [InlineData("Sheet1:Sheet2!A1")]
    [InlineData("[1]Sheet1!A1")]
    [InlineData("Sum")]
    [InlineData("Two")]
    [InlineData("Number")]
    [InlineData("Gone")]
    [InlineData("Chain")]
    [InlineData("Nothing")]
    public void WhatNamesNoPlaceIsNone(string text) => Assert.Null(NameBoxTarget.Parse(text, s_outline, activeSheet: Nth(0)));

    [Fact]
    public void TheSheetInViewComesFirst()
    {
        Assert.Equal(new GoToTarget(Nth(1), Range("D1")), NameBoxTarget.Parse("Local", s_outline, activeSheet: Nth(1)));
        Assert.Equal(new GoToTarget(Nth(1), Range("B12")), NameBoxTarget.Parse("B12", s_outline, activeSheet: Nth(1)));

        // A workbook without a sheet of cells shows none.
        Assert.Null(NameBoxTarget.Parse("B12", s_outline, activeSheet: SheetId.None));
        Assert.Equal(new GoToTarget(Nth(1), Range("B12")), NameBoxTarget.Parse("Sheet2!B12", s_outline, activeSheet: SheetId.None));
        Assert.Null(NameBoxTarget.Parse(new string('\'', 100_000), s_outline, activeSheet: Nth(0)));
        Assert.Null(NameBoxTarget.Parse(new string('A', 100_000), s_outline, activeSheet: Nth(0)));
    }

    private static SheetEntry Sheet(int index, string name) => new(Nth(index), index, name, SheetKind.Cells, SheetVisibility.Visible, false);

    private static CellRange Range(string text) => CellRange.TryParse(text, out var range) ? range : throw new ArgumentException("Not a range.", nameof(text));
}
