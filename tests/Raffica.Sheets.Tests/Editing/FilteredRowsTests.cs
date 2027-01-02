using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Editing.StructureTests;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>
/// Edits over rows that a filter hides: K1:K6 has the numbers 1 to 6, and the rows 3, 4 and 6 are hidden. Asked of Excel 16.0 build 20625 on 2026-12-29: what is cleared,
/// formatted or deleted is what the user sees.
/// </summary>
[Collection(WallClockGroup.Name)]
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

        Done(book.Editor.Clear(Nth(0), Range("K1:L6"), ClearWhat.Contents));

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
        Done(book.Editor.SetStyle(Nth(0), Range("K1:K7"), Red));
        Assert.Equal([Red, Red, 0, 0, Red, 0, Red], Styles(book));

        // Whole rows too.
        Done(book.Editor.SetStyle(Nth(0), Rows("A2:A5"), Bold));
        Assert.Equal([Red, Bold, 0, 0, Bold, 0, Red], Styles(book));

        book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("K1:K7")], [new ConditionalRule("expression", 9, null, false, null, ["K1>1"], [], null)]));
        book.Sheet.Validations.Add(new DataValidation([Range("K1:K7")], "custom", null, "K1<9", null, []));
        Done(book.Editor.Clear(Nth(0), Range("K1:K7"), ClearWhat.All));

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
        Done(book.Editor.SetStyle(Nth(0), Range("K3:K4"), Red));
        Done(book.Editor.Clear(Nth(0), Range("K3"), ClearWhat.Contents));

        Assert.Equal([0, 0, Red, Red, 0, 0, Bold], Styles(book));
        Assert.Equal([1, 2, 0, 4, 5, 6], Numbers(book));

        // Without a filter a user has hidden them, and Excel takes them like all others.
        book.Sheet.Unknown.Elements.Clear();
        Done(book.Editor.Clear(Nth(0), Range("K1:K6"), ClearWhat.All));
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

        Assert.Equal(refusal, book.Editor.Clear(Nth(0), Range(cells), what).Refusal);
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

        Assert.Equal(refusal, book.Editor.Delete(Nth(0), Range(cells), kind).Refusal);
        Assert.Equal(refusal == EditRefusal.None ? 1 : 0, book.Workbook.Changes.Count);
    }

    [Fact]
    public void MorePiecesThanCanBeFormattedAreRefused()
    {
        var book = Filtered();
        for (var row = 10; row < 2_100; row += 2)
        {
            Done(book.Editor.SetHidden(Nth(0), row, 1, rows: true, hidden: true));
        }

        Assert.Equal(EditRefusal.HiddenByFilter, book.Editor.SetStyle(Nth(0), Range("K1:K2100"), Red).Refusal);
        Done(book.Editor.SetStyle(Nth(0), Range("K1:K1900"), Red));
        Assert.Equal((Red, 0, Red), (book.StyleOf("K1890"), book.StyleOf("K1891"), book.StyleOf("K1892")));
        Done(book.Editor.Clear(Nth(0), Range("K1:K2100"), ClearWhat.Contents));
        Assert.Equal([0, 0, 3, 4, 0, 6], Numbers(book));
    }

    /// <summary>One edit over rows that a filter hides is the same as one for each piece that is seen.</summary>
    [Fact]
    public void AllPiecesTogetherAreAsEachAlone()
    {
        for (var seed = 1; seed <= 40; seed++)
        {
            var (together, apart) = (Mixed(seed, out var range, out var pieces), Mixed(seed, out _, out _));

            // Without the filter every hidden row counts too, so that each piece is what it says.
            apart.Sheet.Unknown.Elements.Clear();
            foreach (var edit in (Func<EditBook, CellRange, EditOutcome>[])
            [
                (book, cells) => book.Editor.SetStyle(Nth(0), cells, Red),
                (book, cells) => book.Editor.Clear(Nth(0), cells, ClearWhat.Formats),
                (book, cells) => book.Editor.SetStyle(Nth(0), cells, Bold),
                (book, cells) => book.Editor.Clear(Nth(0), cells, ClearWhat.All),
            ])
            {
                _ = edit(together, range);
                pieces.ForEach(piece => edit(apart, piece));
                Assert.Equal(Content(apart), Content(together));
            }
        }

        static string Content(EditBook book)
        {
            var sheet = book.Sheet;
            var cells = from row in Enumerable.Range(0, 70) from col in Enumerable.Range(0, 6) select $"{sheet.Cells.Contains(row, col)} {sheet.ShownStyle(new CellRef(row, col))} {sheet.Cells.Get(row, col)}";
            var rows = sheet.RowInfos.Select(row => $"{row.Key} {row.Value.Style}");
            var rules = sheet.ConditionalFormats.Select(rule => $"{string.Join(' ', rule.Ranges)} {string.Join(' ', rule.Rules.SelectMany(each => each.Formulas))}");
            return string.Join('\n', cells.Concat(rows).Concat(rules).Concat(sheet.Merges.Select(merge => merge.ToString())));
        }
    }

    // Rows and pieces once each: 1,000,000 rows in 1,000 pieces took a minute when every piece asked for all rows.
    [Theory]
    [InlineData("A11:C1000010")]
    [InlineData("A11:XFD100010")]
    public void ALongFilteredListIsFormattedAndClearedInTime(string cells)
    {
        var (book, range) = (Filtered(), Range(cells));
        var sheet = book.Sheet;
        var (style, hidden) = (new RowInfo(null, false, false, Bold, 0, false, []), new RowInfo(null, false, true, Bold, 0, false, []));
        for (var row = range.First.Row; row <= range.Last.Row; row++)
        {
            sheet.FillRow(row, row % (range.Rows / 990) == 0 ? hidden : style);
            if (row % 20 == 1)
            {
                sheet.Merges.Add(new CellRange(new CellRef(row, 0), new CellRef(row, 1)));
            }
        }

        for (var i = 0; i < 10; i++)
        {
            sheet.ConditionalFormats.Add(new ConditionalFormat([new CellRange(new CellRef(100 + i, 0), new CellRef(range.Last.Row, 0))], [new ConditionalRule("expression", 100 + i, null, false, null, ["A1>1"], [], null)]));
        }

        AssertInTime("style", () => Done(book.Editor.SetStyle(Nth(0), range, Red)));
        AssertInTime("clear", () => Done(book.Editor.Clear(Nth(0), range, ClearWhat.All)));

        static void AssertInTime(string what, Action action)
        {
            var watch = Stopwatch.StartNew();
            action();
            TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {watch.Elapsed.TotalMilliseconds:F0} ms");
            Assert.InRange(watch.Elapsed.TotalMilliseconds, 0, 10_000);
        }
    }

    [Fact]
    public void ATextGoesIntoRowsThatFollowEachOther()
    {
        var book = Filtered();
        Done(book.Editor.PasteText(Nth(0), At("K2"), "20\n30\n40\n50", CultureInfo.GetCultureInfo("en-US")));

        Assert.Equal([1, 20, 30, 40, 50, 6], Numbers(book));
    }

    // Hidden rows, styles of rows, columns and cells, merged cells and rules at random.
    private static EditBook Mixed(int seed, out CellRange range, out List<CellRange> pieces)
    {
        var (random, book) = (new Random(seed), Filtered());
        var sheet = book.Sheet;
        range = seed % 4 == 0 ? Range("A11:XFD60") : Range("B11:E60");
        pieces = [];
        sheet.Columns.Add(new ColumnInfo(2, 2, 9, false, false, seed % 2 == 0 ? Bold : Red, []));
        for (var row = 10; row < 60; row++)
        {
            var isHidden = row == 10 || random.Next(3) == 0;
            if (random.Next(3) == 0 || isHidden)
            {
                sheet.FillRow(row, new RowInfo(null, false, isHidden, random.Next(4) is var style and not 3 ? style : null, 0, false, []));
            }

            for (var col = 1; col < 5; col++)
            {
                if (random.Next(3) == 0)
                {
                    Done(book.Set(new CellRef(row, col).ToString(), row + col));
                }
            }

            if (!isHidden && random.Next(4) == 0)
            {
                sheet.Merges.Add(new CellRange(new CellRef(row, 3), new CellRef(row, 4)));
            }

            if (!isHidden)
            {
                var line = range with { First = range.First with { Row = row }, Last = range.Last with { Row = row } };
                if (pieces.Count > 0 && pieces[^1].Last.Row == row - 1)
                {
                    pieces[^1] = pieces[^1] with { Last = line.Last };
                }
                else
                {
                    pieces.Add(line);
                }
            }
        }

        foreach (var ranges in (CellRange[][])[[Range("A1:F70")], [Range("C15:C40"), Range("E8:F30")], [Range("B12")], [Range("D50:D55"), Range("B58:C65")]])
        {
            sheet.ConditionalFormats.Add(new ConditionalFormat(ranges, [new ConditionalRule("expression", 20 + sheet.ConditionalFormats.Count, null, false, null, ["C20>$A1"], [], null)]));
        }

        return book;
    }

    private static EditBook Filtered() => FillTests.Filtered();

    private static double[] Numbers(EditBook book) => [.. Enumerable.Range(1, 6).Select(row => book["K" + row].Number)];

    private static int[] Styles(EditBook book) => [.. Enumerable.Range(1, 7).Select(row => book.StyleOf("K" + row))];
}
