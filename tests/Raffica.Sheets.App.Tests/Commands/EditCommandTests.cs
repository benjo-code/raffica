using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Commands;

/// <summary>The commands that change cells, from the key or the ribbon to the workbook.</summary>
public sealed class EditCommandTests
{
    private const string EntryOpen = "Finish the entry in the cell first.";
    private const string OneRange = "This works with a single range only.";
    private const string AllSheets = "This moves cells, so all sheets have to be read first.";
    private const string Working = "Working";

    // Two sheets, the first one with 200 numbers in column A; its C1:C3 is an array, and F1 adds up A1:A5.
    private static byte[] Values()
    {
        var rows = string.Concat(Enumerable.Range(1, 200).Select(i => string.Create(
            CultureInfo.InvariantCulture,
            $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c>{(i == 1 ? "<c r=\"C1\"><f t=\"array\" ref=\"C1:C3\">A1:A3</f><v>1</v></c><c r=\"F1\"><f>SUM(A1:A5)</f><v>15</v></c>" : "")}</row>")));
        return new XlsxBuilder().Sheet(rows).Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c><c r=\"B1\" t=\"s\"><v>0</v></c></row>", name: "Other").SharedStrings("word").Build();
    }

    private static async Task<EditedSheet> OpenAsync(WindowFixture fixture, string culture = "")
    {
        var sheet = await EditedSheet.OpenAsync(fixture, Values(), culture);
        await WaitAsync(() => sheet.Tab.Session.Scene(Nth(1)) is { Sheet.IsComplete: true } && !sheet.Tab.IsReading);
        return sheet;
    }

    private static CommandDefinition CommandOf(EditedSheet sheet, string id) =>
        sheet.Window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static string? ReasonOf(EditedSheet sheet, string id) => CommandOf(sheet, id).CurrentDisabledReason;

    private static async Task ChooseAsync(EditedSheet sheet, string id, string value)
    {
        CommandOf(sheet, id).Picker!.Chosen(value);
        await sheet.SettleAsync();
    }

    private static async Task RunAsync(EditedSheet sheet, string id)
    {
        sheet.Window.RunCommand(id);
        Pump();
        await sheet.SettleAsync();
    }

    // Whether a row or a column has a header.
    private static bool Shows(EditedSheet sheet, RegionKind kind, int line)
    {
        sheet.Window.CaptureRenderedFrame()?.Dispose();
        return sheet.Cells.LastFrame!.Regions.Where(r => r.Kind == kind).SelectMany(r => r.Cells).Any(box => (kind == RegionKind.RowHeaders ? box.Cell.Row : box.Cell.Col) == line);
    }

    // The history has no room for a change of more than a few cells.
    private static async Task ShrinkHistoryAsync(EditedSheet sheet)
    {
        await sheet.Tab.Session.EditAsync(Nth(0), editor =>
        {
            editor.Options = editor.Options with { MaxBytes = 2_000 };
            return new EditOutcome(EditRefusal.Nothing, []);
        });
        Pump();
    }

    private static async Task AnswerAsync(Dialog card, bool isContinued)
    {
        var button = Named<Button>(card, isContinued ? "PART_Continue" : "PART_Cancel");
        await WaitAsync(() => button.IsEnabled);
        Click(button);
    }

    [Fact]
    public void EveryRefusalHasWordsInBothLanguages()
    {
        foreach (var language in new[] { "en", "de" })
        {
            TestCulture.Use(language);
            var refusals = Enum.GetValues<EditRefusal>().Where(each => each is not (EditRefusal.None or EditRefusal.CannotMove)).Select(each => RefusalText.Of(new EditOutcome(each, [])));
            var obstacles = Enum.GetValues<MoveObstacle>().Where(each => each != MoveObstacle.None).Select(each => RefusalText.Of(new EditOutcome(EditRefusal.CannotMove, []) { Obstacle = each }));
            var names = Enum.GetValues<SheetNameProblem>().Where(each => each != SheetNameProblem.None).Select(each => RefusalText.Of(new EditOutcome(EditRefusal.SheetName, []) { NameProblem = each }));
            List<string> words = [.. refusals, .. obstacles, .. names];
            Assert.Equal(Enum.GetValues<EditRefusal>().Length + Enum.GetValues<MoveObstacle>().Length + Enum.GetValues<SheetNameProblem>().Length - 4, words.Count);
            Assert.All(words, text => Assert.False(string.IsNullOrWhiteSpace(text)));
            Assert.DoesNotContain(SheetsStrings.RefusedOther, words);
            Assert.Equal(words.Count, words.Distinct().Count());
        }
    }

    // Ctrl and the character: on a German keyboard the semicolon is Shift and the comma. Without a word of the system it is the key of a US keyboard.
    [AvaloniaTheory]
    [InlineData(false, Key.OemSemicolon, RawInputModifiers.Control, ";", true)]
    [InlineData(false, Key.OemSemicolon, RawInputModifiers.Control | RawInputModifiers.Shift, ":", false)]
    [InlineData(false, Key.OemComma, RawInputModifiers.Control | RawInputModifiers.Shift, ";", true)]
    [InlineData(false, Key.OemPeriod, RawInputModifiers.Control | RawInputModifiers.Shift, ":", false)]
    [InlineData(false, Key.OemSemicolon, RawInputModifiers.Control, null, true)]
    [InlineData(false, Key.OemSemicolon, RawInputModifiers.Control | RawInputModifiers.Shift, null, false)]
    [InlineData(true, Key.OemComma, RawInputModifiers.Control | RawInputModifiers.Shift, ";", true)]
    [InlineData(true, Key.OemComma, RawInputModifiers.Meta | RawInputModifiers.Shift, ";", false)]
    [InlineData(true, Key.OemSemicolon, RawInputModifiers.Meta, null, false)]
    public async Task DateAndTimeKeysWorkOnGermanAndUsKeyboards(bool isMac, Key key, RawInputModifiers modifiers, string? symbol, bool isDate)
    {
        using var fixture = new WindowFixture(isMac);
        var sheet = await OpenAsync(fixture, "de-DE");
        sheet.Window.SymbolOfKey = _ => symbol;
        EditCommands.Clock = () => new DateTime(2026, 12, 30, 14, 5, 59);
        try
        {
            sheet.GoTo("B2");
            sheet.Window.KeyPress(key, modifiers, PhysicalKey.None, symbol);
            sheet.Window.KeyRelease(key, modifiers, PhysicalKey.None, symbol);
            Pump();
        }
        finally
        {
            EditCommands.Clock = static () => DateTime.Now;
        }

        // It is typed, and Enter ends it.
        Assert.Equal((isDate ? "30.12.2026" : "14:05", EntryMode.Enter, true), (sheet.Entry?.Text, sheet.Entry!.Mode, sheet.Box.IsFocused));
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal(CellKind.Number, sheet.Kind("B2"));
        Assert.Equal(isDate ? 46386 : 845 / 1440.0, sheet.Cell("B2").Number, 9);
    }

    // The letter that such a key has on a keyboard is not the semicolon.
    [AvaloniaFact]
    public async Task AnotherCharacterOnTheKeyIsNoDate()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.Window.SymbolOfKey = _ => "ü";
        sheet.GoTo("B2");
        sheet.Window.KeyPress(Key.OemSemicolon, RawInputModifiers.Control, PhysicalKey.Semicolon, null);
        Pump();
        Assert.Null(sheet.Entry);
    }

    [AvaloniaTheory]
    [InlineData("en-US")]
    [InlineData("en-GB")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("")]
    public async Task TheDateAndTheTimeAreReadAsSuch(string culture)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, culture);
        foreach (var (id, cell) in new[] { (SheetsCommandIds.Today, "B2"), (SheetsCommandIds.TimeNow, "B3") })
        {
            sheet.GoTo(cell);
            sheet.Window.RunCommand(id);
            Pump();
            sheet.Press(PhysicalKey.Enter);
            await sheet.SettleAsync();
            Assert.Equal((cell, CellKind.Number), (cell, sheet.Kind(cell)));
        }

        Assert.InRange(sheet.Cell("B2").Number, 46000, 80000);
        Assert.InRange(sheet.Cell("B3").Number, 0, 1);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHugeDeleteAsksOnceAndThenRuns(bool isContinued)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        await ShrinkHistoryAsync(sheet);
        sheet.GoTo("A1:A200");
        sheet.Press(PhysicalKey.Delete);
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        var card = Card(sheet.Window);
        Assert.Equal("This cannot be undone", card.Title);
        Assert.Equal("1", sheet.Value("A1"));
        await AnswerAsync(card, isContinued);
        await sheet.SettleAsync();
        await WaitAsync(() => sheet.Cells.IsFocused);
        Assert.False(sheet.Window.Host.IsOpen);
        Assert.Equal(isContinued ? (string.Empty, string.Empty) : ("1", "200"), (sheet.Value("A1"), sheet.Value("A200")));
        Assert.Equal((null, "There is nothing to undo."), (sheet.Window.Status.Message, ReasonOf(sheet, SheetsCommandIds.Undo)));

        // The room in the history is as it was: a small change can be undone, and a large one asks again.
        sheet.GoTo("A7");
        sheet.Type("70");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Null(ReasonOf(sheet, SheetsCommandIds.Undo));
    }

    // The key was on its way before there was a question, so it is no answer that loses the history.
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task AKeyThatWasOnItsWayDoesNotLoseTheHistory(PhysicalKey key)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E1");
        sheet.Type("keep");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        await ShrinkHistoryAsync(sheet);
        sheet.GoTo("A1:A200");
        sheet.Press(PhysicalKey.Delete);
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        sheet.Press(key);
        await sheet.SettleAsync();
        Assert.Equal(("1", "200", "keep", true), (sheet.Value("A1"), sheet.Value("A200"), sheet.Value("E1"), sheet.Tab.Session.Status.CanUndo));
    }

    // Ctrl+Enter over many cells is the same question. Given up, the text is there again.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHugeEntryAsksToo(bool isContinued)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        await ShrinkHistoryAsync(sheet);
        sheet.GoTo("A1:A200");
        sheet.Type("5");
        sheet.Press(PhysicalKey.Enter, sheet.Command);
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        await AnswerAsync(Card(sheet.Window), isContinued);
        await sheet.SettleAsync();
        if (isContinued)
        {
            Assert.Equal((null, "5", "5"), (sheet.Entry, sheet.Value("A1"), sheet.Value("A200")));
            return;
        }

        await WaitAsync(() => sheet.Entry is not null && sheet.Box.IsFocused);
        Assert.Equal(("5", SheetsStrings.RefusedHistory, "1"), (sheet.Entry!.Text, sheet.Window.Status.Message, sheet.Value("A1")));
    }

    // Made again behind what was typed since, a delete would take that away: nobody is asked, and it is said.
    [AvaloniaFact]
    public async Task NothingIsAskedWhenTheUserWentOn()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        await ShrinkHistoryAsync(sheet);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A1:A200");
        sheet.Press(PhysicalKey.Delete);
        sheet.GoTo("A9");
        sheet.Type("90");
        sheet.Press(PhysicalKey.Enter);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((false, "1", "90"), (sheet.Window.Host.IsOpen, sheet.Value("A1"), sheet.Value("A9")));
        Assert.Equal(SheetsStrings.RefusedHistory, sheet.Window.Status.Message);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteEmptiesTheCellsAtOnce(bool isMac)
    {
        using var fixture = new WindowFixture(isMac);
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A2:A4");
        sheet.Press(PhysicalKey.Delete);
        sheet.Window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal((string.Empty, string.Empty, "5", "2"), (sheet.Drawn("A2"), sheet.Drawn("A4"), sheet.Drawn("A5"), sheet.Value("A2")));

        // F2 edits what shows.
        sheet.GoTo("A3");
        sheet.Press(PhysicalKey.F2);
        Assert.Equal(string.Empty, sheet.Entry?.Text);
        sheet.Press(PhysicalKey.Escape);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((string.Empty, string.Empty, "5", "6"), (sheet.Value("A2"), sheet.Value("A4"), sheet.Value("A5"), sheet.Value("F1")));
        sheet.Press(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        Assert.Equal(("2", "15", SheetKit.Range("A2:A4")), (sheet.Value("A2"), sheet.Value("F1"), sheet.Cells.Position.Selection.Primary));
    }

    // Also with whole columns, of which a sheet has a million rows each.
    [AvaloniaTheory]
    [InlineData("A2:A3", "A5")]
    [InlineData("A1:A1048576", "D1:E1048576")]
    public async Task DeleteTakesSeveralRangesInOneStep(string first, string second)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("A2");
        sheet.Cells.Restore(GridSelection.At(SheetKit.Cell("A2")) with { Active = SheetKit.Range(second).Last, Anchor = SheetKit.Range(second).First, Others = [SheetKit.Range(first)] });
        sheet.Press(PhysicalKey.Delete);
        await sheet.SettleAsync();
        Assert.Null(sheet.Window.Status.Message);
        Assert.Equal((string.Empty, string.Empty), (sheet.Value("A2"), sheet.Value("A3")));
        sheet.Press(PhysicalKey.Z, RawInputModifiers.Control);
        await sheet.SettleAsync();
        Assert.Equal(("2", "3", "5"), (sheet.Value("A2"), sheet.Value("A3"), sheet.Value("A5")));
        Assert.Equal("There is nothing to undo.", ReasonOf(sheet, SheetsCommandIds.Undo));
    }

    [AvaloniaFact]
    public async Task FillKeysCopyTheFirstRowAndColumn()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("A1:A4");
        sheet.Press(PhysicalKey.D, RawInputModifiers.Control);
        await sheet.SettleAsync();
        Assert.Equal(("1", "1", "5"), (sheet.Value("A2"), sheet.Value("A4"), sheet.Value("A5")));

        // One column takes the one on its left.
        sheet.GoTo("B5:B6");
        sheet.Press(PhysicalKey.R, RawInputModifiers.Control);
        await sheet.SettleAsync();
        Assert.Equal(("5", "6"), (sheet.Value("B5"), sheet.Value("B6")));

        // Above the first row there is nothing.
        sheet.GoTo("A1");
        sheet.Press(PhysicalKey.D, RawInputModifiers.Control);
        await sheet.SettleAsync();
        Assert.Equal(SheetsStrings.RefusedNothing, sheet.Window.Status.Message);
    }

    [AvaloniaFact]
    public async Task InsertAndDeleteMoveTheCells()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        Assert.Equal(["rows", "columns", "down", "right"], CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Items().Select(item => item.Id));
        Assert.Equal(["rows", "columns", "up", "left"], CommandOf(sheet, SheetsCommandIds.DeleteCells).Picker!.Items().Select(item => item.Id));
        sheet.GoTo("A5:A6");
        await ChooseAsync(sheet, SheetsCommandIds.InsertCells, "rows");
        Assert.Equal((string.Empty, "5", "15"), (sheet.Value("A5"), sheet.Value("A7"), sheet.Value("F1")));
        Assert.True(sheet.Cells.IsFocused);
        await ChooseAsync(sheet, SheetsCommandIds.DeleteCells, "rows");
        Assert.Equal(("5", "6"), (sheet.Value("A5"), sheet.Value("A6")));
        sheet.GoTo("A2");
        await ChooseAsync(sheet, SheetsCommandIds.InsertCells, "down");
        Assert.Equal((string.Empty, "2"), (sheet.Value("A2"), sheet.Value("A3")));
        await ChooseAsync(sheet, SheetsCommandIds.InsertCells, "right");
        await ChooseAsync(sheet, SheetsCommandIds.DeleteCells, "up");
        Assert.Equal("2", sheet.Value("A2"));
        sheet.GoTo("A5");
        await ChooseAsync(sheet, SheetsCommandIds.InsertCells, "right");
        Assert.Equal((string.Empty, "5"), (sheet.Value("A5"), sheet.Value("B5")));
        await ChooseAsync(sheet, SheetsCommandIds.DeleteCells, "left");
        Assert.Equal(("5", string.Empty), (sheet.Value("A5"), sheet.Value("B5")));
        await ChooseAsync(sheet, SheetsCommandIds.InsertCells, "columns");
        Assert.Equal((string.Empty, "5"), (sheet.Value("A5"), sheet.Value("B5")));
        await ChooseAsync(sheet, SheetsCommandIds.DeleteCells, "columns");
        Assert.Equal("5", sheet.Value("A5"));

        // The array would be cut, and the user hears why nothing happened.
        sheet.GoTo("C2");
        await ChooseAsync(sheet, SheetsCommandIds.InsertCells, "down");
        Assert.Equal(SheetsStrings.RefusedPartOfArray, sheet.Window.Status.Message);
        CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Chosen("up");
        CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Chosen("nothing");
        Assert.False(sheet.Tab.Entries.IsUnderWay);
    }

    [AvaloniaFact]
    public async Task RowsAndColumnsHideAndShow()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("A2:A3");
        await RunAsync(sheet, SheetsCommandIds.HideRows);
        Assert.Equal((false, true), (Shows(sheet, RegionKind.RowHeaders, 1), Shows(sheet, RegionKind.RowHeaders, 3)));
        sheet.GoTo("A1:A4");
        await RunAsync(sheet, SheetsCommandIds.ShowRows);
        Assert.True(Shows(sheet, RegionKind.RowHeaders, 1));
        sheet.GoTo("B1:C1");
        await RunAsync(sheet, SheetsCommandIds.HideColumns);
        Assert.False(Shows(sheet, RegionKind.ColumnHeaders, 2));
        sheet.GoTo("A1:D1");
        await RunAsync(sheet, SheetsCommandIds.ShowColumns);
        Assert.True(Shows(sheet, RegionKind.ColumnHeaders, 2));
        Assert.True(sheet.Cells.IsFocused);
    }

    [AvaloniaFact]
    public async Task SeveralRangesAreRefusedWithAReason()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        string[] single =
        [
            SheetsCommandIds.FillDown, SheetsCommandIds.FillRight, SheetsCommandIds.InsertCells, SheetsCommandIds.DeleteCells, SheetsCommandIds.HideRows, SheetsCommandIds.ShowRows,
            SheetsCommandIds.HideColumns, SheetsCommandIds.ShowColumns,
        ];
        sheet.GoTo("A2:A3");
        Assert.All(single, id => Assert.Null(ReasonOf(sheet, id)));
        sheet.Cells.Restore(sheet.Cells.Position.Selection with { Others = [SheetKit.Range("A7:A8")] });
        Pump();
        Assert.All(single, id => Assert.Equal(OneRange, ReasonOf(sheet, id)));
        Assert.All([SheetsCommandIds.EditCell, SheetsCommandIds.ClearContents, SheetsCommandIds.Today, SheetsCommandIds.TimeNow], id => Assert.Null(ReasonOf(sheet, id)));

        // The buttons show it without being asked.
        var button = sheet.Window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Single(b => b.Definition.Id == SheetsCommandIds.FillDown);
        Assert.False(button.IsEnabled);
        sheet.Press(PhysicalKey.D, RawInputModifiers.Control);
        await sheet.SettleAsync();
        Assert.Equal("3", sheet.Value("A3"));
        Assert.False(sheet.Tab.Session.Status.CanUndo);
        sheet.GoTo("A2:A3");
        Assert.True(button.IsEnabled);
    }

    [AvaloniaFact]
    public async Task AnOpenEntryTurnsTheCommandsOff()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        string[] ids = [.. SheetsCommandCatalog.Commands.Select(c => c.Id).Where(EditCommands.ChangesCells)];
        Assert.Equal(16, ids.Length);
        Assert.All(ids, id => Assert.Null(ReasonOf(sheet, id)));
        sheet.GoTo("A2:A3");
        sheet.Press(PhysicalKey.F2);
        Pump();
        Assert.All(ids, id => Assert.Equal(EntryOpen, ReasonOf(sheet, id)));

        // Its box keeps the keys that it has itself.
        sheet.Press(PhysicalKey.Home);
        sheet.Press(PhysicalKey.Delete);
        Assert.Equal((string.Empty, false), (sheet.Entry?.Text, sheet.Tab.Entries.IsUnderWay));
        sheet.Press(PhysicalKey.Escape);
        await WaitAsync(() => ReasonOf(sheet, SheetsCommandIds.FillDown) is null);
    }

    [AvaloniaFact]
    public async Task WhatNeedsAllSheetsIsOffUntilTheyAreRead()
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest, heldSheet: 1);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>").Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>", name: "Other").Build()));
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        await WaitAsync(() => sheet.Cells.Scene is { Sheet.IsComplete: true } && sheet.Cells.IsFocused);
        Pump();
        Assert.Equal((AllSheets, AllSheets), (ReasonOf(sheet, SheetsCommandIds.InsertCells), ReasonOf(sheet, SheetsCommandIds.DeleteCells)));
        Assert.All([SheetsCommandIds.ClearContents, SheetsCommandIds.FillDown, SheetsCommandIds.HideRows], id => Assert.Null(ReasonOf(sheet, id)));

        // The others do not wait for that sheet.
        sheet.GoTo("A1:B2");
        sheet.Press(PhysicalKey.R, RawInputModifiers.Control);
        await WaitAsync(() => !sheet.Tab.Entries.IsUnderWay);
        Assert.Equal("1", sheet.Value("B1"));
        rest.Set();
        await WaitAsync(() => ReasonOf(sheet, SheetsCommandIds.InsertCells) is null);
    }

    [AvaloniaFact]
    public async Task ALongEditSaysWorkingAndLaterEntriesQueue()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        Assert.Null(sheet.Window.Status.Hint);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A5:A6");
        sheet.Press(PhysicalKey.D, RawInputModifiers.Control);
        Assert.Null(sheet.Window.Status.Hint);
        await WaitAsync(() => sheet.Window.Status.Hint == Working);
        Assert.Equal(Working, sheet.Cells.Announcer.Last);

        // No cell gets another place, so the grid can be used, and what is entered is made behind it.
        Assert.Null(ReasonOf(sheet, SheetsCommandIds.InsertCells));
        sheet.GoTo("A9");
        sheet.Type("90");
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal((SheetKit.Range("A10"), null), (sheet.Cells.Position.Selection.Primary, sheet.Window.Status.Message));
        sheet.Press(PhysicalKey.Delete);
        gate.Set();
        await sheet.SettleAsync();
        Pump();
        Assert.Equal((null, "5", "90", string.Empty), (sheet.Window.Status.Hint, sheet.Value("A6"), sheet.Value("A9"), sheet.Value("A10")));
    }

    // What the user sees is not where it will be, so nothing that he aims at a cell is taken any more. The cell that shows 9 holds the 8 afterwards, or the other way round.
    [AvaloniaTheory]
    [InlineData("insert", "8")]
    [InlineData("delete", "10")]
    [InlineData("move", "9")]
    [InlineData("undo", "9")]
    [InlineData("redo", "8")]
    public async Task WhileCellsAreSlowlyMovedNothingChangesCells(string shift, string after)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("A5");
        if (shift is "undo" or "redo")
        {
            await ChooseAsync(sheet, SheetsCommandIds.InsertCells, "rows");
        }

        if (shift == "redo")
        {
            sheet.Press(PhysicalKey.Z, RawInputModifiers.Control);
            await sheet.SettleAsync();
        }

        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        switch (shift)
        {
            case "insert":
                CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Chosen("rows");
                break;
            case "delete":
                CommandOf(sheet, SheetsCommandIds.DeleteCells).Picker!.Chosen("rows");
                break;
            case "move":
                sheet.Tab.Entries.Make(EditCommands.Of(sheet.Tab, new CellDrag(CellDragKind.Move, SheetKit.Range("A20:A21"), SheetKit.Range("H20:H21"))));
                break;
            default:
                sheet.Press(shift == "undo" ? PhysicalKey.Z : PhysicalKey.Y, RawInputModifiers.Control);
                break;
        }

        await WaitAsync(() => sheet.Window.Status.Hint == Working);
        Pump();
        sheet.GoTo("A9");
        var shown = sheet.Value("A9");
        string[] ids = [.. SheetsCommandCatalog.Commands.Select(c => c.Id).Where(EditCommands.ChangesCells)];
        Assert.All(ids, id => Assert.Equal((id, SheetsStrings.ReasonStillWorking), (id, ReasonOf(sheet, id))));
        Assert.All(
            sheet.Window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Where(b => EditCommands.ChangesCells(b.Definition.Id)),
            button => Assert.False(button.IsEnabled));

        // Every key says why, and so does a double click.
        void SaysWhy(Action act)
        {
            sheet.Window.Status.Message = null;
            act();
            Pump();
            Assert.Equal((null, SheetsStrings.ReasonStillWorking), (sheet.Entry, sheet.Window.Status.Message));
        }

        SaysWhy(() => sheet.Press(PhysicalKey.Delete));
        SaysWhy(() => sheet.Press(PhysicalKey.D, RawInputModifiers.Control));
        SaysWhy(() => sheet.Press(PhysicalKey.R, RawInputModifiers.Control));
        SaysWhy(() => sheet.Press(PhysicalKey.F2));
        SaysWhy(() => sheet.Press(PhysicalKey.Backspace));
        SaysWhy(() => sheet.Type("7"));
        SaysWhy(() =>
        {
            sheet.Click("A9");
            sheet.Click("A9", isSecond: true);
        });
        SaysWhy(() => sheet.Window.RunCommand(SheetsCommandIds.HideRows));

        // In the formula bar the content stays as well.
        sheet.Bar.Focus();
        SaysWhy(() => sheet.Type("7"));
        Assert.Equal(shown, sheet.Bar.Text);
        sheet.Cells.Focus();
        gate.Set();
        await sheet.SettleAsync();
        Pump();
        Assert.Equal((after, null, null), (sheet.Value("A9"), sheet.Window.Status.Hint, ReasonOf(sheet, SheetsCommandIds.ClearContents)));
        Assert.True(Shows(sheet, RegionKind.RowHeaders, 8));
        sheet.Press(PhysicalKey.Delete);
        await sheet.SettleAsync();
        Assert.Equal(string.Empty, sheet.Value("A9"));
    }

    // As long as nobody has said that it takes long, the user counts on what he asked for: what he does next is meant for the cells as they will be.
    [AvaloniaFact]
    public async Task RightBehindAnInsertTheNewCellsAreMeant()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A5");
        CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Chosen("rows");
        sheet.GoTo("A9");
        sheet.Type("90");
        sheet.Press(PhysicalKey.Enter);
        sheet.Press(PhysicalKey.Delete);
        Assert.Null(sheet.Window.Status.Hint);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(("7", "90", string.Empty, "10"), (sheet.Value("A8"), sheet.Value("A9"), sheet.Value("A10"), sheet.Value("A11")));
    }

    // The same text as before in a cell that the insert gives another content is an entry all the same.
    [AvaloniaFact]
    public async Task AnEntryBehindAnInsertCountsEvenWithTheOldText()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A5");
        CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Chosen("rows");
        sheet.GoTo("A9");
        sheet.Type("9");
        sheet.Press(PhysicalKey.Enter);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(("9", "9"), (sheet.Value("A9"), sheet.Value("A10")));
    }

    // Its cell would be another one afterwards.
    [AvaloniaFact]
    public async Task NothingIsInsertedBehindARefusedEntry()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("C2");
        sheet.Type("7");
        sheet.Press(PhysicalKey.Enter);
        sheet.GoTo("A1");
        CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Chosen("rows");
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(("1", false), (sheet.Value("A1"), sheet.Tab.Session.Status.CanUndo));
        Assert.Contains("C2", ReasonOf(sheet, SheetsCommandIds.InsertCells), StringComparison.Ordinal);
        Assert.Contains("C2", sheet.Window.Status.Message, StringComparison.Ordinal);
    }

    // Such an insert was never made, so its undo has nothing to take back.
    [AvaloniaFact]
    public async Task UndoOfASkippedInsertTakesBackNothingElse()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E1");
        sheet.Type("keep");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("C2");
        sheet.Type("7");
        sheet.Press(PhysicalKey.Enter);
        sheet.GoTo("A1");
        CommandOf(sheet, SheetsCommandIds.InsertCells).Picker!.Chosen("rows");
        sheet.Press(PhysicalKey.Z, RawInputModifiers.Control);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(("keep", "1", true, false), (sheet.Value("E1"), sheet.Value("A1"), sheet.Tab.Session.Status.CanUndo, sheet.Tab.Session.Status.CanRedo));
    }

    // They are undone in the order in which they were made, also while the worker is behind.
    [AvaloniaFact]
    public async Task CommandsAndEntriesAreUndoneInTheirOrder()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("B1");
        sheet.Type("x");
        sheet.Press(PhysicalKey.Enter);
        sheet.GoTo("A2");
        sheet.Press(PhysicalKey.Delete);
        Assert.Null(ReasonOf(sheet, SheetsCommandIds.Undo));
        sheet.Press(PhysicalKey.Z, RawInputModifiers.Control);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal(("x", "2"), (sheet.Value("B1"), sheet.Value("A2")));
    }

    // A command that is refused must not leave an undo behind that takes back what was before it.
    [AvaloniaFact]
    public async Task UndoOfARefusedCommandTakesBackNothingElse()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("B1");
        sheet.Type("x");
        sheet.Press(PhysicalKey.Enter);
        sheet.GoTo("C2");
        sheet.Press(PhysicalKey.Delete);
        sheet.Press(PhysicalKey.Z, RawInputModifiers.Control);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal("x", sheet.Value("B1"));
    }

    [AvaloniaTheory]
    [InlineData(SheetsCommandIds.ClearContents)]
    [InlineData(SheetsCommandIds.FillRight)]
    [InlineData(SheetsCommandIds.HideRows)]
    public async Task ACommandOnItsWayTurnsOffTheChoicesOfATextFile(string id)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenTextAsync(fixture);
        var bar = (FixBar)sheet.Tab.View.FixBar!;
        Assert.Null(ReasonOf(sheet, SheetsCommandIds.CsvSeparator));
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A1:B2");
        sheet.Window.RunCommand(id);
        Pump();
        Assert.True(sheet.Tab.IsEdited);
        Assert.False(sheet.Tab.IsDirty);
        Assert.Equal(SheetsStrings.ReasonFileEdited, ReasonOf(sheet, SheetsCommandIds.CsvSeparator));
        Assert.False(bar.Separators!.IsEnabled);
        gate.Set();
        await sheet.SettleAsync();
        Assert.True(sheet.Tab.IsDirty);
        Assert.Equal(SheetsStrings.ReasonFileEdited, ReasonOf(sheet, SheetsCommandIds.CsvSeparator));
    }

    // Nobody opened an entry before, so the texts are in no index yet: the edit does not wait for it, and it is made behind it.
    [AvaloniaFact]
    public async Task TheFirstCommandDoesNotWaitForTheIndexOfTexts()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var session = sheet.Tab.Session;
        await WaitAsync(() => session.IsIdle);
        Assert.False(session.HasIndexedTexts);
        var wasIndexed = true;
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A2");
        sheet.Press(PhysicalKey.Delete);
        _ = session.EditAsync(Nth(0), _ =>
        {
            wasIndexed = session.HasIndexedTexts;
            return new EditOutcome(EditRefusal.Nothing, []);
        });
        gate.Set();
        await sheet.SettleAsync();
        await WaitAsync(() => session.IsIdle);
        Assert.Equal((false, true, string.Empty), (wasIndexed, session.HasIndexedTexts, sheet.Value("A2")));
    }

    // ---- what ends an entry first ----

    [AvaloniaTheory]
    [InlineData("open")]
    [InlineData("tab")]
    [InlineData("chip")]
    [InlineData("window")]
    public async Task OpenAndCloseEndTheEntryFirst(string deed)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var (window, asked) = (sheet.Window, 0);
        window.FilePicker = _ =>
        {
            asked++;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };
        void Do()
        {
            switch (deed)
            {
                case "open":
                    window.RunCommand(SheetsCommandIds.Open);
                    break;
                case "tab":
                    window.RunCommand(SheetsCommandIds.CloseTab);
                    break;
                case "chip":
                    window.Bar.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().Single().Focus();
                    Press(window, PhysicalKey.Delete);
                    break;
                default:
                    window.Close();
                    break;
            }

            Pump();
        }

        bool IsDone() => deed switch
        {
            "open" => asked > 0,
            "window" => !window.IsVisible,
            _ => window.Workspace.Tabs.Count == 0,
        };

        // Refused by the parser, and then by the worker.
        sheet.GoTo("B1");
        sheet.Type("=1+");
        Do();
        Assert.Equal((false, "=1+", SheetsStrings.RefusedBadFormula), (IsDone(), sheet.Entry?.Text, window.Status.Message));
        sheet.Press(PhysicalKey.Escape);
        sheet.GoTo("C2");
        sheet.Type("7");
        Do();
        await WaitAsync(() => sheet.Entry is not null);
        Assert.Equal((false, "7", SheetsStrings.RefusedPartOfArray), (IsDone(), sheet.Entry?.Text, window.Status.Message));
        sheet.Press(PhysicalKey.Escape);
        sheet.GoTo("B1");
        sheet.Type("8");
        var session = sheet.Tab.Session;
        Do();
        if (deed != "open")
        {
            await WaitAsync(() => window.Host.IsOpen);
            Click(Named<Button>(Card(window), "PART_DontSave"));
        }

        await WaitAsync(IsDone);
        Assert.Equal(1, session.Status.State);
    }

    // The file of the entry comes to the front, wherever the user is.
    [AvaloniaFact]
    public async Task AWindowThatIsClosedShowsTheRefusedEntryOfAnotherFile()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("B1");
        sheet.Type("=1+");
        await sheet.Window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Pump();
        Assert.NotSame(sheet.Tab, sheet.Window.Workspace.Active);
        sheet.Window.Close();
        await WaitAsync(() => ReferenceEquals(sheet.Window.Workspace.Active, sheet.Tab));
        Pump();
        Assert.Equal((true, false, false, SheetsStrings.RefusedBadFormula), (sheet.Window.IsVisible, sheet.Window.IsClosing, sheet.Window.QuitRequested, sheet.Window.Status.Message));
        await WaitAsync(() => sheet.Box.IsFocused);
    }

    // Start would stand in front of the box.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartGivesWayToARefusedEntry(bool closes)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var asked = 0;
        sheet.Window.FilePicker = _ =>
        {
            asked++;
            return Task.FromResult<IReadOnlyList<string>>([]);
        };
        sheet.GoTo("B1");
        sheet.Type("=1+");
        sheet.Window.ShowStart();
        Pump();
        Assert.True(sheet.Window.IsStartShown);
        if (closes)
        {
            sheet.Window.Close();
        }
        else
        {
            sheet.Window.RunCommand(SheetsCommandIds.Open);
        }

        await WaitAsync(() => !sheet.Window.IsStartShown && sheet.Box.IsFocused);
        Assert.Equal((true, 0, "=1+", SheetsStrings.RefusedBadFormula), (sheet.Window.IsVisible, asked, sheet.Entry?.Text, sheet.Window.Status.Message));
    }

    // ---- the menu bar of macOS ----

    [AvaloniaFact]
    public async Task TheMenuInsertsAndDeletes()
    {
        using var fixture = new WindowFixture(isMac: true);
        var sheet = await OpenAsync(fixture);
        ISheetsMenuWindow menu = sheet.Window;
        sheet.GoTo("A5");
        Assert.Equal((true, false, true), (menu.CanRun(SheetsCommandIds.InsertCells, "rows"), menu.CanRun(SheetsCommandIds.InsertCells, "up"), menu.CanRun(SheetsCommandIds.DeleteCells, "up")));
        menu.RunCommand(SheetsCommandIds.InsertCells, "rows");
        await sheet.SettleAsync();
        Assert.Equal("5", sheet.Value("A6"));

        // In a box these two are about its text.
        sheet.GoTo("A6");
        menu.RunCommand(SheetsCommandIds.EditCell);
        Pump();
        sheet.Press(PhysicalKey.ArrowLeft, RawInputModifiers.Meta);
        Assert.True(menu.CanRun(SheetsCommandIds.ClearContents));
        menu.RunCommand(SheetsCommandIds.ClearContents);
        Pump();
        Assert.Equal(string.Empty, sheet.Entry?.Text);
        sheet.Press(PhysicalKey.Escape);
        menu.RunCommand(SheetsCommandIds.ClearContents);
        await sheet.SettleAsync();
        Assert.Equal(string.Empty, sheet.Value("A6"));
    }
}
