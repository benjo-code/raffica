using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Editing.StructureTests;

namespace Raffica.Sheets.Tests.Editing;

public sealed class FillTests
{
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    private static readonly Dictionary<string, (EditRefusal Refusal, Func<EditBook> Make, Func<EditBook, EditOutcome> Edit)> s_refused = new(StringComparer.Ordinal)
    {
        ["onto itself"] = (EditRefusal.Nothing, () => Sample(), book => Copy(book, "A2:B3", "A2")),
        ["nothing beside it to be filled"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.Fill(0, Range("A2:B3"), Range("A2:B3"), s_english)),
        ["no row above"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.FillDown(0, Range("A1:B1"))),
        ["no column on the left"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.FillRight(0, Range("A1:A3"))),
        ["what is there already"] = (EditRefusal.Nothing, () => Sample(), book => Copy(book, "K1:K2", "L1")),
        ["past the last row"] = (EditRefusal.TooLarge, () => Sample(), book => Copy(book, "A2:B3", "A1048576")),
        ["past the last column when it is turned"] = (EditRefusal.TooLarge, () => Sample(), book => Copy(book, "A2:A5", "XFC1", PasteWhat.Transposed)),
        ["more cells than a sheet can hold"] = (EditRefusal.TooLarge, () => Sample(), book => Copy(book, "A1", "K1:XFD1048576")),
        ["sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Sheet.IsLoaded = false), book => Copy(book, "A2", "K2", toSheet: 1)),
        ["target sheet not loaded"] = (EditRefusal.SheetNotLoaded, () => With(book => book.Workbook.Sheets[1].IsLoaded = false), book => Copy(book, "A2", "K2", toSheet: 1)),
        ["lost formulas"] = (EditRefusal.LostFormulas, () => With(book => book.Sheet.HasLostFormulas = true), book => Copy(book, "A2", "K2")),
        ["values where formulas were lost"] = (EditRefusal.LostFormulas, () => With(book => book.Sheet.HasLostFormulas = true), book => Copy(book, "A2", "K2", PasteWhat.Values)),
        ["history"] = (EditRefusal.DoesNotFitHistory, () => Sample(new EditOptions(MaxBytes: 1_000)), book => Copy(book, "A2:A8", "K2")),
        ["onto a part of an array formula"] = (EditRefusal.PartOfArray, () => Sample(), book => Copy(book, "A2", "D2")),
        ["filled over a part of a spill"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.FillDown(0, Range("C1:C3"))),
        ["onto a part of merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Copy(book, "A2", "H2")),
        ["a series of merged cells that does not fit"] = (EditRefusal.SplitsMerge, () => Sample(), book => book.Editor.Fill(0, Range("G1:H2"), Range("G1:H5"), s_english)),
        ["values into merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Copy(book, "A1:B2", "G1", PasteWhat.Values)),
        ["onto the header of a table"] = (EditRefusal.TableHeader, WithTable, book => Copy(book, "B6", "B1")),
        ["a whole table"] = (EditRefusal.CannotMove, WithTable, book => Copy(book, "A1:B4", "F1")),
        ["columns of a table to the side"] = (EditRefusal.CannotMove, WithTable, book => book.Editor.Fill(0, Range("D1"), Range("D1:F1"), s_english)),
        ["merged cells into a table"] = (EditRefusal.CannotMove, () => WithTableAnd(book => book.Sheet.Merges.Add(Range("G2:G3"))), book => Copy(book, "G2:G3", "A2")),
        ["a rule of a pivot table"] = (EditRefusal.CannotMove, () => With(book => book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("K1")], []) { OtherAttributes = [new RawAttr(string.Empty, "pivot", string.Empty, "1")] })),
            book => Copy(book, "K1", "K2")),
        ["a rule whose reference would leave the sheet"] = (EditRefusal.CannotMove, () => With(book => book.Sheet.Validations.Add(new DataValidation([Range("K5")], "custom", null, "K1>1", null, []))), book => Copy(book, "K5", "K2")),
        ["a turned formula that reads whole columns"] = (EditRefusal.CannotMove, () => With(book => book.Sheet.SetFormula(At("J5"), "SUM(K:K)")), book => Copy(book, "J5:J6", "L20", PasteWhat.Transposed)),
        ["a value that waits"] = (EditRefusal.NotCalculated, () => With(book => Done(book.Set("A8", 80))), book => Copy(book, "B8", "K2", PasteWhat.Values)),
        ["a value that cannot be calculated"] = (EditRefusal.NotCalculated, Stale, book => Copy(book, "C6", "K2", PasteWhat.Values)),
        ["a value that such a formula fills in"] = (EditRefusal.NotCalculated, () => With(book => Done(book.Set("A4", 3))), book => Copy(book, "C2", "K2", PasteWhat.Values)),
    };

    public static TheoryData<string> Refusals() => [.. s_refused.Keys];

    [Fact]
    public void FillDownShiftsRelativeReferences()
    {
        var book = Sample();
        Done(book.Formula("J2", "A2+$A$2+A$2+$A2+SUM($A$1:A1)"));
        Done(book.Formula("K2", "Sheet2!B2&\"A2\""));

        Done(book.Editor.FillDown(0, Range("J2:K4")));
        Assert.Equal(("A4+$A$2+A$2+$A4+SUM($A$1:A3)", "Sheet2!B4&\"A2\""), (book.FormulaOf("J4"), book.FormulaOf("K4")));
        book.Run();
        Assert.Equal(CellValue.Num(4 + 2 + 2 + 4 + 6), book["J4"]);
        HistoryTests.AssertCalculated(book);

        // One row takes what is above it, one column what is on its left.
        Done(book.Editor.FillDown(0, Range("J5:K5")));
        Assert.Equal("A5+$A$2+A$2+$A5+SUM($A$1:A4)", book.FormulaOf("J5"));
        Done(book.Editor.FillRight(0, Range("L5")));
        Assert.Equal("Sheet2!C5&\"A2\"", book.FormulaOf("L5"));
        Done(book.Editor.FillRight(0, Range("J5:K5")));
        Assert.Equal("B5+$A$2+B$2+$A5+SUM($A$1:B4)", book.FormulaOf("K5"));

        // What leaves the sheet is no reference any more.
        Done(Copy(book, "J2", "J1"));
        Assert.Equal("A1+$A$2+A$2+$A1+SUM(#REF!)", book.FormulaOf("J1"));

        // Down is not on: only the handle continues a series.
        Done(book.Editor.FillDown(0, Range("A2:A4")));
        Assert.Equal((CellValue.Num(2), CellValue.Num(2)), (book["A3"], book["A4"]));
        book.Run();
        HistoryTests.AssertCalculated(book);
    }

    [Fact]
    public void TheHandleContinuesWhatIsASeriesAndCopiesTheRest()
    {
        var book = Sample();
        Done(book.Set("K1", 2, "Mon", "Item 8", "text", true));
        Done(book.Formula("P1", "A1"));
        Done(book.Set("K2", 4, "Tue", "Item 9", "more", false));
        Done(book.Formula("P2", "A2"));
        Done(book.Style("K1:P1", Red));

        Done(book.Editor.Fill(0, Range("K1:P2"), Range("K1:P5"), s_english));
        Assert.Equal((CellValue.Num(10), CellValue.Str("Fri"), CellValue.Str("Item 12"), CellValue.Str("text"), CellValue.Bool(true), "A5"), (book["K5"], book["L5"], book["M5"], book["N5"], book["O5"], book.FormulaOf("P5")));
        Assert.Equal((Red, 0, Red), (book.StyleOf("K3"), book.StyleOf("K4"), book.StyleOf("P5")));
        Done(book.Editor.Undo());
        Assert.Equal((default, 0), (book["K3"], book.StyleOf("K3")));

        // Up it goes back, and to the side each row is on its own.
        Done(book.Set("K7", 10, 20));
        Done(book.Editor.Fill(0, Range("K7:L7"), Range("G7:L7"), s_english));
        Assert.Equal((CellValue.Num(-30), CellValue.Num(0)), (book["G7"], book["J7"]));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Fill(0, Range("K1:K2"), Range("K1:L5"), s_english));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Fill(0, Range("K1:K2"), Range("K2:K5"), s_english));
    }

    [Fact]
    public void OverlappingCopyReadsTheOldValues()
    {
        var book = Sample();

        Done(Copy(book, "A1:B4", "A2"));
        Assert.Equal((CellValue.Num(1), CellValue.Num(1), CellValue.Num(2), CellValue.Num(3), CellValue.Num(4), CellValue.Num(6)), (book["A1"], book["A2"], book["A3"], book["A4"], book["A5"], book["A6"]));
        Assert.Equal(("A2*2", "A5*2"), (book.FormulaOf("B2"), book.FormulaOf("B5")));
        book.Run();
        HistoryTests.AssertCalculated(book);
        Done(book.Editor.Undo());

        // Up as well, and to the side.
        Done(Copy(book, "A4:A6", "A3"));
        Assert.Equal((CellValue.Num(4), CellValue.Num(5), CellValue.Num(6), CellValue.Num(6)), (book["A3"], book["A4"], book["A5"], book["A6"]));
        Done(book.Editor.Undo());
        Done(book.Set("J1", 1, 2, 3));
        Done(Copy(book, "J1:L1", "K1", PasteWhat.Values));
        Assert.Equal((CellValue.Num(1), CellValue.Num(1), CellValue.Num(2), CellValue.Num(3)), (book["J1"], book["K1"], book["L1"], book["M1"]));
        Done(book.Editor.Undo());

        // Turned about its own corner.
        Done(book.Set("J2", 4, 5, 6));
        Done(Copy(book, "J1:L2", "J1", PasteWhat.Transposed));
        Assert.Equal((CellValue.Num(1), CellValue.Num(4), CellValue.Num(3), CellValue.Num(6)), (book["J1"], book["K1"], book["J3"], book["K3"]));
    }

    [Fact]
    public void ATargetThatIsAMultipleIsFilledWithCopies()
    {
        var book = Sample();

        Done(Copy(book, "A1:B2", "J1:M6"));
        Assert.Equal((CellValue.Num(1), CellValue.Num(2), "J5*2", "L6*2"), (book["L5"], book["J6"], book.FormulaOf("K5"), book.FormulaOf("M6")));
        book.Run();
        Assert.Equal((CellValue.Num(2), CellValue.Num(4)), (book["K5"], book["M6"]));
        Done(book.Editor.Undo());

        // Any other one only says where the copy begins.
        Done(Copy(book, "A1:B2", "J1:M5"));
        Assert.Equal((CellValue.Num(1), default, default), (book["J1"], book["L1"], book["J3"]));
        Done(book.Editor.Undo());
        AssertSame(Sample().Workbook, book.Workbook);
    }

    [Fact]
    public void WhatIsCopiedIsWhatWasAskedFor()
    {
        var book = Sample();
        Done(book.Style("B2", Red));

        Done(Copy(book, "B2", "J1", PasteWhat.Values));
        Done(Copy(book, "B2", "J2", PasteWhat.Formulas));
        Done(Copy(book, "B2", "J3", PasteWhat.Formats));
        Done(Copy(book, "B2", "J4", PasteWhat.All));
        Assert.Equal((CellValue.Num(4), null, 0), (book["J1"], book.FormulaOf("J1"), book.StyleOf("J1")));
        Assert.Equal(("I2*2", 0), (book.FormulaOf("J2"), book.StyleOf("J2")));
        Assert.Equal((default, null, Red), (book["J3"], book.FormulaOf("J3"), book.StyleOf("J3")));
        Assert.Equal(("I4*2", Red), (book.FormulaOf("J4"), book.StyleOf("J4")));
        Assert.Throws<ArgumentOutOfRangeException>(() => Copy(book, "B2", "J1", (PasteWhat)9));

        // Values of a spill are values, and the whole of it spills again.
        Done(Copy(book, "C1:C4", "K1", PasteWhat.Values));
        Done(Copy(book, "C1:C4", "L1"));
        book.Run();
        Assert.Equal((CellValue.Num(4), null, null), (book["K4"], book.FormulaOf("K1"), book.Calculator.SpillOf(0, At("K1"))));
        Assert.Equal("SEQUENCE(J4)", book.FormulaOf("L1"));
        HistoryTests.AssertCalculated(book);
    }

    [Fact]
    public void ATurnedCopyTurnsItsReferences()
    {
        var book = Sample();
        Done(book.Formula("J1", "K1+$A$3+L2"));
        Done(book.Set("K1", 7));

        Done(Copy(book, "J1:K1", "J10", PasteWhat.Transposed));

        // J1 is one column beside K1, so J10 is one row above J11.
        Assert.Equal(("J11+$A$3+K12", CellValue.Num(7)), (book.FormulaOf("J10"), book["J11"]));
        book.Run();
        HistoryTests.AssertCalculated(book);
    }

    // A scale compares all its cells, so the copies are a scale of their own; filled on they belong to it.
    [Fact]
    public void AColourScaleGoesOnOnlyWhereItIsFilledOn()
    {
        const string Scale = "<colorScale><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FFFF0000\"/><color rgb=\"FF00FF00\"/></colorScale>";
        var book = With(book =>
        {
            book.Sheet.ConditionalFormats.Clear();
            book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("A1:A4")], [new ConditionalRule("colorScale", 1, null, false, null, [], [], Scale)]));
        });

        Done(Copy(book, "A1:A4", "K1"));
        Assert.Equal(["A1:A4", "K1:K4"], book.Sheet.ConditionalFormats.Select(format => string.Join(' ', format.Ranges)));
        Assert.Equal([1, 2], book.Sheet.ConditionalFormats.Select(format => format.Rules[0].Priority));
        Done(book.Editor.Undo());
        Done(book.Editor.Fill(0, Range("A1:A4"), Range("A1:A8"), s_english));
        Assert.Equal(["A1:A8"], book.Sheet.ConditionalFormats.Select(format => string.Join(' ', format.Ranges)));
    }

    public static TheoryData<string> Edits() => ["down", "right", "series", "columns", "copy", "sheet", "values", "formulas", "formats", "transposed", "multiple", "overlap", "rows"];

    [Theory]
    [MemberData(nameof(Edits))]
    public void UndoGivesTheWorkbookBack(string name)
    {
        var (original, edited, book) = (Sample(), Sample(), Sample());
        Done(Edit(edited));
        edited.Run();
        HistoryTests.AssertCalculated(edited);
        Assert.NotEmpty(WorkbookComparer.Differences(original.Workbook, edited.Workbook));

        Done(Edit(book));
        Assert.Equal((1, 0), (book.Editor.HistorySteps, book.Workbook.Shifts.Count));
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Undo());
            book.Run();
            AssertSame(original.Workbook, book.Workbook);
            HistoryTests.AssertCalculated(book);
            Done(book.Editor.Redo());
            book.Run();
            AssertSame(edited.Workbook, book.Workbook);
            HistoryTests.AssertCalculated(book);
        }

        EditOutcome Edit(EditBook each) => name switch
        {
            "down" => each.Editor.FillDown(0, Range("A5:B8")),
            "right" => each.Editor.FillRight(0, Range("A6:B8")),
            "series" => each.Editor.Fill(0, Range("A5:B8"), Range("A5:B15"), s_english),
            "columns" => each.Editor.Fill(0, Columns("A1:B1"), Columns("A1:F1"), s_english),
            "copy" => Copy(each, "A1:D8", "J5"),
            "sheet" => Copy(each, "A1:H8", "B3", toSheet: 1),
            "values" => Copy(each, "A1:D8", "J5", PasteWhat.Values),
            "formulas" => Copy(each, "A1:D8", "J10", PasteWhat.Formulas),
            "formats" => Copy(each, "A1:G8", "J5", PasteWhat.Formats),
            "transposed" => Copy(each, "A1:B8", "J5", PasteWhat.Transposed),
            "multiple" => Copy(each, "A1:B2", "J1:O8"),
            "overlap" => Copy(each, "A3:B6", "A4"),
            _ => each.Editor.Copy(0, Rows("A6:A7"), 0, Rows("A10:A13"), PasteWhat.All),
        };
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void EveryRefusalLeavesTheWorkbookAsItWas(string name)
    {
        var (refusal, make, edit) = s_refused[name];
        AssertRefused(refusal, make, edit);
    }

    // Nothing is pushed off by a copy, no formula is typed, and tables are not moved.
    [Fact]
    public void EveryRefusalThatAppliesIsTested() => Assert.Equal(
        Enum.GetValues<EditRefusal>().Except([EditRefusal.None, EditRefusal.BadFormula, EditRefusal.SplitsTable, EditRefusal.WouldPushCellsOff]).Order(),
        s_refused.Values.Select(each => each.Refusal).Distinct().Order());

    // A value that is pasted is one for good: it is only taken when it is right.
    [Fact]
    public void AValueIsPastedOnceItIsCalculated()
    {
        var book = Sample();
        Done(book.Set("A8", 80));
        Assert.Equal(EditRefusal.NotCalculated, Copy(book, "B8", "K2", PasteWhat.Values).Refusal);

        book.Run();
        Done(Copy(book, "B8", "K2", PasteWhat.Values));
        Assert.Equal(CellValue.Num(160), book["K2"]);
    }

    [Fact]
    public async Task CopiesAreSaved()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        await File.WriteAllBytesAsync(path, TableFile().Build(), TestContext.Current.CancellationToken);
        using var file = XlsxFile.Open(path);
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        book.Calculator.MarkAll();
        book.Run();

        Done(book.Editor.Fill(0, Range("B2:B4"), Range("B2:B12"), s_english));
        Done(Copy(book, "B6", "H6:H9"));
        Done(Copy(book, "B2:B4", "J1", PasteWhat.Transposed));
        book.Run();
        Assert.Equal((CellValue.Num(110), CellValue.Num(20)), (book["B12"], book["K1"]));
        await SaveAndCompare(file);
        while (book.Editor.CanUndo)
        {
            Done(book.Editor.Undo());
        }

        book.Run();
        await SaveAndCompare(file);
    }

    private static EditOutcome Copy(EditBook book, string cells, string to, PasteWhat what = PasteWhat.All, int toSheet = 0) => book.Editor.Copy(0, Range(cells), toSheet, Range(to), what);

    private static EditBook WithTableAnd(Action<EditBook> change)
    {
        var book = WithTable();
        change(book);
        return book;
    }

    private static EditBook Stale()
    {
        var calculated = new CalculatedBook("Sheet1", "Sheet2").Fill("A1", 1).Fill("C6", "=NOSUCHFUNCTION(A1)", 7).Open();
        calculated.Run();
        calculated.EditAndRun("A1", 2);
        return new EditBook(calculated);
    }
}
