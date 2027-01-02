using System.Globalization;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Panes;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Editing;

/// <summary>Sheets that are added, renamed, moved and deleted in a window, and what it shows then.</summary>
public sealed class SheetCommandTests
{
    private const string Working = "Working";

    private static string Numbers(int count) => string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c></row>")));

    private static string OneFormula(string formula) => $"<row r=\"1\"><c r=\"A1\"><f>{formula}</f><v>0</v></c></row>";

    /// <summary>Three numbers, and in C9 a formula that reads the sheet One.</summary>
    private static string NumbersAndAFormula => Numbers(3) + "<row r=\"9\"><c r=\"C9\"><f>One!A1</f><v>1</v></c></row>";

    /// <summary>One, Two, a hidden one and Three.</summary>
    private static XlsxBuilder FourSheets() => new XlsxBuilder().Sheet(Numbers(200), name: "One").Sheet(Numbers(200), name: "Two").Sheet(Numbers(1), name: "Secret", state: "hidden").Sheet(Numbers(3), name: "Three");

    private static async Task<EditedSheet> OpenAsync(WindowFixture fixture, byte[]? content = null)
    {
        var sheet = await EditedSheet.OpenAsync(fixture, content ?? FourSheets().Build());
        await WaitAsync(() => sheet.Tab.Session.Outline.IsComplete && !sheet.Tab.IsReading && sheet.Tab.Session.IsIdle);
        return sheet;
    }

    private static async Task<EditOutcome?> EndAsync(Task<EditOutcome?> change)
    {
        await WaitAsync(() => change.IsCompleted);
        return await change;
    }

    private static async Task<EditOutcome?> ChangeAsync(EditedSheet sheet, CellCommand command)
    {
        var outcome = await EndAsync(sheet.Tab.Entries.ChangeSheetsAsync(command));
        await sheet.SettleAsync();
        return outcome;
    }

    private static async Task DoneAsync(EditedSheet sheet, CellCommand command) => Assert.Equal(EditRefusal.None, (await ChangeAsync(sheet, command))?.Refusal);

    private static void Undo(EditedSheet sheet) => sheet.Press(PhysicalKey.Z, sheet.Command);

    private static void Redo(EditedSheet sheet) => sheet.Press(sheet.Cells.MacOsKeys ? PhysicalKey.Z : PhysicalKey.Y, sheet.Cells.MacOsKeys ? sheet.Command | RawInputModifiers.Shift : sheet.Command);

    private static async Task UndoAsync(EditedSheet sheet)
    {
        Undo(sheet);
        await sheet.SettleAsync();
    }

    private static async Task RedoAsync(EditedSheet sheet)
    {
        Redo(sheet);
        await sheet.SettleAsync();
    }

    /// <summary>Types into a part of an array formula, and is at another sheet when the worker refuses it.</summary>
    private static async Task RefuseAndLeaveAsync(EditedSheet sheet, SheetId elsewhere)
    {
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A2");
        sheet.Type("5");
        sheet.Press(PhysicalKey.Enter);
        sheet.Tab.ShowSheet(elsewhere);
        gate.Set();
        await sheet.SettleAsync();
    }

    /// <summary>The names of all sheets in their order, the one on screen in brackets.</summary>
    private static string Names(EditedSheet sheet) => string.Join(' ', sheet.Tab.Session.Outline.Sheets.Select(each => each.Id == sheet.Tab.ActiveSheet ? $"[{each.Name}]" : each.Name));

    private static string Tabs(EditedSheet sheet)
    {
        var list = ((SheetTabStrip)sheet.Tab.View.SheetTabs!).List;
        return string.Join(' ', list.Items.Cast<SheetTabModel>().Select((each, at) => at == list.SelectedIndex ? $"[{each.Name}]" : each.Name));
    }

    private static string Rows(EditedSheet sheet, NavigatorGroup group = NavigatorGroup.Sheets)
    {
        var list = sheet.Window.Navigator!.List;
        return string.Join(' ', list.Items.OfType<NavigatorRow>().Where(row => row.Group == group).Select(row => ReferenceEquals(row, list.SelectedItem) ? $"[{row.Text}]" : row.Text));
    }

    private static SheetId IdOf(EditedSheet sheet, string name) => sheet.Tab.Session.Outline.Sheets.Single(each => each.Name == name).Id;

    [AvaloniaTheory]
    [InlineData("One", "[Two] Secret Three")]
    [InlineData("Two", "One Secret [Three]")]
    [InlineData("Three", "One [Two] Secret")]
    public async Task DeletingTheSheetOnScreenShowsTheNeighbour(string deleted, string expected)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.Tab.ShowSheet(IdOf(sheet, deleted));
        Layout(sheet.Window);

        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet));

        Assert.Equal(expected, Names(sheet));
        Assert.Same(sheet.Tab.Session.Scene(sheet.Tab.ActiveSheet), sheet.Cells.Scene);
        Assert.Equal("1", sheet.Value("A1"));
        Assert.Contains($"[{sheet.Cells.Announcer.Last}]", expected, StringComparison.Ordinal);
        Assert.True(sheet.Cells.IsFocused);
    }

    [AvaloniaFact]
    public async Task UndoShowsTheSheetAgainAtItsPosition()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var two = IdOf(sheet, "Two");
        sheet.Tab.ShowSheet(two);
        sheet.GoTo("B150:C151");
        sheet.Cells.ZoomTo(150);
        Layout(sheet.Window);
        var before = sheet.Cells.Position;
        Assert.True(before.ScrollY > 1_000);
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, two));
        Assert.Equal(("One Secret [Three]", 100, 0.0), (Names(sheet), sheet.Cells.Position.Zoom, sheet.Cells.Position.ScrollY));

        // Also from another sheet, as an undo goes to what it changed.
        sheet.Tab.ShowSheet(IdOf(sheet, "One"));
        sheet.GoTo("A7");
        await UndoAsync(sheet);
        AssertIsBack();
        Assert.Equal("Two", sheet.Cells.Announcer.Last);
        sheet.Tab.ShowSheet(IdOf(sheet, "One"));
        Assert.Equal(SheetKit.Range("A7"), sheet.Cells.Position.Selection.Primary);

        // And once more, with the undo right behind the deletion. What is made again leads where it led the first time.
        await RedoAsync(sheet);
        Assert.Equal("One Secret [Three]", Names(sheet));
        await UndoAsync(sheet);
        AssertIsBack();
        var deleting = sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, two));
        Undo(sheet);
        Assert.Equal(EditRefusal.None, (await EndAsync(deleting))?.Refusal);
        await sheet.SettleAsync();
        AssertIsBack();

        void AssertIsBack()
        {
            var now = sheet.Cells.Position;
            Assert.Equal(("One [Two] Secret Three", two), (Names(sheet), sheet.Tab.ActiveSheet));
            Assert.Equal((before.Selection, before.ScrollX, before.ScrollY, before.Zoom), (now.Selection, now.ScrollX, now.ScrollY, now.Zoom));
            Assert.Equal("150", sheet.Value("A150"));
        }
    }

    [AvaloniaFact]
    public async Task TheNavigatorAndTabsFollowEachOperation()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, FourSheets()
            .Workbook(after: "<definedNames><definedName name=\"Rate\">Two!$C$90</definedName><definedName name=\"Own\" localSheetId=\"1\">Two!$A$1</definedName></definedNames>").Build());
        sheet.Window.RunCommand(SheetsCommandIds.Navigator);
        Layout(sheet.Window);
        var two = IdOf(sheet, "Two");
        AssertAre("[One] Two Secret Three");
        Assert.Equal("Rate Own (Two)", Rows(sheet, NavigatorGroup.Names));

        // Behind the sheet on screen, and in front of it.
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        AssertAre("One [Sheet1] Two Secret Three");
        Assert.Equal((true, "Sheet1"), (sheet.Cells.Scene!.Sheet.IsComplete, sheet.Cells.Announcer.Last));
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: false));
        AssertAre("One [Sheet2] Sheet1 Two Secret Three");

        // The mark of the navigator stays at the sheet on screen under its new name, and no other sheet is shown.
        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, sheet.Tab.ActiveSheet, "Costs"));
        AssertAre("One [Costs] Sheet1 Two Secret Three");
        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, two, "Deux"));
        AssertAre("One [Costs] Sheet1 Deux Secret Three");
        Assert.Equal("Rate Own (Deux)", Rows(sheet, NavigatorGroup.Names));

        await DoneAsync(sheet, SheetCommands.Step(sheet.Tab, sheet.Tab.ActiveSheet, 1));
        AssertAre("One Sheet1 [Costs] Deux Secret Three");
        await DoneAsync(sheet, SheetCommands.Step(sheet.Tab, sheet.Tab.ActiveSheet, 1));
        await DoneAsync(sheet, SheetCommands.Step(sheet.Tab, sheet.Tab.ActiveSheet, 1));
        AssertAre("One Sheet1 Deux Secret Three [Costs]");
        Assert.Equal(EditRefusal.Nothing, (await ChangeAsync(sheet, SheetCommands.Step(sheet.Tab, sheet.Tab.ActiveSheet, 1)))?.Refusal);
        await DoneAsync(sheet, SheetCommands.Step(sheet.Tab, sheet.Tab.ActiveSheet, -1));
        AssertAre("One Sheet1 Deux Secret [Costs] Three");

        // One that is moved is shown.
        await DoneAsync(sheet, SheetCommands.Move(sheet.Tab, two, IdOf(sheet, "One"), isBehind: false));
        AssertAre("[Deux] One Sheet1 Secret Costs Three");
        await DoneAsync(sheet, SheetCommands.Move(sheet.Tab, two, IdOf(sheet, "Three"), isBehind: true));
        AssertAre("One Sheet1 Secret Costs Three [Deux]");

        // Another one than that on screen goes, and nothing else is shown.
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, IdOf(sheet, "Three")));
        AssertAre("One Sheet1 Secret Costs [Deux]");
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, two));
        AssertAre("One Sheet1 Secret [Costs]");
        Assert.Equal("Rate", Rows(sheet, NavigatorGroup.Names));
        Assert.Equal("Secret", Rows(sheet, NavigatorGroup.Hidden));

        string[] steps = ["One Sheet1 Secret Costs [Deux]", "One Sheet1 Secret Costs [Three] Deux", "[Deux] One Sheet1 Secret Costs Three", "One Sheet1 [Deux] Secret Costs Three"];
        foreach (var step in steps)
        {
            await UndoAsync(sheet);
            AssertAre(step);
        }

        while (sheet.Tab.Session.Status.CanUndo)
        {
            await UndoAsync(sheet);
            AssertAre(Names(sheet));
        }

        Assert.Equal("One Two Secret Three", Names(sheet).Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal));
        while (sheet.Tab.Session.Status.CanRedo)
        {
            await RedoAsync(sheet);
            AssertAre(Names(sheet));
        }

        Assert.Equal("One Sheet1 Secret [Costs]", Names(sheet));

        // The hidden one has no tab, and the navigator lists it by itself.
        void AssertAre(string names)
        {
            var visible = names.Replace("Secret ", "", StringComparison.Ordinal);
            Assert.Equal((names, visible, visible), (Names(sheet), Tabs(sheet), Rows(sheet)));
        }
    }

    [AvaloniaFact]
    public async Task TheNavigatorFollowsTheTablesAndChartsOfASheet()
    {
        using var fixture = new WindowFixture();
        const string Table = $"<table xmlns=\"{XlsxBuilder.Main}\" id=\"1\" name=\"Goods\" displayName=\"Goods\" ref=\"A1:B2\"><autoFilter ref=\"A1:B2\"/><tableColumns count=\"2\"><tableColumn id=\"1\" name=\"x\"/><tableColumn id=\"2\" name=\"y\"/></tableColumns></table>";
        const string Cells = "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>x</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>y</t></is></c></row><row r=\"2\"><c r=\"A2\"><v>1</v></c><c r=\"B2\"><v>2</v></c></row>";
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(Numbers(1), name: "One")
            .Sheet(Cells, after: $"<tableParts xmlns:r=\"{XlsxBuilder.Rel}\" count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>", name: "Two")
            .Part("xl/tables/table1.xml", Table, XlsxBuilder.WorkbookType.Replace("sheet.main", "table", StringComparison.Ordinal), "xl/worksheets/sheet2.xml", XlsxBuilder.Rel + "/table").Build());
        sheet.Window.RunCommand(SheetsCommandIds.Navigator);
        Layout(sheet.Window);
        Assert.Equal("Goods", Rows(sheet, NavigatorGroup.Tables));

        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, IdOf(sheet, "Two")));
        Assert.Equal(("[One]", ""), (Names(sheet), Rows(sheet, NavigatorGroup.Tables)));
        await UndoAsync(sheet);
        Assert.Equal(("One [Two]", "Goods"), (Names(sheet), Rows(sheet, NavigatorGroup.Tables)));
    }

    [AvaloniaFact]
    public async Task AnOpenEntryIsCommittedFirst()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var one = sheet.Tab.ActiveSheet;
        sheet.GoTo("B2");
        sheet.Type("42");
        Assert.NotNull(sheet.Entry);

        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        Assert.Equal((null, "One [Sheet1] Two Secret Three"), (sheet.Entry, Names(sheet)));
        sheet.Tab.ShowSheet(one);
        Assert.Equal("42", sheet.Value("B2"));

        // They are two steps.
        await UndoAsync(sheet);
        Assert.Equal(("[One] Two Secret Three", "42"), (Names(sheet), sheet.Value("B2")));
        await UndoAsync(sheet);
        Assert.Equal(("[One] Two Secret Three", ""), (Names(sheet), sheet.Value("B2")));

        // One that cannot be read stays open, and nothing else is done.
        sheet.Type("=SUM(");
        Assert.Null(await ChangeAsync(sheet, SheetCommands.Delete(sheet.Tab, one)));
        Assert.Equal(("=SUM(", "[One] Two Secret Three", false), (sheet.Entry?.Text, Names(sheet), sheet.Tab.Session.Status.CanUndo));
    }

    // That it cannot be made turns out only at the worker, when the deletion was sent behind it already.
    [AvaloniaFact]
    public async Task AnEntryThatIsRefusedKeepsItsSheet()
    {
        using var fixture = new WindowFixture();
        var array = "<row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:A3\">Two!A1:A3</f><v>1</v></c></row>";
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(array, name: "One").Sheet(Numbers(3), name: "Two").Build());
        sheet.GoTo("A2");
        sheet.Type("5");

        Assert.Null(await ChangeAsync(sheet, SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet)));
        await WaitAsync(() => sheet.Tab.Entries.Reason is not null);
        Assert.Equal(("[One] Two", false), (Names(sheet), sheet.Tab.IsDirty));
        Assert.Contains(SheetsStrings.RefusedPartOfArray, sheet.Tab.Entries.Reason, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ASheetChangeMakesTheTabDirtyAndUndoCleanAgain()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var two = IdOf(sheet, "Two");
        Func<CellCommand>[] changes =
        [
            () => SheetCommands.Add(sheet.Tab, isBehind: true),
            () => SheetCommands.Rename(sheet.Tab, two, "Deux"),
            () => SheetCommands.Move(sheet.Tab, two, IdOf(sheet, "One"), isBehind: false),
            () => SheetCommands.Delete(sheet.Tab, two),
        ];
        Assert.False(sheet.Tab.IsDirty);
        foreach (var change in changes)
        {
            await DoneAsync(sheet, change());
            Assert.Equal((true, true), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
            await UndoAsync(sheet);
            Assert.Equal((false, false), (sheet.Tab.IsDirty, sheet.Tab.Chip.IsDirty));
            Assert.Equal("One Two Secret Three", string.Join(' ', sheet.Tab.Session.Outline.Sheets.Select(each => each.Name)));
        }

        // What is not done changes nothing.
        Assert.Equal(EditRefusal.Nothing, (await ChangeAsync(sheet, SheetCommands.Rename(sheet.Tab, two, "Two")))?.Refusal);
        Assert.Equal((false, null), (sheet.Tab.IsDirty, sheet.Window.Status.Message));
    }

    [AvaloniaFact]
    public async Task ANewSheetHasTheLowestNumberThatIsFree()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(Numbers(1), name: "SHEET1").Sheet(Numbers(1), name: "sheet3", state: "hidden").Build());
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        Assert.Equal("SHEET1 Sheet2 [Sheet4] sheet3", Names(sheet));
    }

    // A formula reads a sheet that is not there: one of that name would give it a value all at once.
    [AvaloniaFact]
    public async Task ANewSheetHasNoNameThatAFormulaHolds()
    {
        TestCulture.Use("de");
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(OneFormula("Tabelle1!A1+Tabelle2!A1"), name: "One").Build());
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: false));
        Assert.Equal("[Tabelle3] One", Names(sheet));
    }

    [AvaloniaTheory]
    [InlineData("a/b", SheetNameProblem.Character)]
    [InlineData("two", SheetNameProblem.Taken)]
    [InlineData("", SheetNameProblem.Empty)]
    [InlineData("half <high>", SheetNameProblem.Character)]
    [InlineData("<low> half", SheetNameProblem.Character)]
    public async Task ANameThatIsNoneIsRefusedWithItsProblem(string name, SheetNameProblem problem)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.Tab.ShowSheet(IdOf(sheet, "Three"));

        // An attribute cannot hold half of a character.
        name = name.Replace("<high>", "\uD83D", StringComparison.Ordinal).Replace("<low>", "\uDE00", StringComparison.Ordinal);
        var outcome = await ChangeAsync(sheet, SheetCommands.Rename(sheet.Tab, IdOf(sheet, "One"), name));

        Assert.Equal((EditRefusal.SheetName, problem), (outcome?.Refusal, outcome?.NameProblem));
        var words = problem switch
        {
            SheetNameProblem.Empty => "A sheet needs a name.",
            SheetNameProblem.Taken => "Another sheet already has this name. It may be hidden.",
            _ => "This name has a character that the name of a sheet cannot have, such as : \\ / ? * [ or ].",
        };
        Assert.Equal(("One Two Secret [Three]", words), (Names(sheet), sheet.Window.Status.Message));
        Assert.Equal((false, false), (sheet.Tab.IsDirty, sheet.Tab.Session.Status.CanUndo));

        // A whole character of this kind is a name.
        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, IdOf(sheet, "One"), "\uD83D\uDE00"));
    }

    [AvaloniaFact]
    public async Task TheLastSheetThatIsShownStays()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(Numbers(1), name: "One").Sheet(Numbers(1), name: "Secret", state: "hidden").Build());
        Assert.Equal(EditRefusal.LastSheet, (await ChangeAsync(sheet, SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet)))?.Refusal);
        Assert.Equal(("[One] Secret", SheetsStrings.RefusedLastSheet), (Names(sheet), sheet.Window.Status.Message));
    }

    [AvaloniaFact]
    public async Task AChartSheetIsRenamedMovedAndDeleted()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        var chart = IdOf(sheet, "b");
        sheet.Tab.ShowSheet(chart);
        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, chart, "Curve"));
        Assert.Equal("a [Curve]", Names(sheet));
        await DoneAsync(sheet, SheetCommands.Step(sheet.Tab, chart, -1));
        Assert.Equal(("[Curve] a", SheetsStrings.ChartNotShown), (Names(sheet), sheet.Tab.View.Statement));
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, chart));
        Assert.Equal(("[a]", "1", null), (Names(sheet), sheet.Value("A1"), sheet.Tab.View.Statement));
        await UndoAsync(sheet);
        Assert.Equal(("[Curve] a", SheetsStrings.ChartNotShown), (Names(sheet), sheet.Tab.View.Statement));

        // A chart sheet takes the place of a sheet that goes, and says what it is.
        sheet.Tab.ShowSheet(IdOf(sheet, "a"));
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        sheet.Tab.ShowSheet(IdOf(sheet, "a"));
        await DoneAsync(sheet, SheetCommands.Step(sheet.Tab, IdOf(sheet, "Curve"), 1));
        await DoneAsync(sheet, SheetCommands.Step(sheet.Tab, IdOf(sheet, "Curve"), 1));
        sheet.Tab.ShowSheet(IdOf(sheet, "Sheet1"));
        Assert.Equal("a [Sheet1] Curve", Names(sheet));
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet));
        Assert.Equal(("a [Curve]", $"Curve. {SheetsStrings.ChartNotShown}"), (Names(sheet), sheet.Cells.Announcer.Last));
    }

    // An undo goes to what it changed, and a chart sheet can be that, also from a sheet of cells.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoAndRedoLeadToAChartSheet(bool isElsewhere)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        var (cells, chart) = (IdOf(sheet, "a"), IdOf(sheet, "b"));
        sheet.Tab.ShowSheet(chart);
        (Func<CellCommand> Change, string Done, string Undone)[] changes =
        [
            (() => SheetCommands.Rename(sheet.Tab, chart, "Curve"), "a [Curve]", "a [b]"),
            (() => SheetCommands.Move(sheet.Tab, chart, cells, isBehind: false), "[b] a", "a [b]"),
            (() => SheetCommands.Delete(sheet.Tab, chart), "[a]", "a [b]"),
        ];
        foreach (var (change, done, undone) in changes)
        {
            await DoneAsync(sheet, change());
            Assert.Equal(done, Names(sheet));
            GoElsewhere();
            await UndoAsync(sheet);
            Assert.Equal((undone, $"b. {SheetsStrings.ChartNotShown}"), (Names(sheet), sheet.Cells.Announcer.Last));
            GoElsewhere();
            await RedoAsync(sheet);
            Assert.Equal(done, Names(sheet));
            await UndoAsync(sheet);
            Assert.Equal(undone, Names(sheet));
        }

        void GoElsewhere()
        {
            if (isElsewhere)
            {
                sheet.Tab.ShowSheet(cells);
            }
        }
    }

    // The new sheet was added beside a chart sheet, which is on screen again without it, and named once.
    [AvaloniaFact]
    public async Task UndoOfANewSheetLeadsBackToAChartSheet()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"));
        sheet.Tab.ShowSheet(IdOf(sheet, "b"));
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        Assert.Equal("a b [Sheet1]", Names(sheet));
        var said = sheet.Cells.Announcer.Count;

        await UndoAsync(sheet);

        Assert.Equal(("a [b]", SheetsStrings.ChartNotShown), (Names(sheet), sheet.Tab.View.Statement));
        Assert.Equal((said + 1, $"b. {SheetsStrings.ChartNotShown}"), (sheet.Cells.Announcer.Count, sheet.Cells.Announcer.Last));
        await RedoAsync(sheet);
        Assert.Equal("a b [Sheet1]", Names(sheet));
    }

    // What is on screen is named when it is another sheet, or the one that was changed.
    [AvaloniaFact]
    public async Task ASheetThatStaysOnScreenIsNotNamedAgain()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var (one, two, three) = (IdOf(sheet, "One"), IdOf(sheet, "Two"), IdOf(sheet, "Three"));
        sheet.Tab.VisitSheet(three);
        var said = sheet.Cells.Announcer.Count;
        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, one, "Uno"));
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, two));
        Assert.Equal(("Uno Secret [Three]", said), (Names(sheet), sheet.Cells.Announcer.Count));

        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, three, "Tres"));
        Assert.Equal((said + 1, "Tres"), (sheet.Cells.Announcer.Count, sheet.Cells.Announcer.Last));
        await UndoAsync(sheet);
        Assert.Equal((said + 2, "Three"), (sheet.Cells.Announcer.Count, sheet.Cells.Announcer.Last));
        await DoneAsync(sheet, SheetCommands.Move(sheet.Tab, three, one, isBehind: false));
        Assert.Equal(("[Three] Uno Secret", said + 3, "Three"), (Names(sheet), sheet.Cells.Announcer.Count, sheet.Cells.Announcer.Last));
    }

    // The user has gone on while it was under way: he keeps his place.
    [AvaloniaFact]
    public async Task WhoeverWentOnKeepsHisSheet()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        var adding = sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Add(sheet.Tab, isBehind: true));
        sheet.Tab.ShowSheet(IdOf(sheet, "Two"));
        sheet.GoTo("A9");
        gate.Set();
        Assert.Equal(EditRefusal.None, (await EndAsync(adding))?.Refusal);
        await sheet.SettleAsync();
        Assert.Equal(("One Sheet1 [Two] Secret Three", SheetKit.Range("A9")), (Names(sheet), sheet.Cells.Position.Selection.Primary));

        // His own sheet can go under him, and the neighbor comes.
        using var second = new ManualResetEventSlim();
        _ = sheet.HoldWorker(second);
        var deleting = sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet));
        sheet.GoTo("A10");
        second.Set();
        Assert.Equal(EditRefusal.None, (await EndAsync(deleting))?.Refusal);
        await sheet.SettleAsync();
        Assert.Equal(("One Sheet1 Secret [Three]", "Three"), (Names(sheet), sheet.Cells.Announcer.Last));
    }

    // Nobody waits for the one before.
    [AvaloniaFact]
    public async Task SeveralOneAfterTheOtherAreMadeInTheirOrder()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var (one, two) = (sheet.Tab.ActiveSheet, IdOf(sheet, "Two"));
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        Task<EditOutcome?>[] changes =
        [
            sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, one)),
            sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, one)),
            sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Rename(sheet.Tab, one, "Uno")),
            sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Rename(sheet.Tab, two, "Deux")),
        ];
        gate.Set();
        foreach (var (change, expected) in changes.Zip([EditRefusal.None, EditRefusal.Nothing, EditRefusal.Nothing, EditRefusal.None]))
        {
            Assert.Equal(expected, (await EndAsync(change))?.Refusal);
        }

        await sheet.SettleAsync();
        Assert.Equal(("[Deux] Secret Three", null), (Names(sheet), sheet.Window.Status.Message));
        Undo(sheet);
        Undo(sheet);
        await sheet.SettleAsync();
        Assert.Equal(("[One] Two Secret Three", false), (Names(sheet), sheet.Tab.IsDirty));
    }

    // What is typed there in the moment before it goes has no place any more.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsTypedIntoASheetThatGoesIsSaidToBeLost(bool isEnded)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        var deleting = sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet));
        sheet.Type("7");
        Assert.NotNull(sheet.Entry);
        if (isEnded)
        {
            sheet.Press(PhysicalKey.Enter);
        }

        gate.Set();
        Assert.Equal(EditRefusal.None, (await EndAsync(deleting))?.Refusal);
        await sheet.SettleAsync();
        Assert.Equal(("[Two] Secret Three", null, false), (Names(sheet), sheet.Entry, sheet.Tab.Entries.HasAny));
        Assert.Equal(SheetsStrings.NoteTextNotKept, sheet.Window.Status.Message);
        Assert.True(sheet.Cells.IsFocused);

        // It is back without it, and the cells take keys.
        await UndoAsync(sheet);
        Assert.Equal(("[One] Two Secret Three", "1"), (Names(sheet), sheet.Value("A1")));
        sheet.Type("8");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal(1, sheet.Tab.Session.Outline.Sheets.Count(each => each.Name == "One"));
    }

    // An entry that was refused waits for its cell, and a formula for a reference: both lose a sheet.
    [AvaloniaFact]
    public async Task WhatWaitsForASheetThatGoesWaitsNoMore()
    {
        using var fixture = new WindowFixture();
        var array = "<row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:A3\">Two!A1:A3</f><v>1</v></c></row>";
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(array, name: "One").Sheet(Numbers(3), name: "Two").Sheet(Numbers(3), name: "Three").Build());
        var (one, two) = (sheet.Tab.ActiveSheet, IdOf(sheet, "Two"));
        await RefuseAndLeaveAsync(sheet, two);
        Assert.NotNull(sheet.Tab.Entries.WaitingReason);
        Assert.Equal(sheet.Tab.Entries.WaitingReason, sheet.Window.Status.Message);
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, one));
        Assert.Equal(("[Two] Three", false, SheetsStrings.NoteTextNotKept), (Names(sheet), sheet.Tab.Entries.HasAny, sheet.Window.Status.Message));

        sheet.Tab.ShowSheet(IdOf(sheet, "Three"));
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        var deleting = sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, two));
        sheet.Type("=");
        sheet.Tab.ShowSheet(two);
        gate.Set();
        Assert.Equal(EditRefusal.None, (await EndAsync(deleting))?.Refusal);
        await WaitAsync(() => sheet.Tab.Outline.Sheets.Count == 1);
        Assert.Equal(("[Three]", "="), (Names(sheet), sheet.Entry?.Text));
        sheet.Press(PhysicalKey.Escape);
        Assert.Null(sheet.Entry);
    }

    // What refers to the sheet is written anew with it, and is no place to go to.
    [AvaloniaTheory]
    [InlineData("Two")]
    [InlineData("Three")]
    public async Task UndoAndRedoShowTheSheetAndNotTheFormulasThatReadIt(string elsewhere)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(Numbers(3), name: "One").Sheet(NumbersAndAFormula, name: "Two").Sheet(Numbers(3), name: "Three").Build());
        var (one, two) = (sheet.Tab.ActiveSheet, IdOf(sheet, "Two"));
        sheet.GoTo("B2");
        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, one, "Uno"));
        sheet.Tab.ShowSheet(IdOf(sheet, elsewhere));
        await UndoAsync(sheet);
        AssertShown("[One] Two Three", "One", "B2");
        sheet.Tab.ShowSheet(IdOf(sheet, elsewhere));
        await RedoAsync(sheet);
        AssertShown("[Uno] Two Three", "Uno", "B2");
        Assert.Equal("Uno!A1", FormulaOfTwo());
        await UndoAsync(sheet);

        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, one));
        AssertShown("[Two] Three", "Two", "A1");
        Assert.Equal("#REF!", FormulaOfTwo());
        sheet.Tab.ShowSheet(IdOf(sheet, elsewhere));
        await UndoAsync(sheet);
        AssertShown("[One] Two Three", "One", "B2");
        await RedoAsync(sheet);
        AssertShown("[Two] Three", "Two", "A1");

        string? FormulaOfTwo()
        {
            sheet.Tab.ShowSheet(two);
            sheet.GoTo("C9");
            var text = ((FormulaBar)sheet.Tab.View.FormulaBar!).ContentBox.Text?.TrimStart('=');
            sheet.GoTo("A1");
            return text;
        }

        void AssertShown(string names, string said, string cell) =>
            Assert.Equal((names, said, SheetKit.Cell(cell)), (Names(sheet), sheet.Cells.Announcer.Last, sheet.Cells.Position.Selection.Input));
    }

    // A redo takes the sheet too, and leads to another one than that on screen: the words outlive the way there.
    [AvaloniaTheory]
    [InlineData("Two", false)]
    [InlineData("Three", false)]
    [InlineData("Two", true)]
    [InlineData("Three", true)]
    public async Task ARedoThatTakesASheetSaysWhatIsLostWithIt(string elsewhere, bool isRead)
    {
        using var fixture = new WindowFixture();
        var array = "<row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:A3\">Two!A1:A3</f><v>1</v></c></row>";
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet(array, name: "One").Sheet(isRead ? NumbersAndAFormula : Numbers(3), name: "Two").Sheet(Numbers(3), name: "Three").Build());
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet));
        await UndoAsync(sheet);
        sheet.Tab.ShowSheet(IdOf(sheet, "One"));
        await RefuseAndLeaveAsync(sheet, IdOf(sheet, elsewhere));
        Assert.NotNull(sheet.Tab.Entries.WaitingReason);
        Assert.Null(EntryController.ReasonOf(sheet.Tab, SheetsCommandIds.Redo));

        await RedoAsync(sheet);

        Assert.Equal(("[Two] Three", false, SheetsStrings.NoteTextNotKept), (Names(sheet), sheet.Tab.Entries.HasAny, sheet.Window.Status.Message));

        // What the user does next takes the words away.
        sheet.Press(PhysicalKey.ArrowDown);
        Assert.Null(sheet.Window.Status.Message);
    }

    // Two names of one cell are two entries: the mark does not go from one to the other.
    [AvaloniaFact]
    public async Task TheNavigatorMarksNoOtherNameOfTheSameCell()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, FourSheets()
            .Workbook(after: "<definedNames><definedName name=\"Rate\">Two!$C$90</definedName><definedName name=\"Own\" localSheetId=\"1\">Two!$C$90</definedName></definedNames>").Build());
        sheet.Window.RunCommand(SheetsCommandIds.Navigator);
        Layout(sheet.Window);
        var list = sheet.Window.Navigator!.List;
        list.SelectedItem = list.Items.OfType<NavigatorRow>().Single(row => row.Text == "Own (Two)");
        Assert.Equal("Rate [Own (Two)]", Rows(sheet, NavigatorGroup.Names));

        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, IdOf(sheet, "Two"), "Deux"));

        Assert.Equal("Rate Own (Deux)", Rows(sheet, NavigatorGroup.Names));
    }

    [AvaloniaFact]
    public async Task ATabThatNobodySeesSaysNothing()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.Window.RunCommand(SheetsCommandIds.New);
        await WaitAsync(() => sheet.Window.Workspace.Active != sheet.Tab);
        var other = sheet.Window.Workspace.Active!;
        sheet.Window.Workspace.Select(sheet.Tab);
        Layout(sheet.Window);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        var before = sheet.Cells.Announcer.Last;
        var deleting = sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet));
        sheet.Window.Workspace.Select(other);
        gate.Set();
        Assert.Equal(EditRefusal.None, (await EndAsync(deleting))?.Refusal);
        Assert.Equal(("[Two] Secret Three", before), (Names(sheet), sheet.Cells.Announcer.Last));
    }

    [AvaloniaFact]
    public async Task ASlowChangeSaysThatItWorksAndNothingElseIsTaken()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        Assert.Null(SheetCommands.ReasonOf(sheet.Tab));
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        var deleting = sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(sheet.Tab, sheet.Tab.ActiveSheet));
        await WaitAsync(() => sheet.Window.Status.Hint == Working);
        Assert.Equal(Working, sheet.Cells.Announcer.Last);
        Assert.Equal(SheetsStrings.ReasonStillWorking, SheetCommands.ReasonOf(sheet.Tab));
        Assert.All(
            SheetsCommandCatalog.Commands.Select(each => each.Id).Where(EditCommands.ChangesCells),
            id => Assert.Equal((id, SheetsStrings.ReasonStillWorking), (id, EditCommands.ReasonOf(sheet.Tab, id))));
        Assert.Null(await EndAsync(sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Add(sheet.Tab, isBehind: true))));
        sheet.Type("7");
        Assert.Equal((null, SheetsStrings.ReasonStillWorking), (sheet.Entry, sheet.Window.Status.Message));

        // Another sheet can be looked at.
        sheet.Tab.ShowSheet(IdOf(sheet, "Three"));
        gate.Set();
        Assert.Equal(EditRefusal.None, (await EndAsync(deleting))?.Refusal);
        await sheet.SettleAsync();
        Assert.Equal(("Two Secret [Three]", null), (Names(sheet), SheetCommands.ReasonOf(sheet.Tab)));
        Assert.NotEqual(Working, sheet.Window.Status.Hint);
    }

    [AvaloniaFact]
    public async Task ATextFileGetsSheetsAndIsSavedAsAWorkbook()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenTextAsync(fixture);
        var first = sheet.Tab.ActiveSheet;
        Assert.Null(sheet.Tab.Choices!.ReasonOf(SheetsCommandIds.CsvSeparator));
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: false));
        await DoneAsync(sheet, SheetCommands.Rename(sheet.Tab, first, "Data"));
        Assert.Equal("[Sheet2] Data", Names(sheet));
        Assert.NotNull(sheet.Tab.Choices!.ReasonOf(SheetsCommandIds.CsvSeparator));
        sheet.Type("5");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();

        var path = Path.Combine(fixture.Folder, "saved.xlsx");
        var saving = sheet.Tab.SaveAsync(path, isSaveAs: true, overwriteChanged: false);
        await WaitAsync(() => saving.IsCompleted);
        Assert.Null((await saving).Failure);
        using var file = XlsxFile.Open(path);
        Assert.Equal(["Sheet2", "Data"], file.Workbook.Sheets.Select(each => each.Name));
    }

    [AvaloniaFact]
    public async Task ANewWorkbookGetsSheetsAndLosesItsFirst()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.RunCommand(SheetsCommandIds.New);
        await WaitAsync(() => window.Workspace.Active?.View.Cells.Scene is { Sheet.IsComplete: true });
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        EditedSheet.SetKeys(sheet.Tab, fixture.IsMac);
        var first = sheet.Tab.ActiveSheet;
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        await DoneAsync(sheet, SheetCommands.Delete(sheet.Tab, first));
        Assert.Equal("[Sheet2]", Names(sheet));

        // The number is free again.
        await DoneAsync(sheet, SheetCommands.Add(sheet.Tab, isBehind: true));
        Assert.Equal("Sheet2 [Sheet1]", Names(sheet));
        var path = Path.Combine(fixture.Folder, "saved.xlsx");
        var saving = sheet.Tab.SaveAsync(path, isSaveAs: true, overwriteChanged: false);
        await WaitAsync(() => saving.IsCompleted);
        Assert.Null((await saving).Failure);
        using var file = XlsxFile.Open(path);
        Assert.Equal(["Sheet2", "Sheet1"], file.Workbook.Sheets.Select(each => each.Name));
    }
}
