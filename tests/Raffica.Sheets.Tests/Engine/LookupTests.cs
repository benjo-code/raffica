using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Engine.Functions;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>What the lookups and their like read, and what of them is refused; their values are compared with Excel in <see cref="ExcelFunctionTests"/>.</summary>
public sealed class LookupTests
{
    private static CalcBook Table() => CalcBook.With(("A1", 1), ("B1", "a"), ("C1", 10), ("A2", 2), ("B2", "b"), ("C2", 20), ("A3", 3), ("B3", "c"), ("C3", 30));

    [Theory]
    [InlineData("MATCH(2,A1:A3,0)", "A1:A3")]
    [InlineData("_xlfn.XMATCH(2,A1:A3)", "A1:A3")]
    [InlineData("VLOOKUP(2,A1:C3,3,FALSE)", "A1:A3 C2")]
    [InlineData("_xlfn.XLOOKUP(2,A1:A3,C1:C3)", "A1:A3 C2")]
    [InlineData("INDEX(A1:C3,2,3)", "C2")]
    [InlineData("SUM(OFFSET(A1,1,2))", "C2")]
    [InlineData("ROW(B2)+COLUMN(B2)+ROWS(A1:C3)+COLUMNS(A1:C3)", "")]
    [InlineData("INDIRECT(\"C3\")", "C3")]
    public void OnlyWhatIsSearchedAndTakenIsRead(string formula, string read)
    {
        var watcher = new Watcher();

        var outcome = Table().Evaluator.Calculate(Tree(Table(), formula), Nth(0), CalcBook.At("E5"), isArray: false, watcher, out _);

        Assert.Equal(Outcome.Calculated, outcome);
        Assert.Equal(read, string.Join(' ', watcher.Read));
    }

    [Theory]
    [InlineData("INDIRECT(\"R2C3\",FALSE)", 20)]
    [InlineData("INDIRECT(\"R2C3\",)", 20)]
    [InlineData("INDIRECT(\"R[1]C[1]\",FALSE)", 20)]
    [InlineData("SUM(INDIRECT(\"C3\",FALSE))", 60)]
    public void R1C1WithEnglishLettersIsRead(string formula, int value)
    {
        Assert.Equal(value, Table().One(formula, "B1", isArray: false).Number);
    }

    [Theory]
    [InlineData("INDIRECT(\"Z2S3\",FALSE)")]
    [InlineData("INDIRECT(\"Z(1)S\",FALSE)")]
    [InlineData("INDIRECT(\"Table1[Name]\")")]
    [InlineData("SUM(OFFSET(A1,{1,2},0))")]
    [InlineData("_xlfn.XMATCH(\"a\",B1:B3,3)")]
    [InlineData("_xlfn.XLOOKUP(\"a\",B1:B3,C1:C3,,3)")]
    public void WhatCannotBeDoneAsExcelDoesItIsRefused(string formula)
    {
        var book = Table();

        Assert.Equal(Outcome.Refused, book.Evaluator.Calculate(Tree(book, formula), Nth(0), CalcBook.At("E5"), isArray: false, null, out var result));
        Assert.Null(result);
    }

    [Fact]
    public void ALongSearchOfAPatternCanBeInterrupted()
    {
        var book = Table();
        book.Set("D1", new string('a', 30_000));
        var watcher = new Watcher { IsInterrupted = true };

        var outcome = book.Evaluator.Calculate(Tree(book, "_xlfn.XMATCH(\"*\"&REPT(\"a\",8000)&\"b\",D1,2)"), Nth(0), CalcBook.At("E5"), isArray: false, watcher, out _);

        Assert.Equal(Outcome.Interrupted, outcome);
    }

    [Fact]
    public void APatternChecksForAnInterruptWithinOneText()
    {
        var checks = 0;
        var pattern = Wildcards.Whole("*" + new string('a', 100) + "b*", () => checks++);

        Assert.False(pattern(new string('a', 10_000)));
        Assert.InRange(checks, 5, 20);
    }

    [Fact]
    public void ASubtotalLeavesOutCellsThatAreSubtotalsOfEitherKind()
    {
        var book = Table();
        var sheet = book.Workbook.Sheets[0];
        sheet.SetFormula(CalcBook.At("C4"), "_xlfn.AGGREGATE(9,4,C1:C3)");
        sheet.SetResult(CalcBook.At("C4"), CellValue.Num(60));
        book.Set("C5", "=1+SUBTOTAL(9,C1:C3)");
        book.Set("C6", "=LEN(\"SUBTOTAL(\")");

        Assert.Equal(69, book.One("SUBTOTAL(9,C1:C6)", "E5").Number);
    }

    [Fact]
    public void WithAFilterAndAHiddenRowOnlyTheSubtotalsThatLeaveHiddenRowsOutAreCalculated()
    {
        var book = Table();
        var sheet = book.Workbook.Sheets[0];
        sheet.SetRow(1, new RowInfo(null, false, true, null, 0, false, []));
        sheet.Unknown.Elements.Add(new UnknownElement("autoFilter", "<autoFilter ref=\"A1:C3\"><filterColumn colId=\"0\"/></autoFilter>"));

        Assert.Equal(Outcome.Refused, book.Evaluator.Calculate(Tree(book, "SUBTOTAL(9,C1:C3)"), Nth(0), CalcBook.At("E5"), isArray: false, null, out _));
        Assert.Equal(40, book.One("SUBTOTAL(109,C1:C3)", "E5").Number);
    }

    private static FormulaTree Tree(CalcBook book, string formula) => new TreeCache(book.Workbook).Of(Nth(0), CalcBook.At("E5"), formula);

    private sealed class Watcher : IReadWatcher
    {
        public List<string> Read { get; } = [];

        public bool IsInterrupted { get; init; }

        public void Reads(SheetId sheet, CellRange range) =>
            Read.Add(range.First == range.Last ? Name(range.First) : $"{Name(range.First)}:{Name(range.Last)}");

        private static string Name(CellRef cell) => $"{(char)('A' + cell.Col)}{cell.Row + 1}";
    }
}
