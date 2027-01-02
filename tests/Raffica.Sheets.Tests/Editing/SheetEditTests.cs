using System.Globalization;
using System.Text.RegularExpressions;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Engine.Support;
using Raffica.TestSupport;
using Xunit;
using static Raffica.Sheets.Tests.Editing.EditBook;

namespace Raffica.Sheets.Tests.Editing;

/// <summary>Adding, renaming, deleting and moving sheets with all that follows, compared with what Excel does (testdata/sheets-manage).</summary>
public sealed partial class SheetEditTests
{
    private const string X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private const string Xm = "http://schemas.microsoft.com/office/excel/2006/main";

    /// <summary>Excel's answers: what was done to which sheet with which argument, where the thing stood, and what it was before and after.</summary>
    private static (string Kind, string Sheet, string Argument, string Place, string What, string Before, string After)[] Answers { get; } =
    [
        .. File.ReadAllLines(Path.Combine(TestData.Root, "testdata", "sheets-manage", "excel.tsv"))
            .Select(line => line.Split('\t'))
            .Where(f => f.Length == 4 && f[0].Split('/').Length == 4)
            .Select(f => (f[0].Split('/'), f))
            .Select(each => (each.Item1[0], each.Item1[1], each.Item1[2], each.Item1[3], each.f[1], each.f[2], each.f[3])),
    ];

    /// <summary>A workbook with these sheets, a hidden one in parentheses and a chart sheet in braces; the one with an asterisk is active.</summary>
    private static EditBook Book(string order, EditOptions? options = null)
    {
        var workbook = new Workbook();
        foreach (var each in order.Split('/'))
        {
            var sheet = workbook.AddSheet(each.Trim('*', '(', ')', '{', '}'));
            sheet.Visibility = each.Contains('(', StringComparison.Ordinal) ? SheetVisibility.Hidden : SheetVisibility.Visible;
            if (each.Contains('{', StringComparison.Ordinal))
            {
                (sheet.Kind, sheet.IsLoaded) = (SheetKind.Chart, false);
            }

            if (each.StartsWith('*'))
            {
                workbook.ActiveSheet = sheet.Id;
            }
        }

        workbook.MarkClean();
        return new EditBook(workbook, options);
    }

    private static Worksheet Named(EditBook book, string name) => book.Workbook.Sheets.Single(sheet => sheet.Name == name);

    private static SheetId Id(EditBook book, string name) => Named(book, name).Id;

    private static string OrderOf(EditBook book) => string.Join('/', book.Workbook.Sheets.Select(sheet => (sheet.Id == book.Workbook.ActiveSheet ? "*" : string.Empty)
        + (sheet.Kind == SheetKind.Chart ? $"{{{sheet.Name}}}" : sheet.Visibility == SheetVisibility.Visible ? sheet.Name : $"({sheet.Name})")));

    private static void AssertSound(EditBook book)
    {
        Assert.Equal(0, book.Editor.Failures);
        Assert.Equal(0, book.Calculator.Failures);
    }

    /// <summary>Does an edit, and takes it back and makes it again twice: each time the workbook is what it was before or after it.</summary>
    private static EditOutcome DoUndoRedo(EditBook book, Func<EditOutcome> edit)
    {
        var (before, order) = (book.Workbook.Freeze(), OrderOf(book));
        var outcome = edit();
        Done(outcome);
        var (after, orderAfter) = (book.Workbook.Freeze(), OrderOf(book));
        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Undo());
            AssertSame(before, book.Workbook);
            Assert.Equal(order, OrderOf(book));
            Done(book.Editor.Redo());
            AssertSame(after, book.Workbook);
            Assert.Equal(orderAfter, OrderOf(book));
        }

        AssertSound(book);
        return outcome;
    }

    private static EditOutcome Delete(EditBook book, string name) => book.Editor.DeleteSheet(Id(book, name));

    private static EditOutcome Rename(EditBook book, string name, string to) => book.Editor.RenameSheet(Id(book, name), to);

    /// <summary>The workbook that Excel was asked in, with the formulas it was asked for.</summary>
    private static (EditBook Book, Func<List<(string What, string Before, string Now)>> Texts) AskedFor(string kind, string argument, params string[] sets)
    {
        var workbook = new Workbook();
        foreach (var name in (string[])["Data", "Home", "A", "B", "C", "Last", "My Sheet", "O'Brien", "1999"])
        {
            workbook.AddSheet(name).SetValue(At("A1"), CellValue.Num(1 << workbook.Sheets.Count));
        }

        var (data, home) = (workbook.Sheets[0], workbook.Sheets[1]);
        data.Tables.Add(Table("Table_D", "M1:N3", "h1", "h2"));
        workbook.Names.Add(new DefinedName("global_name", null, "Last!$A$1", false, []));
        if (kind == "rename")
        {
            workbook.Names.Add(new DefinedName("local_name", data.Id, "Data!$B$1", false, []));
        }

        var places = new List<(string, string, Func<string>)>();
        foreach (var (_, _, _, place, what, before, _) in Answers.Where(answer => answer.Kind == kind && answer.Sheet == "Data" && answer.Argument == argument
            && answer.What is "formula" or "name" && sets.Contains(answer.Place.Split(' ')[0])))
        {
            var row = places.Count + 1;
            switch (place.Split(' ')[1])
            {
                case "name" or "localname":
                    var (name, local) = ("name_" + row, place.EndsWith("localname", StringComparison.Ordinal));
                    workbook.Names.Add(new DefinedName(name, local ? home.Id : null, before, false, []));
                    places.Add((place, before, () => workbook.Names.Single(each => each.Name == name).Formula));
                    break;
                case "array":
                    home.Cells.SetFormula(row, 2, home.Formulas.Add(new CellFormula(FormulaKind.Array, before, new CellRef(row, 2), new CellRange(new CellRef(row, 2), new CellRef(row, 2)), [])));
                    places.Add((place, before, () => home.FormulaText(new CellRef(row, 2))!));
                    break;
                case var on:
                    var sheet = on == "self" ? data : home;
                    sheet.SetFormula(new CellRef(row, 0), before);
                    places.Add((place, before, () => sheet.FormulaText(new CellRef(row, 0))!));
                    break;
            }
        }

        workbook.MarkClean();
        return (new EditBook(workbook), () => places.ConvertAll(place => (place.Item1, place.Item2, place.Item3())));
    }

    private static List<(string, string, string)> Expected(string kind, string argument, params string[] sets) =>
    [
        .. Answers.Where(answer => answer.Kind == kind && answer.Sheet == "Data" && answer.Argument == argument && answer.What is "formula" or "name" && sets.Contains(answer.Place.Split(' ')[0]))
            .Select(answer => (answer.Place, answer.Before, answer.After)),
    ];

    private static SheetTable Table(string name, string range, params string[] columns) => new(
        1, name, EditBook.Range(range), false, false, columns, null,
        $"<table xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" id=\"1\" name=\"{name}\" displayName=\"{name}\" ref=\"{range}\" headerRowCount=\"0\">"
        + $"<tableColumns count=\"{columns.Length}\">{string.Concat(columns.Select((column, i) => $"<tableColumn id=\"{i + 1}\" name=\"{column}\"/>"))}</tableColumns></table>");

    private static string Extension(string formula) =>
        $"<extLst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><ext uri=\"{{78C0D931-6437-407d-A8EE-F0AAD7539E65}}\" xmlns:x14=\"{X14}\"><x14:conditionalFormattings>"
        + $"<x14:conditionalFormatting xmlns:xm=\"{Xm}\"><x14:cfRule type=\"expression\" priority=\"3\" id=\"{{00000000-0000-0000-0000-000000000001}}\"><xm:f>{formula}&gt;1</xm:f></x14:cfRule>"
        + "<xm:sqref>A1:A5</xm:sqref></x14:conditionalFormatting></x14:conditionalFormattings></ext>"
        + $"<ext uri=\"{{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}}\" xmlns:x14=\"{X14}\"><x14:dataValidations xmlns:xm=\"{Xm}\" count=\"1\"><x14:dataValidation type=\"list\">"
        + $"<x14:formula1><xm:f>{formula}</xm:f></x14:formula1><xm:sqref>B1</xm:sqref></x14:dataValidation></x14:dataValidations></ext></extLst>";

    /// <summary>Data, Home and Last, and on Home everything that can name a sheet.</summary>
    private static EditBook WithEverything()
    {
        var book = Book("*Data/Home/Last");
        var (workbook, home) = (book.Workbook, Named(book, "Home"));
        Named(book, "Data").SetValue(At("A1"), CellValue.Num(5));
        home.SetFormula(At("A1"), "Data!A1+1");
        home.ConditionalFormats.Add(new ConditionalFormat(
            [EditBook.Range("A1:A5")],
            [
                new ConditionalRule("expression", 1, null, false, null, ["Data!$A$1>1"], [], null),
                new ConditionalRule("colorScale", 2, null, false, null, [], [], "<colorScale xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><cfvo type=\"formula\" val=\"Data!$A$1\"/><cfvo type=\"max\"/></colorScale>"),
            ]));
        home.Validations.Add(new DataValidation([EditBook.Range("B1")], "whole", "between", "Data!$A$1", "Data!$A$2", []));
        home.Hyperlinks.Add(new Hyperlink(EditBook.Range("C1"), null, "Data!A1", null, null));
        home.Unknown.Elements.Add(new UnknownElement("extLst", Extension("Data!$A$1")));
        var table = Table("Table_H", "E1:F3", "one", "two");
        home.Tables.Add(table with { Xml = table.Xml.Replace("name=\"two\"/>", "name=\"two\"><calculatedColumnFormula>Data!$A$1+1</calculatedColumnFormula></tableColumn>", StringComparison.Ordinal) });
        workbook.Names.Add(new DefinedName("whole", null, "Data!$A$1", false, []));
        workbook.Names.Add(new DefinedName("limited", home.Id, "Data!$A$1:$B$2", false, []));
        workbook.MarkClean();
        return new EditBook(workbook);
    }

    private static string TextsOf(EditBook book)
    {
        var home = Named(book, "Home");
        var (format, validation) = (home.ConditionalFormats[0], home.Validations[0]);
        return string.Join(" | ", home.FormulaText(At("A1")), format.Rules[0].Formulas[0], Regex.Match(format.Rules[1].ChildXml!, "val=\"(.*?)\"").Groups[1].Value,
            validation.Formula1, validation.Formula2, string.Join(" | ", book.Workbook.Names.Select(name => name.Formula)),
            string.Join(" | ", Regex.Matches(home.Unknown.Elements[0].Xml, "<xm:f>(.*?)</xm:f>").Select(match => match.Groups[1].Value)),
            Regex.Match(home.Tables[0].Xml, "<calculatedColumnFormula>(.*?)</calculatedColumnFormula>").Groups[1].Value);
    }

    [Fact]
    public void ADeletedSheetLeavesRefAsInExcel()
    {
        var (book, texts) = AskedFor("delete", "", "refs", "table", "text");
        var expected = Expected("delete", "", "refs", "table", "text");
        Assert.True(expected.Count >= 75, $"{expected.Count} formulas");

        DoUndoRedo(book, () => Delete(book, "Data"));

        Assert.Equal(expected, texts());
    }

    [Theory]
    [InlineData("My data")]
    [InlineData("Jack's")]
    [InlineData("DATA")]
    public void ARenamedSheetIsFollowedAsInExcel(string name)
    {
        string[] sets = ["refs", "table", "local", "self", "selflocal", "text"];
        var (book, texts) = AskedFor("rename", name, sets);
        var expected = Expected("rename", name, sets);
        Assert.True(expected.Count > 70, $"{expected.Count} formulas");

        DoUndoRedo(book, () => Rename(book, "Data", name));

        Assert.Equal(expected, texts());
    }

    [Fact]
    public void ARenameFollowsInFormulasNamesRulesAndValidations()
    {
        var book = WithEverything();

        var outcome = DoUndoRedo(book, () => Rename(book, "Data", "My data"));

        Assert.Equal(
            "'My data'!A1+1 | 'My data'!$A$1>1 | 'My data'!$A$1 | 'My data'!$A$1 | 'My data'!$A$2 | 'My data'!$A$1 | 'My data'!$A$1:$B$2 | 'My data'!$A$1&gt;1 | 'My data'!$A$1 | 'My data'!$A$1+1",
            TextsOf(book));
        Assert.Equal(Id(book, "My data"), outcome.Sheet);
        Assert.Empty(outcome.Changed);
        book.Run();
        Assert.Equal(CellValue.Num(6), Named(book, "Home").Cells.Get(0, 0));
    }

    [Fact]
    public void ADeleteFollowsInNamesRulesAndValidations()
    {
        var book = WithEverything();

        DoUndoRedo(book, () => Delete(book, "Data"));

        Assert.Equal("#REF!+1 | #REF!>1 | #REF! | #REF! | #REF! | #REF! | #REF! | #REF!&gt;1 | #REF! | #REF!+1", TextsOf(book));
        book.Run();
        Assert.Equal(CellValue.Err(CellError.Ref), Named(book, "Home").Cells.Get(0, 0));
    }

    [Fact]
    public void LinksInsideTheWorkbookStayAsInExcel()
    {
        foreach (var edit in (Func<EditBook, EditOutcome>[])[book => Rename(book, "Data", "New"), book => Delete(book, "Data")])
        {
            var book = WithEverything();
            var link = Named(book, "Home").Hyperlinks[0];

            Done(edit(book));

            Assert.Same(link, Named(book, "Home").Hyperlinks[0]);
            Assert.Equal("Data!A1", link.Location);
        }
    }

    [Fact]
    public void ASheetIsAddedWhereItIsWanted()
    {
        var lines = Answers.Where(answer => answer is { Kind: "add", Place: "order", What: "order" } && answer.Argument is not ("again" or "twice")).ToList();
        Assert.Equal(8, lines.Count);
        foreach (var (_, _, argument, _, _, before, after) in lines)
        {
            var book = Book(before);
            var at = argument.Split(' ') switch
            {
                ["before", var name] => Named(book, name).Index,
                ["after", var name] => Named(book, name).Index + 1,
                _ => book.Workbook.Sheet(book.Workbook.ActiveSheet).Index,
            };

            var outcome = DoUndoRedo(book, () => book.Editor.AddSheet(at, "Tabelle1"));

            Assert.Equal(after, OrderOf(book));
            Assert.Equal(Id(book, "Tabelle1"), outcome.Sheet);
            Assert.True(Named(book, "Tabelle1") is { IsLoaded: true, Kind: SheetKind.Cells });
        }
    }

    [Fact]
    public void AMovedSheetStandsBeforeTheNextVisibleOne()
    {
        var lines = Answers.Where(answer => answer is { Kind: "move", Place: "order" }).ToList();
        Assert.True(lines.Count >= 19, $"{lines.Count} moves");
        foreach (var (_, sheet, argument, _, _, before, after) in lines)
        {
            var book = Book(before);
            var (place, beside) = (argument.Split(' ')[0], argument.Split(' ')[1]);
            var others = book.Workbook.Sheets.Select(each => each.Name).Where(name => name != sheet).ToList();
            var to = beside == sheet ? Named(book, sheet).Index : others.IndexOf(beside) + (place == "after" ? 1 : 0);
            EditOutcome Move() => book.Editor.MoveSheet(Id(book, sheet), to);

            if (after == before)
            {
                var marks = book.Marks();
                Assert.Equal(EditRefusal.Nothing, Move().Refusal);
                Assert.Equal(marks, book.Marks());
            }
            else
            {
                var outcome = DoUndoRedo(book, Move);
                Assert.Equal(book.Workbook.SheetToShow(), outcome.Sheet);
            }

            Assert.True(after == OrderOf(book), $"{sheet} {argument} in {before}: {OrderOf(book)}, Excel: {after}");
        }
    }

    [Fact]
    public void TheSheetShownAfterADelete()
    {
        var lines = Answers.Where(answer => answer is { Kind: "delete", Place: "order" }).ToList();
        Assert.True(lines.Count >= 18, $"{lines.Count} deletes");
        foreach (var (_, sheet, _, _, what, before, after) in lines)
        {
            var book = Book(before);

            // Excel would show the chart sheet that stays, which Sheets cannot.
            if (what == "refused" || (before, sheet) == ("*A/{K}", "A"))
            {
                AssertRefused(book, EditRefusal.LastSheet, () => Delete(book, sheet));
                continue;
            }

            var deleted = Id(book, sheet);
            var outcome = DoUndoRedo(book, () => Delete(book, sheet));

            Assert.True(after == OrderOf(book), $"{sheet} of {before}: {OrderOf(book)}, Excel: {after}");
            Assert.Equal(book.Workbook.SheetToShow(), outcome.Sheet);
            Assert.NotEqual(deleted, outcome.Sheet);
        }
    }

    // A chart sheet is a place to be led to as well; a hidden sheet is none.
    [Theory]
    [InlineData("A/*{K}/B", "add", "K", "New", "K", "New")]
    [InlineData("*A/{K}/B", "rename", "K", "A", "K", "K")]
    [InlineData("*A/{K}/B", "move", "K", "K", "K", "K")]
    [InlineData("A/*{K}/B", "delete", "K", "B", "K", "B")]
    [InlineData("A/B/*{K}", "delete", "A", "K", "A", "K")]
    [InlineData("*A/(H)", "rename", "H", "A", "A", "A")]
    public void AnEditLeadsToASheetAndNamesTheOneItWasAbout(string before, string edit, string sheet, string shown, string undone, string redone)
    {
        var book = Book(before);
        var ids = book.Workbook.Sheets.ToDictionary(each => each.Name, each => each.Id);
        ids.Add("New", book.Workbook.NextId);
        var edited = ids[edit == "add" ? "New" : sheet];

        AssertLeadsTo(shown, edit switch
        {
            "add" => book.Editor.AddSheet(2, "New"),
            "rename" => Rename(book, sheet, "Other"),
            "move" => book.Editor.MoveSheet(edited, 0),
            _ => Delete(book, sheet),
        });
        AssertLeadsTo(undone, book.Editor.Undo());
        AssertLeadsTo(redone, book.Editor.Redo());

        // An edit of cells is about no sheet.
        var typed = book.Editor.Enter(ids[before.Contains("A/B", StringComparison.Ordinal) ? "B" : "A"], new CellRef(0, 0), "1", CultureInfo.InvariantCulture);
        Done(typed);
        Assert.Equal((null, null), (typed.Sheet, typed.EditedSheet));

        void AssertLeadsTo(string name, EditOutcome outcome)
        {
            Done(outcome);
            Assert.Equal((ids[name], edited), (outcome.Sheet, outcome.EditedSheet));
        }
    }

    // Cells whose formulas are written anew are nothing the user edited.
    [Fact]
    public void AChangeOfTheSheetsNamesNoCells()
    {
        var book = Book("*A/B");
        Done(book.Editor.Enter(Id(book, "B"), new CellRef(8, 2), "=A!A1", CultureInfo.InvariantCulture));
        foreach (var edit in new Func<EditOutcome>[] { () => Rename(book, "A", "Other"), () => Delete(book, "Other") })
        {
            EditOutcome[] outcomes = [edit(), book.Editor.Undo(), book.Editor.Redo()];
            Assert.All(outcomes, outcome =>
            {
                Done(outcome);
                Assert.Empty(outcome.Changed);
            });
        }
    }

    [Theory]
    [InlineData("*A/(H)", "H", "Hidden one")]
    [InlineData("*A/{K}", "K", "Chart one")]
    [InlineData("*A/B", "B", "Renamed")]
    public void ARenameLeavesTheActiveSheet(string before, string sheet, string name)
    {
        var book = Book(before);

        DoUndoRedo(book, () => Rename(book, sheet, name));

        Assert.Equal(Answers.Single(answer => answer.Kind == "rename" && answer.Place == "order" && answer.Argument == name).After, OrderOf(book));
    }

    [Fact]
    public void UndoShowsTheSheetItIsAbout()
    {
        var book = Book("*A/B/(H)/{K}");
        var (a, b) = (Id(book, "A"), Id(book, "B"));

        Assert.Equal(a, Rename(book, "B", "New").Sheet);
        Assert.Equal(b, book.Editor.Undo().Sheet);
        Assert.Equal(b, book.Editor.Redo().Sheet);

        Assert.Equal(a, Delete(book, "New").Sheet);
        Assert.Equal(b, book.Editor.Undo().Sheet);
        Assert.Equal(a, book.Editor.Redo().Sheet);

        // One that cannot be shown.
        Assert.Equal(a, Rename(book, "H", "Hidden").Sheet);
        Assert.Equal(a, book.Editor.Undo().Sheet);

        var added = book.Editor.AddSheet(0, "Added").Sheet;
        Assert.Equal(Id(book, "Added"), added);
        Assert.Equal(a, book.Editor.Undo().Sheet);
        Assert.Equal(added, book.Editor.Redo().Sheet);

        Done(book.Editor.SetValues(a, At("A1"), Row(1)));
        Assert.Null(book.Editor.Undo().Sheet);
    }

    [Fact]
    public void UndoAfterEachSheetOperationGivesTheWorkbookBack()
    {
        var book = WithEverything();
        book.Run();
        Func<EditOutcome>[] edits =
        [
            () => book.Editor.AddSheet(1, "New"),
            () => Rename(book, "Data", "My data"),
            () => book.Editor.MoveSheet(Id(book, "Last"), 0),
            () => book.Editor.SetFormula(Id(book, "New"), At("A1"), "'My data'!A1"),
            () => Delete(book, "My data"),
        ];
        var states = new List<(Workbook Workbook, string Order)> { (book.Workbook.Freeze(), OrderOf(book)) };
        foreach (var edit in edits)
        {
            Done(edit());
            states.Add((book.Workbook.Freeze(), OrderOf(book)));
        }

        for (var round = 0; round < 2; round++)
        {
            for (var i = edits.Length - 1; i >= 0; i--)
            {
                Done(book.Editor.Undo());
                AssertSame(states[i].Workbook, book.Workbook);
                Assert.Equal(states[i].Order, OrderOf(book));
            }

            Assert.False(book.Editor.CanUndo);
            for (var i = 1; i <= edits.Length; i++)
            {
                Done(book.Editor.Redo());
                AssertSame(states[i].Workbook, book.Workbook);
                Assert.Equal(states[i].Order, OrderOf(book));
            }
        }

        AssertSound(book);
    }

    [Fact]
    public void ANewSheetWithADeletedNameThenBothUndone()
    {
        var book = Book("*A/B");
        var sheet = Named(book, "B");
        sheet.SetValue(At("A1"), CellValue.Num(7));
        book.Workbook.Sheets[0].SetFormula(At("A1"), "B!A1");
        book = new EditBook(book.Workbook);
        var before = book.Workbook.Freeze();

        Done(Delete(book, "B"));
        Done(book.Editor.AddSheet(1, "B"));
        Assert.NotEqual(sheet.Id, Id(book, "B"));
        Assert.Equal("#REF!", book.FormulaOf("A1"));
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());

        AssertSame(before, book.Workbook);
        Assert.Same(sheet, Named(book, "B"));
        book.Run();
        Assert.Equal(CellValue.Num(7), book["A1"]);
        AssertSound(book);
    }

    // The steps of a sheet that a later step has removed are asked for again once it is back.
    [Fact]
    public void AnEditOfADeletedSheetIsUndoneAndRedoneWithIt()
    {
        var book = Book("*A/B");
        var b = Id(book, "B");
        var states = new List<Workbook> { book.Workbook.Freeze() };
        Done(book.Editor.SetFormula(b, At("A1"), "A!A1+1"));
        states.Add(book.Workbook.Freeze());
        Done(Delete(book, "B"));
        states.Add(book.Workbook.Freeze());

        for (var i = 0; i < 2; i++)
        {
            Done(book.Editor.Undo());
            AssertSame(states[1], book.Workbook);
            Done(book.Editor.Undo());
            AssertSame(states[0], book.Workbook);
            Done(book.Editor.Redo());
            AssertSame(states[1], book.Workbook);
            Done(book.Editor.Redo());
            AssertSame(states[2], book.Workbook);
        }

        AssertSound(book);
    }

    [Fact]
    public void StateIsTheFormerOneAfterAnUndo()
    {
        var book = Book("*A/B");
        var before = book.Editor.State;

        Done(Delete(book, "B"));
        var after = book.Editor.State;
        Done(book.Editor.Undo());

        Assert.NotEqual(before, after);
        Assert.Equal(before, book.Editor.State);
        Done(book.Editor.Redo());
        Assert.Equal(after, book.Editor.State);
    }

    [Fact]
    public void DeletingALargeSheetDoesNotAskForTheHistory()
    {
        var book = Book("*A/B");
        var sheet = Named(book, "B");
        for (var row = 0; row < 400_000; row++)
        {
            for (var col = 0; col < 5; col++)
            {
                sheet.Cells.Set(row, col, CellValue.Num(row));
            }
        }

        book = new EditBook(book.Workbook);
        Assert.True(2_000_000L * 9 > book.Editor.Options.MaxBytes);

        Done(Delete(book, "B"));

        Assert.InRange(book.Editor.HistoryBytes, 1, 4096);
        Done(book.Editor.Undo());
        Assert.Same(sheet, Named(book, "B"));
    }

    [Fact]
    public void RemovedSheetsBeyondTheCellLimitsDropTheOldestSteps()
    {
        var book = Book("*A/B/C/D");
        foreach (var name in (string[])["B", "C", "D"])
        {
            for (var row = 0; row < 100; row++)
            {
                Named(book, name).SetValue(new CellRef(row, 0), CellValue.Num(row));
            }
        }

        book = new EditBook(book.Workbook);
        book.Editor.MostRemoved = (250, 1_000);
        book.Set("A1", 1);
        Done(Delete(book, "B"));
        Done(Delete(book, "C"));
        Assert.Equal(3, book.Editor.HistorySteps);

        Done(Delete(book, "D"));

        // The first two go: the oldest one holds no sheet, but the one behind it cannot go without it.
        Assert.Equal(2, book.Editor.HistorySteps);
        Done(book.Editor.Undo());
        Done(book.Editor.Undo());
        Assert.Equal("*A/C/D", OrderOf(book));
        Assert.False(book.Editor.CanUndo);

        // A single sheet beyond them is still taken back.
        book.Editor.MostRemoved = (10, 1);
        Done(Delete(book, "C"));
        Assert.True(book.Editor.CanUndo);
        AssertSound(book);
    }

    [Fact]
    public void FormulasAreLetGoOfWhileTheHistoryHoldsARemovedSheet()
    {
        var book = Book("*A/B", new EditOptions { MaxSteps = 4 }).ReleaseAlways();
        Done(book.Editor.SetFormula(Id(book, "B"), At("A1"), "A!A1"));
        Done(book.Editor.SetFormula(Id(book, "B"), At("A1"), "A!A2"));
        Done(Delete(book, "B"));
        for (var i = 0; i < 4; i++)
        {
            Done(book.Formula("A1", $"{i}+1"));
            AssertSound(book);
        }

        for (var i = 0; i < 4; i++)
        {
            Done(book.Editor.Undo());
        }

        AssertSound(book);
    }

    [Fact]
    public void ACalculatedWorkbookIsRightAfterEachOperation()
    {
        var calculated = new CalculatedBook("Home", "Data", "Last");
        calculated.Fill("A1", 5, null, 1).Fill("A2", 7, null, 1);
        calculated.Fill("A1", "=Data!A1", 5).Fill("A2", "=SUM(Data!A1:A2)", 12).Fill("A5", "=INDIRECT(\"New!A1\")", CellValue.Err(CellError.Ref));
        calculated.FillArray("C1:C2", "=Data!A1:A2*2", 10, 14);
        calculated.Open();
        calculated.Run();
        var book = new EditBook(calculated);

        void AssertValues(params object[] values)
        {
            book.Run();
            Assert.Equal(values.Select(value => value is CellError error ? CellValue.Err(error) : CellValue.Num(Convert.ToDouble(value, CultureInfo.InvariantCulture))),
                ((string[])["A1", "A2", "A5", "C1", "C2"]).Select(cell => Named(book, "Home").Cells.Get(At(cell).Row, At(cell).Col)));
            Assert.Equal(0, book.Calculator.NotCurrentCells);
            AssertSound(book);
        }

        Done(Rename(book, "Data", "New"));
        AssertValues(5, 12, 5, 10, 14);
        Done(book.Editor.AddSheet(1, "Data"));
        AssertValues(5, 12, 5, 10, 14);
        Done(book.Editor.MoveSheet(Id(book, "Last"), 0));
        AssertValues(5, 12, 5, 10, 14);

        // Both cells of the array formula are told, not only its first one.
        Done(Delete(book, "New"));
        AssertValues(CellError.Ref, CellError.Ref, CellError.Ref, CellError.Ref, CellError.Ref);
        Done(book.Editor.Undo());
        AssertValues(5, 12, 5, 10, 14);
        Done(book.Editor.Redo());
        AssertValues(CellError.Ref, CellError.Ref, CellError.Ref, CellError.Ref, CellError.Ref);
        for (var i = 0; i < 4; i++)
        {
            Done(book.Editor.Undo());
        }

        AssertValues(5, 12, CellError.Ref, 10, 14);
    }

    [Fact]
    public void ASheetWithATableThatReadsTheSheetIsFollowedOnceTold()
    {
        var calculated = new CalculatedBook("Home", "Data");
        calculated.Fill("A1", 5, null, 1).Fill("A1", "=rate*2", 10);
        calculated.Workbook.Names.Add(new DefinedName("rate", null, "base+0", false, []));
        calculated.Workbook.Names.Add(new DefinedName("base", null, "Data!$A$1", false, []));
        calculated.Open();
        calculated.Run();
        var book = new EditBook(calculated);

        Done(Delete(book, "Data"));
        book.Run();
        Assert.Equal(CellValue.Err(CellError.Ref), book["A1"]);
        Done(book.Editor.Undo());
        book.Run();

        Assert.Equal(CellValue.Num(10), book["A1"]);
        AssertSound(book);
    }

    [Fact]
    public void TheCalculatorIsToldOfTheSheetsOnceAndOfWholeArrays()
    {
        var calculated = new CalculatedBook("Home", "Data");
        calculated.Fill("A1", "=Data!A1", 0).FillArray("C1:C3", "=Data!A1:A3*2", 0, 0, 0);
        calculated.Open();
        calculated.Run();
        var book = new EditBook(calculated);
        var told = new List<string>();
        book.Editor.Tell = (sheet, range) =>
        {
            told.Add($"{book.Workbook.Sheet(sheet).Name}!{range}");
            book.Calculator.CellsChanged(sheet, range);
        };

        foreach (var edit in (Func<EditOutcome>[])[() => Rename(book, "Data", "New"), book.Editor.Undo, book.Editor.Redo])
        {
            told.Clear();
            Done(edit());
            Assert.Equal(["Home!A1", "Home!C1:C3"], told.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void ACalculatorThatFailsBeginsAnew()
    {
        var calculated = new CalculatedBook("Home", "Data");
        calculated.Fill("A1", 5, null, 1).Fill("A1", "=Data!A1", 5);
        calculated.Open();
        calculated.Run();
        var book = new EditBook(calculated);
        book.Editor.Tell = (_, _) => throw new InvalidOperationException("A test.");

        Done(Delete(book, "Data"));
        book.Run();

        Assert.Equal(1, book.Editor.Failures);
        Assert.Equal(CellValue.Err(CellError.Ref), book["A1"]);
    }
}
