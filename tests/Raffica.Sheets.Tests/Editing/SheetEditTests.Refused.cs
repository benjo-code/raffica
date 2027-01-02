using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

public sealed partial class SheetEditTests
{
    /// <summary>An edit that is refused leaves everything as it was: content, revisions, history and calculator.</summary>
    private static void AssertRefused(EditBook book, EditRefusal refusal, Func<EditOutcome> edit, MoveObstacle obstacle = MoveObstacle.None, SheetNameProblem problem = SheetNameProblem.None)
    {
        var (before, marks, order, state) = (book.Workbook.Freeze(), book.Marks(), OrderOf(book), book.Editor.State);

        var outcome = edit();

        Assert.Equal((refusal, obstacle, problem), (outcome.Refusal, outcome.Obstacle, outcome.NameProblem));
        Assert.Null(outcome.Sheet);
        Assert.Equal(marks, book.Marks());
        Assert.Equal(order, OrderOf(book));
        Assert.Equal(state, book.Editor.State);
        AssertUntouched(before, book.Workbook);
        AssertSound(book);
    }

    private static Func<EditOutcome>[] AllFour(EditBook book) =>
    [
        () => book.Editor.AddSheet(0, "New"), () => Rename(book, "B", "New"), () => Delete(book, "B"), () => book.Editor.MoveSheet(Id(book, "B"), 0),
    ];

    [Theory]
    [InlineData("", SheetNameProblem.Empty)]
    [InlineData("a:b", SheetNameProblem.Character)]
    [InlineData("'a", SheetNameProblem.Apostrophe)]
    [InlineData("a", SheetNameProblem.Taken)]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx", SheetNameProblem.TooLong)]
    public void ANameASheetCannotHaveIsRefused(string name, SheetNameProblem problem)
    {
        var book = Book("*A/B");

        AssertRefused(book, EditRefusal.SheetName, () => book.Editor.AddSheet(1, name), problem: problem);
        AssertRefused(book, EditRefusal.SheetName, () => Rename(book, "B", name), problem: problem);
    }

    [Fact]
    public void TheSameNameIsNoChange()
    {
        var book = Book("*A/B");

        AssertRefused(book, EditRefusal.Nothing, () => Rename(book, "B", "B"));
        DoUndoRedo(book, () => Rename(book, "B", "b"));
    }

    [Theory]
    [InlineData("*A")]
    [InlineData("*A/(H)")]
    [InlineData("*A/{K}")]
    public void TheLastVisibleSheetOfCellsStays(string order)
    {
        var book = Book(order);

        AssertRefused(book, EditRefusal.LastSheet, () => Delete(book, "A"));
    }

    [Theory]
    [InlineData("<workbookProtection lockStructure=\"1\"/>", true)]
    [InlineData("<workbookProtection lockStructure=\"true\"/>", true)]
    [InlineData("<workbookProtection lockStructure=\"maybe\"/>", true)]
    [InlineData("<workbookProtection lockWindows=\"1\" lockStructure=\"0\"/>", false)]
    [InlineData("<workbookProtection lockWindows=\"1\"/>", false)]
    public void AProtectedStructureStays(string xml, bool isRefused)
    {
        using var file = XlsxFile.Open(new XlsxBuilder().Sheet(name: "A").Sheet(name: "B").Workbook(before: xml).Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);

        foreach (var edit in AllFour(book))
        {
            if (isRefused)
            {
                AssertRefused(book, EditRefusal.StructureProtected, edit);
            }
            else
            {
                Done(edit());
                Done(book.Editor.Undo());
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASharedWorkbookKeepsItsSheets(bool isShared)
    {
        var builder = new XlsxBuilder().Sheet(name: "A").Sheet(name: "B");
        if (isShared)
        {
            builder.Part("xl/revisions/revisionHeaders.xml", "<headers/>", "application/vnd.openxmlformats-officedocument.spreadsheetml.revisionHeaders+xml", "xl/workbook.xml", XlsxBuilder.Rel + "/revisionHeaders");
        }

        using var file = XlsxFile.Open(builder.Build());
        file.ReadAll(TestContext.Current.CancellationToken);
        var book = new EditBook(file.Workbook);
        Assert.Equal(isShared, file.Workbook.Freeze().IsShared);

        foreach (var edit in AllFour(book))
        {
            if (isShared)
            {
                AssertRefused(book, EditRefusal.SharedWorkbook, edit);
            }
            else
            {
                Done(edit());
                Done(book.Editor.Undo());
            }
        }
    }

    [Fact]
    public void AllSheetsHaveToBeRead()
    {
        var book = Book("*A/B/C");
        Named(book, "C").IsLoaded = false;

        Assert.All(AllFour(book), edit => AssertRefused(book, EditRefusal.SheetNotLoaded, edit));
    }

    [Fact]
    public void AFormulaThatWasLostRefusesEveryOperation()
    {
        var book = Book("*A/B/C");
        Named(book, "C").HasLostFormulas = true;

        Assert.All(AllFour(book), edit => AssertRefused(book, EditRefusal.LostFormulas, edit));
    }

    [Fact]
    public void AnEndOfAReferenceOverSheetsStays()
    {
        var book = Book("*A/B/C/D");
        book.Workbook.Sheets[3].SetFormula(At("A1"), "SUM(A:C!A1)");
        book = new EditBook(book.Workbook);

        foreach (var end in (string[])["A", "C"])
        {
            AssertRefused(book, EditRefusal.SheetSpan, () => Rename(book, end, "New"));
            AssertRefused(book, EditRefusal.SheetSpan, () => Delete(book, end));
            AssertRefused(book, EditRefusal.SheetSpan, () => book.Editor.MoveSheet(Id(book, end), 1));
        }

        DoUndoRedo(book, () => Rename(book, "B", "New"));
        DoUndoRedo(book, () => book.Editor.MoveSheet(Id(book, "D"), 1));
        DoUndoRedo(book, () => Delete(book, "New"));
    }

    [Fact]
    public void AnEndOfAReferenceOverSheetsIsFoundEverywhere()
    {
        foreach (var put in (Action<EditBook, Worksheet>[])
            [
                (book, _) => book.Workbook.Names.Add(new DefinedName("sum", null, "SUM(A:C!$A$1)", false, [])),
                (_, sheet) => sheet.ConditionalFormats.Add(new ConditionalFormat([EditBook.Range("A1")], [new ConditionalRule("expression", 1, null, false, null, ["SUM(A:C!$A$1)>1"], [], null)])),
                (_, sheet) => sheet.Validations.Add(new DataValidation([EditBook.Range("A1")], "custom", null, "SUM(A:C!$A$1)>1", null, [])),
                (_, sheet) => sheet.Unknown.Elements.Add(new UnknownElement("extLst", Extension("SUM(A:C!$A$1)"))),
            ])
        {
            var book = Book("*A/B/C/D");
            put(book, book.Workbook.Sheets[3]);
            book = new EditBook(book.Workbook);

            AssertRefused(book, EditRefusal.SheetSpan, () => Rename(book, "A", "New"));
            AssertRefused(book, EditRefusal.SheetSpan, () => Delete(book, "C"));
            AssertRefused(book, EditRefusal.SheetSpan, () => book.Editor.MoveSheet(Id(book, "A"), 1));
        }
    }

    // A move changes no formula, so what cannot be read is nothing to it. But it does not end the search either.
    [Fact]
    public void AnEndOfAReferenceOverSheetsIsFoundBehindWhatCannotBeRead()
    {
        const string Damaged = "<damaged>A!A1 xm";
        foreach (var (first, second) in (((Action<Worksheet>, Action<Worksheet>)[])
            [
                (sheet => sheet.Tables.Add(Table("First", "A1:A3", "one") with { Xml = Damaged }), sheet => sheet.Tables.Add(WithFormula(Table("Second", "C1:C3", "one")))),
                (sheet => sheet.Tables.Add(Table("First", "A1:A3", "one") with { Xml = Damaged }), AddValidation),
                (sheet => sheet.Unknown.Elements.Add(new UnknownElement("extLst", Damaged)), sheet => sheet.Unknown.Elements.Add(new UnknownElement("extLst", Extension("SUM(A:C!$A$1)")))),
                (sheet => sheet.ConditionalFormats.Add(new ConditionalFormat([EditBook.Range("A1")], [new ConditionalRule("colorScale", 1, null, false, null, [], [], "<cfvo val=\"A!A1\"")])), AddValidation),
            ]))
        {
            var book = Book("*A/B/C/D");
            first(book.Workbook.Sheets[3]);
            book = new EditBook(book.Workbook);
            DoUndoRedo(book, () => book.Editor.MoveSheet(Id(book, "A"), 1));
            Done(book.Editor.Undo());

            second(book.Workbook.Sheets[3]);
            book = new EditBook(book.Workbook);
            AssertRefused(book, EditRefusal.SheetSpan, () => book.Editor.MoveSheet(Id(book, "A"), 1));
        }

        static void AddValidation(Worksheet sheet) => sheet.Validations.Add(new DataValidation([EditBook.Range("A1")], "custom", null, "SUM(A:C!$A$1)>1", null, []));

        static SheetTable WithFormula(SheetTable table) => table with
        {
            Xml = $"<table xmlns=\"{XlsxBuilder.Main}\"><tableColumns count=\"1\"><tableColumn id=\"1\" name=\"one\"><calculatedColumnFormula>SUM(A:C!$A$1)</calculatedColumnFormula></tableColumn></tableColumns></table>",
        };
    }

    // "Q1" is a cell for everyone who has no such sheet.
    [Fact]
    public void AQuotedSheetBehindAColonCountsOnlyWithASheetInFront()
    {
        foreach (var (order, refusal) in new[] { ("*Home/Q1/Q4", EditRefusal.SheetSpan), ("*Home/Q2/Q4", EditRefusal.None) })
        {
            var book = Book(order);
            book.Workbook.Sheets[0].SetFormula(At("A1"), "SUM(Q1:'Q4'!A1)");
            book = new EditBook(book.Workbook);

            Assert.Equal(refusal, Rename(book, "Q4", "New").Refusal);
            Assert.Equal(refusal == EditRefusal.None ? "SUM(Q1:'New'!A1)" : "SUM(Q1:'Q4'!A1)", book.FormulaOf("A1"));
        }

        var other = Book("*Home/Q1/Q4");
        other.Workbook.Sheets[0].SetFormula(At("A1"), "SUM(Q1:'Q4'!A1)");
        other = new EditBook(other.Workbook);
        AssertRefused(other, EditRefusal.SheetSpan, () => Rename(other, "Q1", "New"));
        AssertRefused(other, EditRefusal.SheetSpan, () => Delete(other, "Q4"));
    }

    [Fact]
    public void AFormulaThatCannotBeRewrittenRefusesTheChange()
    {
        var book = Book("*A/B");
        book.Workbook.Sheets[0].SetFormula(At("A1"), "B!A1+");
        book = new EditBook(book.Workbook);

        AssertRefused(book, EditRefusal.CannotChangeSheet, () => Rename(book, "B", "New"), MoveObstacle.Formula);
        AssertRefused(book, EditRefusal.CannotChangeSheet, () => Delete(book, "B"), MoveObstacle.Formula);
    }

    [Fact]
    public void WhatCannotBeRewrittenElsewhereSaysWhatItIs()
    {
        foreach (var (obstacle, put) in new (MoveObstacle, Action<EditBook, Worksheet>)[]
            {
                (MoveObstacle.Name, (book, _) => book.Workbook.Names.Add(new DefinedName("bad", null, "B!$A$1+", false, []))),
                (MoveObstacle.Rule, (_, sheet) => sheet.ConditionalFormats.Add(new ConditionalFormat([EditBook.Range("A1")], [new ConditionalRule("expression", 1, null, false, null, ["B!A1+"], [], null)]))),
                (MoveObstacle.Rule, (_, sheet) => sheet.Validations.Add(new DataValidation([EditBook.Range("A1")], "custom", null, "B!A1+", null, []))),
                (MoveObstacle.NewerRules, (_, sheet) => sheet.Unknown.Elements.Add(new UnknownElement("extLst", Extension("B!A1+")))),
            })
        {
            var book = Book("*A/B");
            put(book, book.Workbook.Sheets[0]);
            book = new EditBook(book.Workbook);

            AssertRefused(book, EditRefusal.CannotChangeSheet, () => Rename(book, "B", "New"), obstacle);
            AssertRefused(book, EditRefusal.CannotChangeSheet, () => Delete(book, "B"), obstacle);
        }
    }

    // It reads nothing so far, and would read the renamed sheet from then on.
    [Fact]
    public void ANameThatAFormulaHoldsAlreadyIsRefused()
    {
        foreach (var formula in (string[])["Plain!A1", "Plain!A1+B!A1", "SUM(plain!A1:A3)"])
        {
            var book = Book("*A/B");
            book.Workbook.Sheets[0].SetFormula(At("A1"), formula);
            book = new EditBook(book.Workbook);

            AssertRefused(book, EditRefusal.SheetName, () => Rename(book, "B", "Plain"), problem: SheetNameProblem.InFormula);
            DoUndoRedo(book, () => Rename(book, "B", "Other"));
        }
    }

    // The cell said "#REF!" and would say 0 without a word. Names, rules and validations read a sheet too.
    [Fact]
    public void ANewSheetDoesNotGetANameThatAFormulaHoldsAlready()
    {
        Action<EditBook>[] readers =
        [
            .. ((string[])["Plain!A1", "plain!A1+B!A1", "SUM(Plain:B!A1)", "SUM(B:Plain!A1)"]).Select(
                formula => (Action<EditBook>)(book => book.Workbook.Sheets[0].SetFormula(At("A1"), formula))),
            book => book.Workbook.Names.Add(new DefinedName("rate", null, "Plain!$A$1", false, [])),
            book => book.Workbook.Names.Add(new DefinedName("rate", Id(book, "B"), "Plain!$A$1", false, [])),
        ];
        foreach (var put in readers)
        {
            var book = Book("*A/B");
            put(book);
            book = new EditBook(book.Workbook);

            AssertRefused(book, EditRefusal.SheetName, () => book.Editor.AddSheet(1, "Plain"), problem: SheetNameProblem.InFormula);
            DoUndoRedo(book, () => book.Editor.AddSheet(1, "Other"));
        }
    }

    // A text is no reference, and what cannot be read counts only with the name in it.
    [Fact]
    public void ANewSheetGetsANameThatNoFormulaReads()
    {
        var book = Book("*A/B");
        book.Workbook.Sheets[0].SetFormula(At("A1"), "\"Plain!A1\"");
        book.Workbook.Sheets[0].SetFormula(At("A2"), "1+");
        book.Workbook.Sheets[0].SetFormula(At("A3"), "[1]Plain!A1");
        book.Workbook.Sheets[0].SetFormula(At("A4"), "Plainer!A1");
        book = new EditBook(book.Workbook);

        DoUndoRedo(book, () => book.Editor.AddSheet(1, "Plain"));
    }

    // A word that is no name of a sheet refuses nothing, and no formula without the name is read at all.
    [Fact]
    public void AFormulaThatDoesNotNameTheSheetIsNotAskedFor()
    {
        var book = Book("*A/Data");
        book.Workbook.Sheets[0].SetFormula(At("A1"), "1+");
        book.Workbook.Sheets[0].SetFormula(At("A2"), "\"New data\"");
        book = new EditBook(book.Workbook);

        DoUndoRedo(book, () => Rename(book, "Data", "New"));
        DoUndoRedo(book, () => Delete(book, "New"));
        Assert.Equal("1+", book.FormulaOf("A1"));
    }

    [Fact]
    public void WhatTheFileSaysStandsInTheWay()
    {
        var book = Book("*A/B");
        var asked = new List<RecordedChange>();
        book.Workbook.ObstacleToSheetChange = change =>
        {
            asked.Add(change);
            return MoveObstacle.Picture;
        };

        AssertRefused(book, EditRefusal.CannotChangeSheet, () => Rename(book, "B", "New"), MoveObstacle.Picture);
        AssertRefused(book, EditRefusal.CannotChangeSheet, () => Delete(book, "B"), MoveObstacle.Picture);
        Assert.Equal(2, asked.Count);
        Assert.Equal((Id(book, "B"), "B", "New"), asked[0] is RecordedRename rename ? (rename.Sheet, rename.From, rename.To) : default);
        Assert.Equal((Id(book, "B"), "B"), asked[1] is RecordedRemoval removal ? (removal.Sheet, removal.Name) : default);
        Assert.Empty(book.Workbook.Changes);

        // These two name no sheet.
        Done(book.Editor.AddSheet(2, "New"));
        Done(book.Editor.MoveSheet(Id(book, "New"), 0));
        Assert.Equal(2, asked.Count);

        book.Workbook.ObstacleToSheetChange = _ => throw new IOException("A test.");
        AssertRefused(book, EditRefusal.FileNotReadable, () => Delete(book, "B"));
    }

    [Fact]
    public void TooManySheetsAreRefused()
    {
        var book = new EditBook(new Workbook());
        for (var i = 0; i < SheetLimits.MaxSheets; i++)
        {
            book.Workbook.AddSheet("s" + i);
        }

        book = new EditBook(book.Workbook);

        AssertRefused(book, EditRefusal.TooLarge, () => book.Editor.AddSheet(0, "New"));
        Assert.True(SheetLimits.MaxSheets < XlsxLimits.Default.MaxEntries);
    }

    [Fact]
    public void SheetsAndPlacesThatAreNotThereThrow()
    {
        var book = Book("*A/B");
        var b = Id(book, "B");
        Done(Delete(book, "B"));

        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.DeleteSheet(b));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.RenameSheet(b, "New"));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.MoveSheet(b, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.AddSheet(2, "New"));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.AddSheet(-1, "New"));
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Editor.MoveSheet(Id(book, "A"), 1));
        Assert.Throws<ArgumentNullException>(() => book.Editor.AddSheet(0, null!));
    }
}
