using System.Diagnostics;
using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Fill;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;
using static Raffica.Sheets.Tests.Editing.StructureTests;

namespace Raffica.Sheets.Tests.Editing;

[Collection(WallClockGroup.Name)]
public sealed class FillTests
{
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    private static readonly Dictionary<string, (Reason Reason, Func<EditBook> Make, Func<EditBook, EditOutcome> Edit)> s_refused = new(StringComparer.Ordinal)
    {
        ["onto itself"] = (EditRefusal.Nothing, () => Sample(), book => Copy(book, "A2:B3", "A2")),
        ["nothing beside it to be filled"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.Fill(Nth(0), Range("A2:B3"), Range("A2:B3"), s_english)),
        ["no row above"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.FillDown(Nth(0), Range("A1:B1"))),
        ["no column on the left"] = (EditRefusal.Nothing, () => Sample(), book => book.Editor.FillRight(Nth(0), Range("A1:A3"))),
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
        ["filled over a part of a spill"] = (EditRefusal.PartOfArray, () => Sample(), book => book.Editor.FillDown(Nth(0), Range("C1:C3"))),
        ["onto a part of merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Copy(book, "A5:B6", "F2")),
        ["formulas onto a part of merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Copy(book, "A5:B6", "F2", PasteWhat.Formulas)),
        ["a value into merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Copy(book, "A2", "G1", PasteWhat.Values)),
        ["filled over merged cells"] = (EditRefusal.SplitsMerge, () => With(book => book.Sheet.Merges.Add(Range("K3:K4"))), book => book.Editor.FillDown(Nth(0), Range("K1:L5"))),
        ["the handle over merged cells"] = (EditRefusal.SplitsMerge, () => With(book => book.Sheet.Merges.Add(Range("K3:K4"))), book => book.Editor.Fill(Nth(0), Range("K1:L1"), Range("K1:L5"), s_english)),
        ["a value that waits into merged cells"] = (EditRefusal.NotCalculated, () => With(book => Done(book.Set("A8", 80))), book => Copy(book, "B8", "G1")),
        ["a series of merged cells that does not fit"] = (EditRefusal.SplitsMerge, () => Sample(), book => book.Editor.Fill(Nth(0), Range("G1:H2"), Range("G1:H5"), s_english)),
        ["values into merged cells"] = (EditRefusal.SplitsMerge, () => Sample(), book => Copy(book, "A1:B2", "G1", PasteWhat.Values)),
        ["a number onto the totals of a table"] = (EditRefusal.TableTotals, () => new EditBook(TotalsRowTests.Open().Workbook), book => Copy(book, "B2", "A5")),
        ["onto the header of a table"] = (EditRefusal.TableHeader, WithTable, book => Copy(book, "B6", "B1")),
        ["a whole table"] = (MoveObstacle.Table, WithTable, book => Copy(book, "A1:B4", "F1")),
        ["columns of a table to the side"] = (MoveObstacle.Table, WithTable, book => book.Editor.Fill(Nth(0), Range("D1"), Range("D1:F1"), s_english)),
        ["merged cells into a table"] = (MoveObstacle.Table, () => WithTableAnd(book => book.Sheet.Merges.Add(Range("G2:G3"))), book => Copy(book, "G2:G3", "A2")),
        ["a rule of a pivot table"] = (MoveObstacle.PivotTable, () => With(book => book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("K1")], []) { OtherAttributes = [new RawAttr(string.Empty, "pivot", string.Empty, "1")] })),
            book => Copy(book, "K1", "K2")),
        ["a rule whose reference would leave the sheet"] = (MoveObstacle.Rule, () => With(book => book.Sheet.Validations.Add(new DataValidation([Range("K5")], "custom", null, "K1>1", null, []))), book => Copy(book, "K5", "K2")),
        ["a turned formula that reads whole columns"] = (MoveObstacle.Formula, () => With(book => book.Sheet.SetFormula(At("J5"), "SUM(K:K)")), book => Copy(book, "J5:J6", "L20", PasteWhat.Transposed)),
        ["a formula with a name of its sheet"] = (MoveObstacle.Formula, () => WithRates("Alone*2"), book => Copy(book, "J5", "A1", toSheet: 1)),
        ["shared formulas with a name of their sheet"] = (MoveObstacle.Formula, () => WithRates("Alone*2", isShared: true), book => Copy(book, "J5:J6", "A1", toSheet: 1)),
        ["an array formula with a name of its sheet"] = (MoveObstacle.Formula, () => With(book => { WithRate(book); WithArray(book, "Alone*A1:A2"); }), book => Copy(book, "J5:J6", "A1", toSheet: 1)),
        ["a turned formula with a name of its sheet"] = (MoveObstacle.Formula, () => WithRates("Alone*2"), book => Copy(book, "J5:J6", "A1", PasteWhat.Transposed, 1)),
        ["a colour rule with a name of its sheet"] = (MoveObstacle.Rule, () => WithRule("Alone>5"), book => Copy(book, "K5", "A1", PasteWhat.Formats, 1)),
        ["a limit of a colour scale with a name of its sheet"] = (MoveObstacle.Rule, () => WithScale("Alone"), book => Copy(book, "K5", "A1", toSheet: 1)),
        ["a validation with a name of its sheet"] = (MoveObstacle.Rule, () => With(book => { WithRate(book); book.Sheet.Validations.Add(new DataValidation([Range("K5")], "list", null, "Alone", null, [])); }), book => Copy(book, "K5", "A1", toSheet: 1)),
        ["filled over rows that a filter hides"] = (EditRefusal.HiddenByFilter, () => Filtered(), book => book.Editor.FillDown(Nth(0), Range("K2:K5"))),
        ["the handle over rows that a filter hides"] = (EditRefusal.HiddenByFilter, () => Filtered(), book => book.Editor.Fill(Nth(0), Range("K2"), Range("K2:K5"), s_english)),
        ["copied from rows that a filter hides"] = (EditRefusal.HiddenByFilter, () => Filtered(), book => Copy(book, "K1:K6", "A1", PasteWhat.Values, 1)),
        ["formats several times onto rows that a filter hides"] = (EditRefusal.HiddenByFilter, () => Filtered(), book => Copy(book, "A8", "K3:K4", PasteWhat.Formats)),
        ["rows that the filter of a table hides"] = (EditRefusal.HiddenByFilter, () => FilteredTable(), book => Copy(book, "B6", "B2:B3")),
        ["rows that a filter with criteria elsewhere hides"] = (EditRefusal.HiddenByFilter, () => Filtered("<sheetPr filterMode=\"1\" xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"/>"), book => book.Editor.FillDown(Nth(0), Range("K2:K5"))),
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

        Done(book.Editor.FillDown(Nth(0), Range("J2:K4")));
        Assert.Equal(("A4+$A$2+A$2+$A4+SUM($A$1:A3)", "Sheet2!B4&\"A2\""), (book.FormulaOf("J4"), book.FormulaOf("K4")));
        book.Run();
        Assert.Equal(CellValue.Num(4 + 2 + 2 + 4 + 6), book["J4"]);
        HistoryTests.AssertCalculated(book);

        // One row takes what is above it, one column what is on its left.
        Done(book.Editor.FillDown(Nth(0), Range("J5:K5")));
        Assert.Equal("A5+$A$2+A$2+$A5+SUM($A$1:A4)", book.FormulaOf("J5"));
        Done(book.Editor.FillRight(Nth(0), Range("L5")));
        Assert.Equal("Sheet2!C5&\"A2\"", book.FormulaOf("L5"));
        Done(book.Editor.FillRight(Nth(0), Range("J5:K5")));
        Assert.Equal("B5+$A$2+B$2+$A5+SUM($A$1:B4)", book.FormulaOf("K5"));

        // What leaves the sheet is no reference any more.
        Done(Copy(book, "J2", "J1"));
        Assert.Equal("A1+$A$2+A$2+$A1+SUM(#REF!)", book.FormulaOf("J1"));

        // Down is not on: only the handle continues a series.
        Done(book.Editor.FillDown(Nth(0), Range("A2:A4")));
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

        Done(book.Editor.Fill(Nth(0), Range("K1:P2"), Range("K1:P5"), s_english));
        Assert.Equal((CellValue.Num(10), CellValue.Str("Fri"), CellValue.Str("Item 12"), CellValue.Str("text"), CellValue.Bool(true), "A5"), (book["K5"], book["L5"], book["M5"], book["N5"], book["O5"], book.FormulaOf("P5")));
        Assert.Equal((Red, 0, Red), (book.StyleOf("K3"), book.StyleOf("K4"), book.StyleOf("P5")));
        Done(book.Editor.Undo());
        Assert.Equal((default, 0), (book["K3"], book.StyleOf("K3")));

        // Up it goes back, and to the side each row is on its own.
        Done(book.Set("K7", 10, 20));
        Done(book.Editor.Fill(Nth(0), Range("K7:L7"), Range("G7:L7"), s_english));
        Assert.Equal((CellValue.Num(-30), CellValue.Num(0)), (book["G7"], book["J7"]));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Fill(Nth(0), Range("K1:K2"), Range("K1:L5"), s_english));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.Fill(Nth(0), Range("K1:K2"), Range("K2:K5"), s_english));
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
        Assert.Equal((CellValue.Num(4), null, null), (book["K4"], book.FormulaOf("K1"), book.Calculator.SpillOf(Nth(0), At("K1"))));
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
        Done(book.Editor.Fill(Nth(0), Range("A1:A4"), Range("A1:A8"), s_english));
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
        Assert.Equal((1, 0), (book.Editor.HistorySteps, book.Workbook.Changes.Count));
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
            "down" => each.Editor.FillDown(Nth(0), Range("A5:B8")),
            "right" => each.Editor.FillRight(Nth(0), Range("A6:B8")),
            "series" => each.Editor.Fill(Nth(0), Range("A5:B8"), Range("A5:B15"), s_english),
            "columns" => each.Editor.Fill(Nth(0), Columns("A1:B1"), Columns("A1:F1"), s_english),
            "copy" => Copy(each, "A1:D8", "J5"),
            "sheet" => Copy(each, "A1:H8", "B3", toSheet: 1),
            "values" => Copy(each, "A1:D8", "J5", PasteWhat.Values),
            "formulas" => Copy(each, "A1:D8", "J10", PasteWhat.Formulas),
            "formats" => Copy(each, "A1:G8", "J5", PasteWhat.Formats),
            "transposed" => Copy(each, "A1:B8", "J5", PasteWhat.Transposed),
            "multiple" => Copy(each, "A1:B2", "J1:O8"),
            "overlap" => Copy(each, "A3:B6", "A4"),
            _ => each.Editor.Copy(Nth(0), Rows("A6:A7"), Nth(0), Rows("A10:A13"), PasteWhat.All),
        };
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void EveryRefusalLeavesTheWorkbookAsItWas(string name)
    {
        var (refusal, make, edit) = s_refused[name];
        AssertRefused(refusal, make, edit);
    }

    // The editor never says that a file is cut short. Nothing is pushed off by a copy, no formula is typed, tables are not moved, and the file is not asked.
    [Fact]
    public void EveryRefusalThatAppliesIsTested() => Assert.Equal(
        Enum.GetValues<EditRefusal>().Except([EditRefusal.None, EditRefusal.Truncated, EditRefusal.BadFormula, EditRefusal.SplitsTable, EditRefusal.WouldPushCellsOff, EditRefusal.FileNotReadable, .. OfSheets]).Order(),
        s_refused.Values.Select(each => each.Reason.Refusal).Distinct().Order());

    // Asked of Excel 16.0 build 20625 on 2026-12-29: a merged range stands for its cells, formulas are pasted under it, and everything else takes it apart.
    [Theory]
    [InlineData("A5:B6", "G1", PasteWhat.Formulas, "5 =10 6 =12", true)]
    [InlineData("A5:B6", "H2", PasteWhat.Formulas, "5 =10 6 =12", true)]
    [InlineData("A5", "G1", PasteWhat.Formulas, "5 5 5 5", true)]
    [InlineData("A5:B5", "G1", PasteWhat.Formulas, "5 =10 5 =10", true)]
    [InlineData("A5:B6", "H2", PasteWhat.All, "5 =10 6 =12", false)]
    [InlineData("A5:A6", "G1", PasteWhat.All, "5 5 6 6", false)]
    [InlineData("A5:B5", "G1", PasteWhat.All, "5 =10 5 =10", false)]
    [InlineData("A5", "G1", PasteWhat.Formats, "merged - - -", false)]
    [InlineData("A5", "H2", PasteWhat.All, "5 - - -", true)]
    [InlineData("B5", "G1", PasteWhat.All, "10 - - -", true)]
    [InlineData("B5", "G1:H2", PasteWhat.Transposed, "10 - - -", true)]
    [InlineData("K1:L1", "G1", PasteWhat.All, "10 - - -", true)]
    [InlineData("K1:L1", "G1", PasteWhat.Transposed, "10 - - -", true)]
    public void AMergedTargetIsMeantAsAWhole(string source, string target, PasteWhat what, string cells, bool isMerged)
    {
        foreach (var isPasted in (bool[])[false, true])
        {
            var book = Sample();
            Done(book.Formula("K1", "$B$5"));
            book.Sheet.Merges.Add(Range("K1:L1"));
            book.Run();
            Done(book.Style("G1:H2", Bold));

            var from = Range(source);
            Done(isPasted ? book.Editor.Paste(Nth(0), Range(target), ClipboardTests.Fragment(book, from), what) : Copy(book, source, target, what));
            book.Run();

            var shown = ((string[])["G1", "H1", "G2", "H2"]).Select(at => (book.FormulaOf(at) is null ? string.Empty : "=") + (book[at].Kind switch
            {
                CellKind.Number => book[at].Number.ToString(CultureInfo.InvariantCulture),
                CellKind.Text => book[at].Text,
                _ => "-",
            }));
            Assert.Equal((cells, isMerged), (string.Join(' ', shown), book.Sheet.Merges.Contains(Range("G1:H2"))));
            Assert.Equal(what is PasteWhat.Formulas || cells.EndsWith('-') && what != PasteWhat.Formats ? Bold : 0, book.StyleOf("H2"));
            HistoryTests.AssertCalculated(book);
        }
    }

    // A filter that hides nothing here is no reason to refuse, and rows that the user has hidden are filled as in Excel.
    [Fact]
    public void OnlyRowsThatAFilterHidesAreInTheWay()
    {
        var book = Filtered();
        Done(book.Editor.FillDown(Nth(0), Range("K1:K2")));
        Done(Copy(book, "K5", "K8"));

        // What is pasted once goes into the rows as they follow each other, the hidden ones too.
        Done(Copy(book, "K1:K2", "K3"));
        Assert.Equal((CellValue.Num(1), CellValue.Num(1)), (book["K3"], book["K4"]));

        var plain = Sample();
        Done(plain.Set("K1", 1));
        Done(plain.Editor.SetHidden(Nth(0), 2, 2, rows: true, hidden: true));
        Done(plain.Editor.FillDown(Nth(0), Range("K1:K5")));
        Assert.Equal(CellValue.Num(1), plain["K3"]);

        // The arrows alone hide nothing.
        plain.Sheet.Unknown.Elements.Add(new UnknownElement("autoFilter", FilterOf("<filterColumn colId=\"0\" hiddenButton=\"1\"/>")));
        Done(plain.Editor.FillDown(Nth(0), Range("K1:K6")));
    }

    // Asked of Excel 16.0 build 20625 on 2026-12-28 with the numbers of the cells' addresses: one row or column of a target stands for as many as are copied.
    [Theory]
    [InlineData("A1:C1", "J30:J33", "J30:L33")]
    [InlineData("A1:A3", "J30:M30", "J30:M32")]
    [InlineData("A1:B2", "J30:J33", "J30:K33")]
    [InlineData("A1:B2", "J30:M30", "J30:M31")]
    [InlineData("A1:B2", "J30:J32", "J30:K31")]
    [InlineData("A1:B2", "J30:M32", "J30:K31")]
    [InlineData("A1:C1", "J30:K33", "J30:L30")]
    [InlineData("A1:C1", "J30:M33", "J30:L30")]
    [InlineData("A1:C1", "J30:O31", "J30:O31")]
    [InlineData("A1:A3", "J30:K33", "J30:J32")]
    [InlineData("A1:C1", "J30:J33", "J30:J32", PasteWhat.Transposed)]
    [InlineData("A1:C1", "J30:O31", "J30:J32", PasteWhat.Transposed)]
    [InlineData("A1:B2", "J30:M30", "J30:M31", PasteWhat.Transposed)]
    [InlineData("A1:C1", "J30:J33", "J30:L33", PasteWhat.Values)]
    [InlineData("A1:C1", "J30:J33", "J30:L33", PasteWhat.Formulas)]
    public void OneRowOrColumnOfTheTargetStandsForAll(string cells, string target, string filled, PasteWhat what = PasteWhat.All)
    {
        var workbook = new Workbook();
        workbook.AddSheet("Sheet1");
        var book = new EditBook(workbook);
        var (source, area) = (Range(cells), Range(filled));
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                Done(book.Editor.SetValues(Nth(0), new CellRef(row, col), EditBook.Row((row * 10) + col + 1)));
            }
        }

        Done(Copy(book, cells, target, what));

        for (var row = 28; row < 36; row++)
        {
            for (var col = 8; col < 17; col++)
            {
                var (down, right) = (row - area.First.Row, col - area.First.Col);
                (down, right) = what == PasteWhat.Transposed ? (right, down) : (down, right);
                Assert.Equal(area.Contains(new CellRef(row, col)) ? CellValue.Num((down % source.Rows * 10) + (right % source.Columns) + 1) : default, book.Sheet.Cells.Get(row, col));
            }
        }
    }

    // Asked of Excel 16.0 build 20625 on 2026-12-29: the text stays, and on another sheet the name of that sheet or of the workbook is meant.
    [Theory]
    [InlineData("Alone*2", 0, 6)]
    [InlineData("Rate*2", 0, 20)]
    [InlineData("Rate*2", 1, 198)]
    [InlineData("Own*2", 1, 4)]
    [InlineData("Everywhere+Sheet1!Rate", 1, 17)]
    public void ACopiedNameIsTheOneOfItsNewSheet(string formula, int toSheet, double value)
    {
        var book = WithRates(formula);
        Done(Copy(book, "J5", "J8", toSheet: toSheet));
        book.Run();

        var sheet = book.Workbook.Sheets[toSheet];
        Assert.Equal((formula, CellValue.Num(value)), (sheet.FormulaText(At("J8")), sheet.Cells.Get(7, 9)));
        HistoryTests.AssertCalculated(book);
    }

    // One cell can stand for tens of millions. What is too much is refused before anything is listed.
    [Theory]
    [InlineData("A1+1", "K:BG")]
    [InlineData("A1+1", "K:WRV")]
    [InlineData("Sheet2!A1+1", "K:AX")]
    [InlineData("Sheet2!A1+1", "K:M")]
    [InlineData("A1+1", "K:AX")]
    [InlineData("A1+1", null)]
    public void TooManyFormulasAreRefusedAtOnce(string formula, string? columns)
    {
        var book = Many(formula, 10);

        var (outcome, milliseconds, bytes) = Measured(() => columns is null ? book.Editor.FillDown(Nth(0), new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)))
            : Copy(book, "B1", columns.Replace(":", "1:", StringComparison.Ordinal) + CellRef.MaxRows.ToString(CultureInfo.InvariantCulture)));

        Assert.Equal((EditRefusal.TooLarge, 0), (outcome.Refusal, book.Editor.HistorySteps));
        Assert.InRange(milliseconds, 0, 1_000);
        Assert.InRange(bytes, 0, 200L << 20);
    }

    // What is allowed has a bound too: a column of formulas of their own, and some of shared ones.
    [Theory]
    [InlineData("Sheet2!A1+1", "K:K")]
    [InlineData("A1+1", "K:N")]
    public void AColumnOfFormulasIsFilledInTime(string formula, string columns)
    {
        var book = Many(formula, 1);

        var (outcome, milliseconds, bytes) = Measured(() => Copy(book, "B1", columns.Replace(":", "1:", StringComparison.Ordinal) + CellRef.MaxRows.ToString(CultureInfo.InvariantCulture)));

        Done(outcome);
        Assert.Equal(formula.Replace("A1", "J" + CellRef.MaxRows, StringComparison.Ordinal), book.FormulaOf("K" + CellRef.MaxRows));
        Assert.InRange(milliseconds, 0, 15_000);
        Assert.InRange(bytes, 0, 3L << 30);
    }

    [Theory]
    [InlineData("Item ")]
    [InlineData("text")]
    public void ALongSeriesOfTextsIsFilledInTime(string text)
    {
        const int Rows = 80_000;
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        for (var row = 0; row < Rows; row++)
        {
            sheet.Cells.Set(row, 0, CellValue.Str(text + (text == "text" ? string.Empty : (row + 1).ToString(CultureInfo.InvariantCulture))));
        }

        workbook.MarkClean();
        var book = new EditBook(workbook, new EditOptions(AllowUnrecorded: true));

        var (outcome, milliseconds, bytes) = Measured(() => book.Editor.Fill(Nth(0), Range("A1:A" + Rows), Range("A1:A" + (Rows + 10)), s_english));

        Done(outcome);
        Assert.Equal(CellValue.Str(text == "text" ? text : text + (Rows + 10)), book["A" + (Rows + 10)]);
        Assert.InRange(milliseconds, 0, 3_000);
        Assert.InRange(bytes, 0, 1L << 30);
    }

    private static (EditOutcome Outcome, double Milliseconds, long Bytes) Measured(Func<EditOutcome> edit)
    {
        var (watch, before) = (Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
        var outcome = edit();
        var (time, bytes) = (watch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
        TestContext.Current.TestOutputHelper?.WriteLine($"{time:F0} ms, {bytes >> 20} MiB");
        return (outcome, time, bytes);
    }

    // The formula stands in B1, and in the cells beside it.
    private static EditBook Many(string formula, int count)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        workbook.AddSheet("Sheet2");
        for (var i = 0; i < count; i++)
        {
            sheet.SetFormula(new CellRef(0, i + 1), formula);
        }

        workbook.MarkClean();
        return new EditBook(workbook, new EditOptions(AllowUnrecorded: true));
    }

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

    // One long formula is a text of its own in each cell, because it names another sheet or is an array formula.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TheTextsOfCopiedFormulasHaveABound(bool isArray, bool isFill)
    {
        var text = string.Join('+', Enumerable.Repeat("Sheet2!$B$1", 680));
        var most = (int)(CopiedFormulas.MostCharacters / text.Length);
        EditOutcome Edit(int rows)
        {
            var book = Sample();
            book.Sheet.Cells.SetFormula(0, 10, book.Sheet.Formulas.Add(new CellFormula(isArray ? FormulaKind.Array : FormulaKind.Normal, text, At("K1"), isArray ? Range("K1") : null, [])));
            book.Calculator.Reset();
            var editor = new WorkbookEditor(book.Workbook, book.Calculator, new EditOptions(AllowUnrecorded: true));
            return isFill ? editor.Fill(Nth(0), Range("K1"), Range("K1:K" + rows), s_english) : editor.Copy(Nth(0), Range("K1"), Nth(0), Range("K2:K" + rows), PasteWhat.All);
        }

        Assert.Equal(EditRefusal.TooLarge, Edit(most + 100).Refusal);
        Assert.Equal(EditRefusal.None, Edit(most / 8).Refusal);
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

        Done(book.Editor.Fill(Nth(0), Range("B2:B4"), Range("B2:B12"), s_english));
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

    private static EditOutcome Copy(EditBook book, string cells, string to, PasteWhat what = PasteWhat.All, int toSheet = 0) => book.Editor.Copy(Nth(0), Range(cells), Nth(toSheet), Range(to), what);

    private static EditBook WithTableAnd(Action<EditBook> change)
    {
        var book = WithTable();
        change(book);
        return book;
    }

    // Rate is 10 on the first sheet and 99 elsewhere, Own is another one on the second sheet, Everywhere is 7, and Alone is on the first sheet only.
    private static void WithRate(EditBook book)
    {
        foreach (var (name, sheet, value) in ((string, int?, string)[])[("Rate", 0, "10"), ("Rate", null, "99"), ("Own", null, "1"), ("Own", 1, "2"), ("Everywhere", null, "7"), ("Alone", 0, "3")])
        {
            book.Workbook.Names.Add(new DefinedName(name, sheet is { } own ? Nth(own) : null, value, false, []));
        }

        book.Calculator.Reset();
    }

    private static void WithArray(EditBook book, string formula)
    {
        var id = book.Sheet.Formulas.Add(new CellFormula(FormulaKind.Array, formula, At("J5"), Range("J5:J6"), []));
        book.Sheet.Cells.SetFormula(4, 9, id);
        book.Calculator.Reset();
        book.Run();
    }

    private static EditBook WithRates(string formula, bool isShared = false) => With(book =>
    {
        WithRate(book);
        Done(book.Formula("J5", formula));
        if (isShared)
        {
            Done(book.Editor.FillDown(Nth(0), Range("J5:J8")));
        }

        book.Run();
    });

    private static EditBook WithRule(string formula) => With(book =>
    {
        WithRate(book);
        book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("K5")], [new ConditionalRule("expression", 9, null, false, null, [formula], [], null)]));
    });

    private static EditBook WithScale(string limit) => With(book =>
    {
        WithRate(book);
        book.Sheet.ConditionalFormats.Add(new ConditionalFormat([Range("K5")], [new ConditionalRule("colorScale", 9, null, false, null, [], [],
            $"<colorScale xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><cfvo type=\"min\"/><cfvo type=\"formula\" val=\"{limit}\"/><color rgb=\"FFFF0000\"/><color rgb=\"FF00FF00\"/></colorScale>")]));
    });

    private static string FilterOf(string columns) => $"<autoFilter ref=\"K1:K6\" xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">{columns}</autoFilter>";

    // A list in K1:K6 of which a filter hides the rows 3, 4 and 6.
    internal static EditBook Filtered(string? element = null) => With(book =>
    {
        for (var row = 1; row <= 6; row++)
        {
            Done(book.Set("K" + row, row));
        }

        Done(book.Editor.SetHidden(Nth(0), 2, 2, rows: true, hidden: true));
        Done(book.Editor.SetHidden(Nth(0), 5, 1, rows: true, hidden: true));
        book.Sheet.Unknown.Elements.Add(element is null
            ? new UnknownElement("autoFilter", FilterOf("<filterColumn colId=\"0\"><filters><filter val=\"2\"/><filter val=\"5\"/></filters></filterColumn>"))
            : new UnknownElement("sheetPr", element));
        book.Run();
    });

    private static EditBook FilteredTable() => WithTableAnd(book =>
    {
        Done(book.Editor.SetHidden(Nth(0), 2, 1, rows: true, hidden: true));
        var table = book.Sheet.Tables[0];
        const string Filter = "<filterColumn colId=\"0\"><filters><filter val=\"1\"/></filters></filterColumn>";
        var root = System.Xml.Linq.XElement.Parse(table.Xml);
        var ns = root.Name.Namespace;
        System.Xml.Linq.Extensions.Remove(root.Elements(ns + "autoFilter"));
        root.AddFirst(new System.Xml.Linq.XElement(ns + "autoFilter", new System.Xml.Linq.XAttribute("ref", "A1:B4"), System.Xml.Linq.XElement.Parse(Filter.Replace("<filterColumn", $"<filterColumn xmlns=\"{ns}\"", StringComparison.Ordinal))));
        book.Sheet.Tables[0] = table with { Xml = root.ToString() };
    });

    private static EditBook Stale()
    {
        var calculated = new CalculatedBook("Sheet1", "Sheet2").Fill("A1", 1).Fill("C6", "=NOSUCHFUNCTION(A1)", 7).Open();
        calculated.Run();
        calculated.EditAndRun("A1", 2);
        return new EditBook(calculated);
    }
}
