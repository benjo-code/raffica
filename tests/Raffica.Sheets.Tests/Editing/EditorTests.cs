using System.Globalization;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>What an edit does to the cells. Rows of Excel's behaviour were probed with Excel 16 on 2026-12-28.</summary>
public sealed class EditorTests
{
    [Fact]
    public void ValuesReplaceWhatWasThere()
    {
        var book = Sample();

        var outcome = book.Editor.SetValues(Nth(0), At("A2"), new[,] { { CellValue.Num(20), CellValue.Str("x") }, { default, CellValue.Bool(true) } });

        Done(outcome);
        Assert.Equal([(Nth(0), Range("A2:B3"))], outcome.Changed);
        Assert.Equal((CellValue.Num(20), CellValue.Str("x"), default, CellValue.Bool(true)), (book["A2"], book["B2"], book["A3"], book["B3"]));
        Assert.Equal((null, null, "A1*2", "A4*2"), (book.FormulaOf("B2"), book.FormulaOf("B3"), book.FormulaOf("B1"), book.FormulaOf("B4")));
        book.Run();
        Assert.Equal(CellValue.Num(1 + 20 + 4 + 5 + 6 + 7 + 8), book["E2"]);
    }

    [Fact]
    public void AFormulaIsCalculatedByTheNextRun()
    {
        var book = Sample();

        Done(book.Formula("E5", "A1+A8"));

        Assert.Equal(CellState.Waiting, book.Calculator.StateOf(Nth(0), At("E5")));
        book.Run();
        Assert.Equal(("A1+A8", CellValue.Num(9)), (book.FormulaOf("E5"), book["E5"]));
    }

    // Excel gives a cell that is typed into the style that it showed.
    [Theory]
    [InlineData("F3", Red)]
    [InlineData("K7", Bold)]
    [InlineData("F7", Bold)]
    [InlineData("K3", 0)]
    public void AnEntryTakesTheStyleItsCellShowed(string cell, int style)
    {
        var book = Sample();

        Done(book.Set(cell, 1));
        Assert.Equal(style, book.StyleOf(cell));
        Done(book.Formula(cell, "1+1"));
        Assert.Equal(style, book.StyleOf(cell));
        Done(book.Clear(cell));
        Assert.Equal(style, book.StyleOf(cell));
    }

    [Fact]
    public void TheFirstCellOfASharedFormulaCanGoAlone()
    {
        var book = Sample();

        Done(book.Clear("B1:B2"));

        Assert.Equal((null, null, "A3*2", "A8*2"), (book.FormulaOf("B1"), book.FormulaOf("B2"), book.FormulaOf("B3"), book.FormulaOf("B8")));
        book.Run();
        Assert.Equal((default, CellValue.Num(6)), (book["B1"], book["B3"]));
    }

    [Fact]
    public void WithTheFirstCellOfASpillItsResultsGo()
    {
        var book = Sample();

        Done(book.Set("C1", 7));
        book.Run();

        Assert.Equal((CellValue.Num(7), default, CellValue.Num(7)), (book["C1"], book["C4"], book["E1"]));
        Assert.Empty(book.Sheet.Extras);
    }

    [Theory]
    [InlineData("C2")]
    [InlineData("C2:C9")]
    [InlineData("D1")]
    [InlineData("D3:D9")]
    public void APartOfAnArrayIsRefused(string range)
    {
        var book = Sample();
        var cell = Range(range).First.ToString();

        Assert.Equal(EditRefusal.PartOfArray, book.Clear(range).Refusal);
        Assert.Equal(EditRefusal.PartOfArray, book.Set(cell, 1).Refusal);
        Assert.Equal(EditRefusal.PartOfArray, book.Formula(cell, "1").Refusal);
        Done(book.Style(range, Bold));
    }

    [Theory]
    [InlineData("C1:C2")]
    [InlineData("C1:D3")]
    [InlineData("D1:D3")]
    public void AWholeArrayOrTheFirstCellOfASpillCanBeCleared(string range)
    {
        var book = Sample();

        Done(book.Clear(range));
        book.Run();

        Assert.Equal(default, book[Range(range).Last.ToString()]);
        Assert.Equal(range[0] == 'C' ? CellValue.Num(0) : CellValue.Num(10), book["E1"]);
    }

    // Excel shows nothing of what is put into a cell under a merged one, and does not keep it.
    [Fact]
    public void WhatFallsUnderAMergedCellIsLeftOut()
    {
        var book = Sample();

        Done(book.Editor.SetValues(Nth(0), At("G1"), new[,] { { CellValue.Num(1), CellValue.Num(2) }, { CellValue.Num(3), CellValue.Num(4) }, { CellValue.Num(5), CellValue.Num(6) } }));

        Assert.Equal((CellValue.Num(1), default, default, default), (book["G1"], book["H1"], book["G2"], book["H2"]));
        Assert.Equal((CellValue.Num(5), CellValue.Num(6)), (book["G3"], book["H3"]));
        Assert.Equal(EditRefusal.Nothing, book.Set("H2", 1).Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Formula("H2", "1").Refusal);
    }

    [Fact]
    public void ClearingContentsKeepsTheFormatAndTakesLinks()
    {
        var book = Sample();
        Done(book.Style("A1:A8", Bold));

        Done(book.Clear("A1:A5"));

        Assert.Equal((default, Bold), (book["A3"], book.StyleOf("A3")));
        Assert.Equal((1, 1, 1), (book.Sheet.Merges.Count, book.Sheet.ConditionalFormats.Count, book.Sheet.Validations.Count));
        Assert.Equal(Range("I1:I3"), Assert.Single(book.Sheet.Hyperlinks).Range);

        // A link goes whole, as in Excel, though a part of its cells is cleared.
        Done(book.Clear("I2"));
        Assert.Empty(book.Sheet.Hyperlinks);
    }

    [Fact]
    public void ClearingFormatsTakesMergesAndRulesToo()
    {
        var book = Sample();
        Done(book.Style("A1:A8", Bold));

        Done(book.Clear("A3:H4", ClearWhat.Formats));
        Done(book.Clear("F1:H2", ClearWhat.Formats));

        Assert.Equal((CellValue.Num(3), 0, Bold), (book["A3"], book.StyleOf("A3"), book.StyleOf("A5")));
        Assert.Equal((0, 0, Red), (book.StyleOf("F1"), book.StyleOf("F4"), book.StyleOf("F5")));
        Assert.Empty(book.Sheet.Merges);
        Assert.Equal([Range("A1:A2"), Range("A5:A8")], Assert.Single(book.Sheet.ConditionalFormats).Ranges);
        Assert.Equal([Range("A1:A8")], Assert.Single(book.Sheet.Validations).Ranges);
        Assert.Equal(2, book.Sheet.Hyperlinks.Count);
    }

    // The formula of a rule is that of the first cell of its ranges.
    [Fact]
    public void ARuleThatLosesItsFirstCellsMeansTheSameForTheOthers()
    {
        var book = Sample();

        Done(book.Clear("A1:A2", ClearWhat.All));

        var rule = Assert.Single(book.Sheet.ConditionalFormats);
        Assert.Equal((Range("A3:A8"), "A3>$A$3"), (Assert.Single(rule.Ranges), rule.Rules[0].Formulas[0]));
        var validation = Assert.Single(book.Sheet.Validations);
        Assert.Equal((Range("A3:A8"), "A3<100"), (Assert.Single(validation.Ranges), validation.Formula1));
        Assert.Equal(default, book["A1"]);
        Done(book.Clear("A1:A8", ClearWhat.All));
        Assert.Empty(book.Sheet.ConditionalFormats);
        Assert.Empty(book.Sheet.Validations);
    }

    [Theory]
    [InlineData("G1", ClearWhat.Formats)]
    [InlineData("H2:J9", ClearWhat.All)]
    public void AMergedRangeIsNotCutInTwo(string range, ClearWhat what)
    {
        var book = Sample();

        Assert.Equal(EditRefusal.SplitsMerge, book.Clear(range, what).Refusal);
        Assert.Single(book.Sheet.Merges);
    }

    [Fact]
    public void AStyleOfWholeColumnsIsOneOfTheColumns()
    {
        var book = Sample();
        var blocks = book.Sheet.Cells.BlockCount;

        Done(book.Editor.SetStyle(Nth(0), Columns("E1:J1"), Bold));

        Assert.All(["E1", "E100", "F1", "F900000", "J3", "E7", "J7"], cell => Assert.Equal(Bold, book.StyleOf(cell)));
        Assert.Equal((0, 0), (book.StyleOf("D1"), book.StyleOf("K1")));
        Assert.Equal(blocks, book.Sheet.Cells.BlockCount);

        // Excel hides a column that says no width.
        Assert.Equal([(4, 4, 9.140625), (5, 5, 12.0), (6, 9, 9.140625)], book.Sheet.Columns.Select(c => (c.Min, c.Max, c.Width!.Value)));
    }

    // Row 7 is bold: where it meets the column the last one that was given counts, as in Excel.
    [Fact]
    public void WhereRowsAndColumnsMeetTheLastStyleCounts()
    {
        var book = Sample();

        Done(book.Editor.SetStyle(Nth(0), Columns("K1"), Red));
        Assert.Equal((Red, Red, Bold), (book.StyleOf("K7"), book.StyleOf("K8"), book.StyleOf("L7")));

        Done(book.Editor.SetStyle(Nth(0), Rows("A9:A10"), Bold));
        Assert.Equal((Bold, Bold, Red), (book.StyleOf("K9"), book.StyleOf("XFD10"), book.StyleOf("K11")));

        Done(book.Editor.Clear(Nth(0), Rows("A7"), ClearWhat.Formats));
        Assert.Equal((0, 0, 0, Red), (book.StyleOf("A7"), book.StyleOf("K7"), book.StyleOf("F7"), book.StyleOf("K8")));

        Done(book.Editor.Clear(Nth(0), Columns("K1"), ClearWhat.Formats));
        Assert.Equal((0, 0, Bold), (book.StyleOf("K1"), book.StyleOf("K9"), book.StyleOf("L9")));
        Assert.DoesNotContain(book.Sheet.Columns, c => c.Min == 10);
    }

    [Fact]
    public void AStyleOfTheWholeSheetLeavesNothingElse()
    {
        var book = Sample();

        Done(book.Editor.SetStyle(Nth(0), new CellRange(default, new CellRef(CellRef.MaxRows - 1, CellRef.MaxColumns - 1)), Red));

        Assert.All(["A1", "F3", "F7", "A7", "XFD1048576"], cell => Assert.Equal(Red, book.StyleOf(cell)));
        Assert.Empty(book.Sheet.RowInfos);
        Assert.Equal((0, CellRef.MaxColumns - 1), (book.Sheet.Columns.Min(c => c.Min), book.Sheet.Columns.Max(c => c.Max)));
    }

    [Fact]
    public void TheDefaultStyleIsKeptWhereRowOrColumnHaveAnother()
    {
        var book = Sample();

        Done(book.Style("F2:G7", 0));

        Assert.Equal((0, 0, 0, Red, Bold), (book.StyleOf("F2"), book.StyleOf("F7"), book.StyleOf("G7"), book.StyleOf("F8"), book.StyleOf("H7")));
    }

    // Column F and row 7 have a style.
    [Theory]
    [InlineData("F3", Red)]
    [InlineData("K7", Bold)]
    public void AnEmptyValueMakesNoCell(string cell, int style)
    {
        var book = Sample();

        Assert.Equal(EditRefusal.Nothing, book.Set(cell, [null]).Refusal);
        Done(book.Editor.SetValues(Nth(0), At(cell), new[,] { { default }, { CellValue.Num(1) } }));

        Assert.Equal((style, false), (book.StyleOf(cell), book.Sheet.Cells.Contains(At(cell).Row, At(cell).Col)));
    }

    // Excel keeps newer rules in an extension of the sheet, whose ranges Sheets does not change.
    [Theory]
    [InlineData("B1:B3", true)]
    [InlineData("C5", true)]
    [InlineData("E100", true)]
    [InlineData("G20:G21", true)]
    [InlineData("A2:B2", false)]
    [InlineData("I1:I9", false)]
    public void FormatsUnderARuleOfAnExtensionAreNotCleared(string range, bool isUnderRule)
    {
        const string x14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
        const string extension = $"""
            <extLst><ext uri="1" xmlns:x14="{x14}" xmlns:xm="http://schemas.microsoft.com/office/excel/2006/main"><x14:conditionalFormattings>
            <x14:conditionalFormatting><x14:cfRule type="expression"><xm:f>I1</xm:f></x14:cfRule><xm:sqref>B3:B4 C5:D6</xm:sqref></x14:conditionalFormatting>
            <x14:conditionalFormatting><x14:cfRule type="dataBar" id="b"/><xm:sqref>E:E</xm:sqref></x14:conditionalFormatting></x14:conditionalFormattings>
            <x14:dataValidations><x14:dataValidation type="list"><x14:formula1><xm:f>I1:I9</xm:f></x14:formula1><xm:sqref>$G$20</xm:sqref></x14:dataValidation></x14:dataValidations>
            <x14:sparklineGroups><x14:sparklineGroup><x14:sparklines><x14:sparkline><xm:f>A1:A2</xm:f><xm:sqref>I2</xm:sqref></x14:sparkline></x14:sparklines></x14:sparklineGroup></x14:sparklineGroups></ext></extLst>
            """;
        using var file = XlsxFile.Open(new XlsxBuilder().Formats(3).Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", after: extension).Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        Done(book.Editor.SetStyle(Nth(0), Columns("A1:I1"), Bold));
        Done(book.Editor.SetValues(Nth(0), Range(range).First, Row(5)));
        var marks = book.Marks();

        foreach (var what in (ClearWhat[])[ClearWhat.Formats, ClearWhat.All])
        {
            Assert.Equal(isUnderRule ? EditRefusal.CannotMove : EditRefusal.None, book.Clear(range, what).Refusal);
            Assert.Equal(isUnderRule, marks == book.Marks());
        }

        if (isUnderRule)
        {
            Done(book.Clear(range));
        }
    }

    [Fact]
    public void AnEditOfAWorkbookThatIsNotReadIsRefused()
    {
        var book = Sample();
        book.Workbook.Sheets[1].IsLoaded = false;

        Assert.Equal(EditRefusal.SheetNotLoaded, book.Editor.SetValues(Nth(1), default, Row(1)).Refusal);
        Assert.Equal(EditRefusal.SheetNotLoaded, book.Editor.SetFormula(Nth(1), default, "1").Refusal);
        Assert.Equal(EditRefusal.SheetNotLoaded, book.Editor.Clear(Nth(1), Range("A1"), ClearWhat.All).Refusal);
        Assert.Equal(EditRefusal.SheetNotLoaded, book.Editor.SetStyle(Nth(1), Range("A1"), Bold).Refusal);
    }

    [Fact]
    public void TheHeaderOfATableTakesNothingButAName()
    {
        using var file = FullFile();
        var book = new EditBook(file.Workbook);

        Assert.Equal(EditRefusal.TableHeader, book.Set("K1", 1).Refusal);
        Assert.Equal(EditRefusal.TableHeader, book.Formula("L1", "1").Refusal);
        Assert.Equal(EditRefusal.TableHeader, book.Clear("J1:L4", ClearWhat.All).Refusal);
        Done(book.Style("K1", Bold));
        Done(book.Set("K2", 1));
    }

    [Theory]
    [InlineData("1+")]
    [InlineData("SUM(A1")]
    [InlineData("=A1")]
    [InlineData("\"open")]
    public void AFormulaThatCannotBeReadIsRefused(string text) => Assert.Equal(EditRefusal.BadFormula, Sample().Formula("E9", text).Refusal);

    [Fact]
    public void MoreThanACellOrASheetHoldsIsRefused()
    {
        var book = Sample();
        Done(book.Set("E9", new string('x', 32_767)));

        Assert.Equal(EditRefusal.TooLarge, book.Set("E10", new string('x', 32_768)).Refusal);
        Assert.Equal(EditRefusal.TooLarge, book.Formula("E10", "1" + string.Concat(Enumerable.Repeat("+1", 4_096))).Refusal);
        Done(book.Formula("E10", "11" + string.Concat(Enumerable.Repeat("+1", 4_095))));
        Assert.Equal(EditRefusal.TooLarge, book.Set("XFD1", 1, 2).Refusal);
        Assert.Equal(EditRefusal.TooLarge, book.Editor.SetValues(Nth(0), new CellRef(CellRef.MaxRows - 1, 0), new CellValue[2, 1]).Refusal);

        // The cells would fill more than a file may hold.
        Assert.Equal(EditRefusal.TooLarge, book.Style("A1:CV1048000", Bold).Refusal);
        Assert.Equal(
            (SheetLimits.MaxCells, SheetLimits.MaxCellBlocks, SheetLimits.MaxCellFormats),
            (XlsxLimits.Default.MaxCells, XlsxLimits.Default.MaxCellBlocks, XlsxLimits.Default.MaxCellFormats));
    }

    [Fact]
    public void AnEditThatChangesNothingIsNoStep()
    {
        var book = Sample();
        var marks = book.Marks();

        Assert.Equal(EditRefusal.Nothing, book.Editor.SetValues(Nth(0), At("A1"), new CellValue[0, 0]).Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Set("A1", 1).Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Formula("E1", "SUM(C1:C8)").Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Clear("M1:Z99").Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Clear("M8:Z99", ClearWhat.Formats).Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Style("F1:F3", Red).Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Editor.Undo().Refusal);
        Assert.Equal(EditRefusal.Nothing, book.Editor.Redo().Refusal);

        Assert.Equal(marks, book.Marks());
        Done(book.Editor.SetStyle(Nth(0), Rows("A7:A30"), Bold));
        Assert.Equal(EditRefusal.Nothing, book.Editor.SetStyle(Nth(0), Rows("A7:A30"), Bold).Refusal);
        Assert.Equal(1, book.Editor.HistorySteps);
    }

    [Fact]
    public void WhatIsNotOnASheetIsAnErrorOfTheCaller()
    {
        var editor = Sample().Editor;

        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetValues(Nth(2), default, Row(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetValues(Nth(0), new CellRef(-1, 0), Row(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetFormula(Nth(0), new CellRef(0, CellRef.MaxColumns), "1"));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.Clear(Nth(0), new CellRange(At("B2"), At("A1")), ClearWhat.All));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetStyle(Nth(0), Range("A1"), 3));
        Assert.Throws<ArgumentException>(() => editor.SetValues(Nth(0), default, new[,] { { CellValue.Num(1), new CellValue(CellKind.Error, 0, null, CellError.None) } }));
        Assert.Throws<ArgumentException>(() => editor.SetValues(Nth(0), default, new[,] { { new CellValue(CellKind.Number, double.NaN, null, CellError.None) } }));
        Assert.False(editor.CanUndo);
    }

    // A save writes only the sheets that were changed since the last one, and an undone edit is a change too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUndoneEditIsSaved(bool redo)
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "book.xlsx");
        using var file = FullFile();
        var book = new EditBook(file.Workbook);
        Done(book.Set("C1", 99));
        Done(book.Formula("C9", "C1+1"));
        Done(book.Style("C1", 2));
        book.Run();
        await file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), TestContext.Current.CancellationToken);

        for (var i = 0; i < 3; i++)
        {
            Done(book.Editor.Undo());
        }

        Assert.True(book.Sheet.IsDirty && book.Sheet.FormulasChanged && book.Workbook.ChangedCells);
        for (var i = 0; redo && i < 3; i++)
        {
            Done(book.Editor.Redo());
        }

        book.Run();
        await file.SaveAsync(path, new XlsxSaveOptions(CachedValues: CachedValues.NotCurrent), TestContext.Current.CancellationToken);
        using var saved = XlsxFile.Open(path);
        saved.ReadAll(TestContext.Current.CancellationToken);
        AssertSame(file.Workbook, saved.Workbook);
        var sheet = saved.Workbook.Sheets[0];
        Assert.Equal((redo ? 99 : -0.1, redo ? 2 : 1, redo), (sheet.Cells.Get(0, 2).Number, sheet.Cells.Style(0, 2), sheet.FormulaText(At("C9")) is not null));
    }

    [Fact]
    public void EveryFormulaOfTheCorpusThatTheEngineReadsIsTaken()
    {
        var taken = 0;
        foreach (var (_, workbook) in CorpusFormulas.Load())
        {
            var trees = new FormulaEvaluator(workbook, new CalcOptions(CultureInfo.InvariantCulture, () => default)).Trees;
            foreach (var (sheet, at, id) in CorpusFormulas.CellsOf(workbook).Where(cell => workbook.Sheets[cell.Sheet].Formulas[cell.Formula].Kind != FormulaKind.DataTable))
            {
                var text = workbook.Sheets[sheet].Formulas[id].Text;
                var isTaken = FormulaText.Check(text) == FormulaProblem.None;
                Assert.Equal(trees.Of(Nth(sheet), at, text).NotSupported != NotSupported.Unreadable, isTaken);
                taken += isTaken ? 1 : 0;
            }
        }

        Assert.InRange(taken, 100, int.MaxValue);
    }
}
