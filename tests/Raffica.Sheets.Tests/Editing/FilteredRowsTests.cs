using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Editing.StructureTests;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// Edits over rows that a filter hides: K1:K6 has the numbers 1 to 6, and the rows 3, 4 and 6 are hidden. Asked of Excel 16.0 build 20625 on 2026-12-29: what is cleared,
/// formatted or deleted is what the user sees.
/// </summary>
public sealed class FilteredRowsTests
{
    [Fact]
    public void ClearedContentsAreThoseThatAreSeen()
    {
        var book = Filtered();
        Done(book.Set("L3", "a"));
        Done(book.Formula("L4", "K4"));
        Done(book.Formula("L5", "K5"));
        book.Sheet.Hyperlinks.Add(new Hyperlink(Range("L4"), "https://example.com/", null, null, null));
        book.Sheet.Hyperlinks.Add(new Hyperlink(Range("L5"), "https://example.com/", null, null, null));

        Done(book.Editor.Clear(0, Range("K1:L6"), ClearWhat.Contents));

        Assert.Equal([0, 0, 3, 4, 0, 6], Numbers(book));
        Assert.Equal((CellValue.Str("a"), "K4", null), (book["L3"], book.FormulaOf("L4"), book.FormulaOf("L5")));
        Assert.DoesNotContain(book.Sheet.Hyperlinks, link => link.Range == Range("L5"));
        Assert.Contains(book.Sheet.Hyperlinks, link => link.Range == Range("L4"));
        book.Run();
        HistoryTests.AssertCalculated(book);
        Done(book.Editor.Undo());
        Assert.Equal([1, 2, 3, 4, 5, 6], Numbers(book));
    }

    [Fact]
    public void FormatsAreThoseOfTheRowsThatAreSeen()
    {
        var book = Filtered();
        Done(book.Editor.SetStyle(0, Range("K1:K7"), Red));
        Assert.Equal([Red, Red, 0, 0, Red, 0, Red], Styles(book));

        // Whole rows too.
        Done(book.Editor.SetStyle(0, Rows("A2:A5"), Bold));
        Assert.Equal([Red, Bold, 0, 0, Bold, 0, Red], Styles(book));

        book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("K1:K7")], [new ConditionalRule("expression", 9, null, false, null, ["K1>1"], [], null)]));
        book.Sheet.Validations.Add(new DataValidation([Range("K1:K7")], "custom", null, "K1<9", null, []));
        Done(book.Editor.Clear(0, Range("K1:K7"), ClearWhat.All));

        Assert.Equal([0, 0, 0, 0, 0, 0, 0], Styles(book));
        Assert.Equal([0, 0, 3, 4, 0, 6], Numbers(book));
        var rule = Assert.Single(book.Sheet.ConditionalFormats, format => format.Rules[0].Priority == 9);
        Assert.Equal(("K3>1", 3), (rule.Rules[0].Formulas[0], rule.Ranges.Sum(range => range.Rows)));
        Assert.Equal("K3<9", book.Sheet.Validations[^1].Formula1);
    }

    [Fact]
    public void HiddenRowsAloneAreMeant()
    {
        var book = Filtered();
        Done(book.Editor.SetStyle(0, Range("K3:K4"), Red));
        Done(book.Editor.Clear(0, Range("K3"), ClearWhat.Contents));

        Assert.Equal([0, 0, Red, Red, 0, 0, Bold], Styles(book));
        Assert.Equal([1, 2, 0, 4, 5, 6], Numbers(book));

        // Without a filter a user has hidden them, and Excel takes them like all others.
        book.Sheet.Unknown.Elements.Clear();
        Done(book.Editor.Clear(0, Range("K1:K6"), ClearWhat.All));
        Assert.Equal([0, 0, 0, 0, 0, 0], Numbers(book));
    }

    [Theory]
    [InlineData("L2:L4", ClearWhat.Formats, EditRefusal.SplitsMerge)]
    [InlineData("L2:L4", ClearWhat.Contents, EditRefusal.None)]
    [InlineData("M1:M6", ClearWhat.Contents, EditRefusal.PartOfArray)]
    [InlineData("M1:M6", ClearWhat.Formats, EditRefusal.Nothing)]
    [InlineData("K1:K1048576", ClearWhat.Formats, EditRefusal.HiddenByFilter)]
    [InlineData("K1:K1048576", ClearWhat.Contents, EditRefusal.None)]
    public void WhatIsSeenInPartIsNotCut(string cells, ClearWhat what, EditRefusal refusal)
    {
        var book = Filtered();
        book.Sheet.Merges.Add(Range("L2:L3"));
        Done(book.Set("L2", "merged"));
        var id = book.Sheet.Formulas.Add(new CellFormula(FormulaKind.Array, "K2:K3*2", At("M2"), Range("M2:M3"), []));
        book.Sheet.Cells.SetFormula(1, 12, id);
        book.Calculator.Reset();
        book.Run();

        Assert.Equal(refusal, book.Editor.Clear(0, Range(cells), what).Refusal);
    }

    [Theory]
    [InlineData("A2:A5", ShiftKind.DeleteRows, EditRefusal.HiddenByFilter)]
    [InlineData("K2:K5", ShiftKind.DeleteCellsUp, EditRefusal.HiddenByFilter)]
    [InlineData("L2:L5", ShiftKind.DeleteCellsLeft, EditRefusal.HiddenByFilter)]
    [InlineData("A7:A8", ShiftKind.DeleteRows, EditRefusal.None)]
    [InlineData("L1", ShiftKind.DeleteColumns, EditRefusal.None)]
    public void HiddenRowsAreNotDeletedWithOthers(string cells, ShiftKind kind, EditRefusal refusal)
    {
        var book = Filtered();

        Assert.Equal(refusal, book.Editor.Delete(0, Range(cells), kind).Refusal);
        Assert.Equal(refusal == EditRefusal.None ? 1 : 0, book.Workbook.Shifts.Count);
    }

    [Fact]
    public void MorePiecesThanCanBeFormattedAreRefused()
    {
        var book = Filtered();
        for (var row = 10; row < 2_100; row += 2)
        {
            Done(book.Editor.SetHidden(0, row, 1, rows: true, hidden: true));
        }

        Assert.Equal(EditRefusal.HiddenByFilter, book.Editor.SetStyle(0, Range("K1:K2100"), Red).Refusal);
        Done(book.Editor.SetStyle(0, Range("K1:K1900"), Red));
        Assert.Equal((Red, 0, Red), (book.StyleOf("K1890"), book.StyleOf("K1891"), book.StyleOf("K1892")));
        Done(book.Editor.Clear(0, Range("K1:K2100"), ClearWhat.Contents));
        Assert.Equal([0, 0, 3, 4, 0, 6], Numbers(book));
    }

    [Fact]
    public void ATextGoesIntoRowsThatFollowEachOther()
    {
        var book = Filtered();
        Done(book.Editor.PasteText(0, At("K2"), "20\n30\n40\n50", CultureInfo.GetCultureInfo("en-US")));

        Assert.Equal([1, 20, 30, 40, 50, 6], Numbers(book));
    }

    private static EditBook Filtered() => FillTests.Filtered();

    private static double[] Numbers(EditBook book) => [.. Enumerable.Range(1, 6).Select(row => book["K" + row].Number)];

    private static int[] Styles(EditBook book) => [.. Enumerable.Range(1, 7).Select(row => book.StyleOf("K" + row))];
}
