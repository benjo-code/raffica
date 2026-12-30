using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Editing;

/// <summary>Typing into the cells and the formula bar of a window, from the key to the scene that shows it.</summary>
public sealed class TypingTests
{
    // A1:C6 hold numbers, D1 a formula, D2 a text that looks like a number, D3 one with a line break, F1:G2 is a merge. The other sheet has a name that needs quotes.
    private static byte[] Values() => new XlsxBuilder()
        .Sheet(
            string.Concat(Enumerable.Range(1, 6).Select(i => string.Create(CultureInfo.InvariantCulture, $"<row r=\"{i}\"><c r=\"A{i}\"><v>{i}</v></c><c r=\"B{i}\"><v>{10 * i}</v></c><c r=\"C{i}\"><v>{100 * i}</v></c>{More(i)}</row>"))),
            after: "<mergeCells count=\"1\"><mergeCell ref=\"F1:G2\"/></mergeCells>")
        .Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>", name: "My data")
        .Build();

    private static string More(int row) => row switch
    {
        1 => "<c r=\"D1\"><f>SUM(A1:A3)</f><v>6</v></c>",
        2 => "<c r=\"D2\" t=\"inlineStr\"><is><t>0443</t></is></c>",
        3 => "<c r=\"D3\" t=\"inlineStr\"><is><t>one\ntwo</t></is></c>",
        4 => "<c r=\"D4\" t=\"inlineStr\"><is><t>12</t></is></c>",
        _ => string.Empty,
    };

    private static async Task<Sheet> OpenAsync(WindowFixture fixture, byte[]? content = null, string culture = "", bool isWhole = true)
    {
        fixture.BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) =>
            WorkbookSession.OpenAsync(path, isCsv, csv, CultureInfo.GetCultureInfo(culture), new DateOnly(2026, 12, 25), token);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", content ?? Values()));
        var tab = window.Workspace.Active!;
        tab.View.Cells.MacOsKeys = false;
        ((FormulaBar)tab.View.FormulaBar!).ContentBox.MacOsKeys = false;
        await WaitAsync(() => tab.View.Cells.Scene is { } scene && (!isWhole || scene.Sheet.IsComplete));
        Layout(window);
        await WaitAsync(() => tab.View.Cells.IsFocused || window.Host.IsOpen);
        return new Sheet(window, tab);
    }

    // ---- the keys ----

    // Excel: what each key does to an entry of "9" that was typed over B3, or opened with F2, and where the input is then.
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter, RawInputModifiers.None, false, "9", "B4")]
    [InlineData(PhysicalKey.Enter, RawInputModifiers.Shift, false, "9", "B2")]
    [InlineData(PhysicalKey.Tab, RawInputModifiers.None, false, "9", "C3")]
    [InlineData(PhysicalKey.Tab, RawInputModifiers.Shift, false, "9", "A3")]
    [InlineData(PhysicalKey.Enter, RawInputModifiers.Control, false, "9", "B3")]
    [InlineData(PhysicalKey.Escape, RawInputModifiers.None, false, "30", "B3")]
    [InlineData(PhysicalKey.ArrowDown, RawInputModifiers.None, false, "9", "B4")]
    [InlineData(PhysicalKey.ArrowUp, RawInputModifiers.None, false, "9", "B2")]
    [InlineData(PhysicalKey.ArrowLeft, RawInputModifiers.None, false, "9", "A3")]
    [InlineData(PhysicalKey.ArrowRight, RawInputModifiers.None, false, "9", "C3")]
    [InlineData(PhysicalKey.ArrowRight, RawInputModifiers.Control, false, "9", "D3")]
    [InlineData(PhysicalKey.Home, RawInputModifiers.None, false, "9", "A3")]
    [InlineData(PhysicalKey.Enter, RawInputModifiers.None, true, "309", "B4")]
    [InlineData(PhysicalKey.Enter, RawInputModifiers.Shift, true, "309", "B2")]
    [InlineData(PhysicalKey.Tab, RawInputModifiers.None, true, "309", "C3")]
    [InlineData(PhysicalKey.Escape, RawInputModifiers.None, true, "30", "B3")]
    [InlineData(PhysicalKey.ArrowLeft, RawInputModifiers.None, true, null, "B3")]
    [InlineData(PhysicalKey.ArrowUp, RawInputModifiers.None, true, null, "B3")]
    [InlineData(PhysicalKey.Home, RawInputModifiers.None, true, null, "B3")]
    public async Task EveryKeyEndsAnEntryAsInExcel(PhysicalKey key, RawInputModifiers modifiers, bool isEdited, string? expected, string input)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("B3");
        if (isEdited)
        {
            sheet.Press(PhysicalKey.F2);
        }

        sheet.Type("9");
        Assert.Equal((isEdited ? "309" : "9", true), (sheet.Box.Text, sheet.Box.IsFocused));
        sheet.Press(key, modifiers);
        Assert.Equal(SheetKit.Range(input), sheet.Cells.Position.Selection.Primary);
        if (expected is null)
        {
            // The key moved the caret, and the entry goes on.
            Assert.Equal(("309", true), (sheet.Box.Text, sheet.Box.IsFocused));
            Assert.NotNull(sheet.Entry);
            return;
        }

        Assert.Null(sheet.Entry);
        Assert.True(sheet.Cells.IsFocused);
        await sheet.SettleAsync();
        Assert.Equal(expected, sheet.Value("B3"));
    }

    [AvaloniaFact]
    public async Task EnterAfterTabsGoesBackToTheFirstColumn()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("B10");
        foreach (var text in new[] { "1", "2", "3" })
        {
            sheet.Type(text);
            sheet.Press(text == "3" ? PhysicalKey.Enter : PhysicalKey.Tab);
        }

        Assert.Equal(SheetKit.Cell("B11"), sheet.Cells.Position.Selection.Input);

        // Shift+Tab goes back on the way and does not end it.
        sheet.GoTo("B20");
        sheet.Press(PhysicalKey.Tab);
        sheet.Press(PhysicalKey.Tab);
        sheet.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal(SheetKit.Cell("B21"), sheet.Cells.Position.Selection.Input);
        sheet.GoTo("B11");

        // An arrow in between begins a new row of entries.
        sheet.Press(PhysicalKey.Tab);
        sheet.Press(PhysicalKey.ArrowRight);
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal(SheetKit.Cell("D12"), sheet.Cells.Position.Selection.Input);
        await sheet.SettleAsync();
        Assert.Equal(("1", "2", "3"), (sheet.Value("B10"), sheet.Value("C10"), sheet.Value("D10")));
    }

    [AvaloniaFact]
    public async Task ControlEnterFillsTheSelection()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("A8:B9");
        sheet.Type("=A1*2");
        sheet.Press(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.Equal(SheetKit.Range("A8:B9"), sheet.Cells.Position.Selection.Primary);
        await sheet.SettleAsync();
        Assert.Equal(("2", "20", "4", "40"), (sheet.Value("A8"), sheet.Value("B8"), sheet.Value("A9"), sheet.Value("B9")));

        // The same text again is an edit here: the other cells get it.
        sheet.GoTo("A1:A2");
        sheet.Press(PhysicalKey.F2);
        sheet.Press(PhysicalKey.Enter, RawInputModifiers.Control);
        await sheet.SettleAsync();
        Assert.Equal("1", sheet.Value("A2"));
    }

    [AvaloniaFact]
    public async Task AltEnterBreaksTheLine()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("A9");
        sheet.Type("one");
        var height = sheet.Frame.Bounds.Height;
        sheet.Press(PhysicalKey.Enter, RawInputModifiers.Alt);
        sheet.Type("two");
        Assert.True(sheet.Frame.Bounds.Height > height, "the box does not grow");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal("one\ntwo", sheet.Value("A9"));
    }

    // On a German layout AltGr and Q, E or 0 are @, the euro and a brace, and Windows calls AltGr Ctrl and Alt.
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Q, "@")]
    [InlineData(PhysicalKey.E, "\u20AC")]
    [InlineData(PhysicalKey.Digit0, "}")]
    public async Task AltGrTypesIntoTheCell(PhysicalKey key, string text)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("A9");
        const RawInputModifiers AltGr = RawInputModifiers.Control | RawInputModifiers.Alt;
        for (var i = 0; i < 2; i++)
        {
            sheet.Window.KeyPress(key.ToQwertyKey(), AltGr, key, text);
            sheet.Window.KeyTextInput(text);
            sheet.Window.KeyRelease(key.ToQwertyKey(), AltGr, key, text);
            Pump();
        }

        Assert.Equal((text + text, SheetKit.Cell("A9")), (sheet.Box.Text, sheet.Cells.Position.Selection.Input));
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal(text + text, sheet.Value("A9"));
    }

    // ---- the boxes ----

    [AvaloniaFact]
    public async Task TheFormulaBarAndTheCellShowOneText()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("D1");
        sheet.Press(PhysicalKey.F2);
        Layout(sheet.Window);
        Assert.Equal(("=SUM(A1:A3)", "=SUM(A1:A3)", 11), (sheet.Box.Text, sheet.Bar.Text, sheet.Bar.CaretIndex));
        Assert.True(sheet.Box.IsAttachedToVisualTree() && sheet.Box.IsEffectivelyVisible && sheet.Box.Bounds is { Width: > 0, Height: > 0 });
        Assert.Equal("Content of D1", AutomationProperties.GetName(sheet.Box));

        sheet.Press(PhysicalKey.ArrowLeft);
        sheet.Type(",5");
        Assert.Equal(("=SUM(A1:A3,5)", 12), (sheet.Bar.Text, sheet.Bar.CaretIndex));

        // And the other way round.
        sheet.Bar.Focus();
        Pump();
        sheet.Type("0");
        Assert.Equal(("=SUM(A1:A3,50)", "=SUM(A1:A3,50)", 13), (sheet.Bar.Text, sheet.Box.Text, sheet.Box.CaretIndex));
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal((true, SheetKit.Cell("D2")), (sheet.Cells.IsFocused, sheet.Cells.Position.Selection.Input));
        Assert.False(sheet.Box.IsEffectivelyVisible);
        await sheet.SettleAsync();
        Assert.Equal("56", sheet.Value("D1"));
        sheet.GoTo("D1");
        Assert.Equal("=SUM(A1:A3,50)", sheet.Bar.Text);
    }

    [AvaloniaFact]
    public async Task ADoubleClickEditsTheCell()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.Click("D3");
        Assert.Null(sheet.Entry);
        sheet.Click("D3", isSecond: true);
        Assert.Equal((EntryMode.Edit, "one\ntwo", true), (sheet.Entry!.Mode, sheet.Box.Text, sheet.Box.IsFocused));

        // A click on another cell ends it, and that cell is selected.
        sheet.Type("!");
        sheet.Click("A5");
        Assert.Equal((null, SheetKit.Range("A5"), true), (sheet.Entry, sheet.Cells.Position.Selection.Primary, sheet.Cells.IsFocused));
        await sheet.SettleAsync();
        Assert.Equal("one\ntwo!", sheet.Value("D3"));
    }

    // Nothing that is only looked at may become something else.
    [AvaloniaTheory]
    [InlineData("D1", "=SUM(A1:A3)")]
    [InlineData("D2", "0443")]
    [InlineData("D3", "one\ntwo")]
    [InlineData("D4", "'12")]
    [InlineData("A1", "1")]
    [InlineData("E9", "")]
    public async Task AnUnchangedFormulaIsNoEdit(string cell, string shown)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo(cell);
        sheet.Press(PhysicalKey.F2);
        Assert.Equal(shown, sheet.Box.Text ?? string.Empty);
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal((0L, false), (sheet.Tab.Session.Status.State, sheet.Tab.Session.Status.CanUndo));

        // Something added and taken away again is no change either.
        sheet.GoTo(cell);
        sheet.Press(PhysicalKey.F2);
        sheet.Type("x");
        sheet.Press(PhysicalKey.Backspace);
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal(0L, sheet.Tab.Session.Status.State);

        // The worker is not even asked.
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo(cell);
        sheet.Press(PhysicalKey.F2);
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal((null, true), (sheet.Entry, sheet.Tab.Entries.Pending.IsEmpty));
        gate.Set();
        await sheet.SettleAsync();
    }

    // A text that is a number to a reader is still one when it was edited.
    [AvaloniaFact]
    public async Task ATextStaysATextWhenItIsEdited()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("D4");
        sheet.Press(PhysicalKey.F2);
        sheet.Type("3");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal((CellKind.Text, "123"), (sheet.Kind("D4"), sheet.Value("D4")));
    }

    [AvaloniaFact]
    public async Task AMergeIsEditedInItsFirstCell()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("G2");
        sheet.Type("5");
        Layout(sheet.Window);
        Assert.Equal((SheetKit.Cell("F1"), true), (sheet.Entry!.Cell, sheet.Frame.Bounds.Width > 2 * 60));
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal("5", sheet.Value("F1"));
    }

    [AvaloniaFact]
    public async Task TheBoxStandsOnItsCellAndGrowsToTheRightAndDown()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("B3");
        sheet.Type("9");
        Layout(sheet.Window);
        var small = sheet.Frame.Bounds;
        var cell = sheet.PlaceOf("B3");
        Assert.True(small.Contains(cell.Center) && Math.Abs(small.X - cell.X) <= 1 && Math.Abs(small.Y - cell.Y) <= 1 && small.Width - cell.Width <= 1 && small.Height - cell.Height <= 1, $"{small} and {cell}");

        sheet.Type(new string('w', 30));
        Layout(sheet.Window);
        var wide = sheet.Frame.Bounds;
        Assert.True(wide.Width > small.Width && wide.TopLeft == small.TopLeft && wide.Height == small.Height, $"{wide} and {small}");

        sheet.Type(new string('w', 400));
        Layout(sheet.Window);
        var high = sheet.Frame.Bounds;
        Assert.True(high.Height > small.Height && high.Right <= sheet.Cells.Bounds.Width, $"{high}");

        // It goes with its cell.
        sheet.Cells.ScrollBy(0, 40);
        Layout(sheet.Window);
        Assert.Equal(high.Y - 40, sheet.Frame.Bounds.Y);
        Assert.True(sheet.Box.IsFocused);
    }

    // ---- while the worker is busy ----

    [AvaloniaFact]
    public async Task TypingWhileTheWorkerIsHeldShowsEveryEntry()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        using var gate = new ManualResetEventSlim();
        var held = sheet.HoldWorker(gate);
        sheet.GoTo("E1");
        for (var i = 1; i <= 20; i++)
        {
            sheet.Type(string.Create(CultureInfo.InvariantCulture, $"{i + 500}"));
            sheet.Press(PhysicalKey.Enter);
        }

        // The same cell again, and a formula that needs it.
        sheet.GoTo("E1");
        sheet.Type("7");
        sheet.Press(PhysicalKey.Tab);
        sheet.Type("=E1*2");
        sheet.Press(PhysicalKey.Enter);
        Layout(sheet.Window);
        sheet.Window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal((0L, false), (sheet.Tab.Session.Status.State, held.IsCompleted));
        Assert.Equal(("7", "=E1*2"), (sheet.Drawn("E1"), sheet.Drawn("F1")));
        for (var i = 2; i <= 20; i++)
        {
            Assert.Equal((i + 500).ToString(CultureInfo.InvariantCulture), sheet.Drawn($"E{i}"));
        }

        // The formula bar shows them too, and an edit begins with what was typed.
        sheet.GoTo("E5");
        Assert.Equal("505", sheet.Bar.Text);

        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((22L, "7", "14", "520"), (sheet.Tab.Session.Status.State, sheet.Value("E1"), sheet.Value("F1"), sheet.Value("E20")));
        sheet.Window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal(("7", "14"), (sheet.Drawn("E1"), sheet.Drawn("F1")));
        Assert.True(sheet.Tab.Entries.Pending.IsEmpty);
    }

    // An entry must not flash back to the old value: what was typed shows until the scene with it does.
    [AvaloniaFact]
    public async Task NoFrameShowsTheOldValueAgain()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        var shown = new List<string>();
        sheet.GoTo("A1");
        sheet.Type("77");
        sheet.Press(PhysicalKey.Enter);
        for (var i = 0; i < 400 && (!sheet.Tab.Entries.Pending.IsEmpty || shown.Count == 0); i++)
        {
            sheet.Window.CaptureRenderedFrame()?.Dispose();
            shown.Add(sheet.Drawn("A1"));
            await Task.Delay(5, TestContext.Current.CancellationToken);
            Pump();
        }

        sheet.Window.CaptureRenderedFrame()?.Dispose();
        shown.Add(sheet.Drawn("A1"));
        Assert.All(shown, text => Assert.Equal("77", text));
        Assert.Equal("77", sheet.Value("A1"));
    }

    [AvaloniaFact]
    public async Task CommitWaitsForEverythingThatWasEntered()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        Assert.True(await sheet.Window.CommitEntryAsync(EntryEnd.Stay));
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("E1");
        sheet.Type("1");
        sheet.Press(PhysicalKey.Enter);
        sheet.Type("2");
        var commit = sheet.Window.CommitEntryAsync(EntryEnd.Stay);
        Pump();
        Assert.Equal((null, false, SheetKit.Cell("E2")), (sheet.Entry, commit.IsCompleted, sheet.Cells.Position.Selection.Input));
        gate.Set();
        Assert.True(await commit);
        Assert.Equal(("1", "2"), (sheet.Value("E1"), sheet.Value("E2")));

        // One that cannot be read stays, and the caller hears it.
        sheet.Type("=1+");
        Assert.False(await sheet.Window.CommitEntryAsync(EntryEnd.Stay));
        Assert.Equal("=1+", sheet.Entry!.Text);
    }

    // ---- refusals ----

    [AvaloniaFact]
    public async Task ARefusedEntryKeepsItsText()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("B3");
        sheet.Type("=SUM(1;2)");
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal(("=SUM(1;2)", true, SheetKit.Cell("B3")), (sheet.Box.Text, sheet.Box.IsFocused, sheet.Cells.Position.Selection.Input));
        Assert.Equal("This formula cannot be read. Functions have English names, and commas stand between their arguments.", sheet.Window.Status.Message);
        Assert.Equal(6, sheet.Box.CaretIndex);

        // No way out of it but to put it right or to give it up.
        sheet.Click("A5");
        Assert.Equal((true, SheetKit.Cell("B3")), (sheet.Box.IsFocused, sheet.Cells.Position.Selection.Input));
        sheet.Tab.ShowSheet(1);
        Assert.Equal((0, "=SUM(1;2)"), (sheet.Tab.ActiveSheet, sheet.Box.Text));
        sheet.Press(PhysicalKey.F5);
        Assert.True(sheet.Box.IsFocused);
        sheet.Press(PhysicalKey.Escape);
        Assert.Equal((null, null, true), (sheet.Entry, sheet.Window.Status.Message, sheet.Cells.IsFocused));
        await sheet.SettleAsync();
        Assert.Equal(("30", 0L), (sheet.Value("B3"), sheet.Tab.Session.Status.State));
    }

    // A1:A3 are one array formula, so A2 and A3 cannot be changed alone. The app knows that only from the worker.
    private static byte[] ArrayValues() => new XlsxBuilder().Sheet(
        "<row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:A3\">F1:F3</f><v>0</v></c></row><row r=\"2\"><c r=\"A2\"><v>0</v></c></row><row r=\"3\"><c r=\"A3\"><v>0</v></c></row>").Build();

    private const string PartOfArray = "This cell belongs to an array formula or a data table, and a part of it cannot be changed.";

    private static string Waiting(string cell) => $"{cell} was not changed. {PartOfArray} Go to the cell to correct the entry.";

    [AvaloniaFact]
    public async Task WhatTheWorkerRefusesComesBack()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, ArrayValues());
        sheet.GoTo("A2");
        sheet.Type("5");
        sheet.Press(PhysicalKey.Enter);
        await WaitAsync(() => sheet.Entry is not null);
        Assert.Equal(("5", SheetKit.Cell("A2"), SheetKit.Cell("A2"), true), (sheet.Box.Text, sheet.Entry!.Cell, sheet.Cells.Position.Selection.Input, sheet.Box.IsFocused));
        Assert.Equal(PartOfArray, sheet.Window.Status.Message);
        sheet.Press(PhysicalKey.Escape);
        await sheet.SettleAsync();
        Assert.Equal(("0", null), (sheet.Value("A2"), sheet.Window.Status.Message));

        // It was given up, so nothing is left that a save or the end of the file would have to wait for.
        Assert.True(await sheet.Window.CommitEntryAsync(EntryEnd.Stay));
        Assert.Null(sheet.Entry);
    }

    // Whoever goes on typing keeps the keyboard and his place, also when a refusal comes in between.
    [AvaloniaFact]
    public async Task ARefusalTakesNothingFromWhoWentOn()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, ArrayValues());
        using (var gate = new ManualResetEventSlim())
        {
            _ = sheet.HoldWorker(gate);
            sheet.GoTo("A2");
            sheet.Type("5");
            sheet.Press(PhysicalKey.Tab);
            sheet.Type("6");
            gate.Set();
            await WaitAsync(() => sheet.Tab.Entries.Pending.IsEmpty);
        }

        Assert.Equal(("6", SheetKit.Cell("B2"), SheetKit.Cell("B2"), true), (sheet.Box.Text, sheet.Entry!.Cell, sheet.Cells.Position.Selection.Input, sheet.Box.IsFocused));
        Assert.Equal(Waiting("A2"), sheet.Window.Status.Message);
        sheet.Type("1");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal((null, "61", SheetKit.Cell("A3"), true), (sheet.Entry, sheet.Value("B2"), sheet.Cells.Position.Selection.Input, sheet.Cells.IsFocused));

        // It is not forgotten, and what is wrong still stands there.
        Assert.Equal(Waiting("A2"), sheet.Window.Status.Message);
        sheet.Press(PhysicalKey.ArrowRight);
        sheet.Press(PhysicalKey.ArrowUp);
        Assert.Null(sheet.Entry);
        sheet.Press(PhysicalKey.ArrowLeft);
        Assert.Equal(("5", SheetKit.Cell("A2"), true), (sheet.Box.Text, sheet.Entry!.Cell, sheet.Box.IsFocused));
        Assert.Equal(PartOfArray, sheet.Window.Status.Message);
        sheet.Press(PhysicalKey.Escape);
        Assert.Equal((null, null, SheetKit.Cell("A2")), (sheet.Entry, sheet.Window.Status.Message, sheet.Cells.Position.Selection.Input));

        // Once: it was given up.
        sheet.Press(PhysicalKey.ArrowRight);
        sheet.Press(PhysicalKey.ArrowLeft);
        Assert.Null(sheet.Entry);
    }

    [AvaloniaTheory]
    [InlineData("arrow")]
    [InlineData("click")]
    [InlineData("sheet")]
    [InlineData("name box")]
    public async Task ARefusalOpensNothingOverWhatTheUserDid(string deed)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, new XlsxBuilder().Sheet("<row r=\"1\"><c r=\"A1\"><f t=\"array\" ref=\"A1:A3\">F1:F3</f><v>0</v></c></row>").Sheet("<row r=\"1\"><c r=\"A1\"><v>7</v></c></row>", name: "My data").Build());
        await WaitAsync(() => sheet.Tab.Session.Scene(1) is { Sheet.IsComplete: true });
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A2");
        sheet.Type("5");
        sheet.Press(PhysicalKey.Enter);
        switch (deed)
        {
            case "arrow":
                sheet.Press(PhysicalKey.ArrowDown);
                break;
            case "click":
                sheet.Click("C5");
                break;
            case "sheet":
                sheet.Tab.ShowSheet(1);
                break;
            default:
                ((FormulaBar)sheet.Tab.View.FormulaBar!).NameBox.Focus();
                break;
        }

        Pump();
        var before = (sheet.Tab.ActiveSheet, sheet.Cells.Position.Selection, sheet.Cells.IsFocused);
        gate.Set();
        await WaitAsync(() => sheet.Tab.Entries.Pending.IsEmpty);
        Pump();
        Assert.Null(sheet.Entry);
        Assert.Equal(before, (sheet.Tab.ActiveSheet, sheet.Cells.Position.Selection, sheet.Cells.IsFocused));
        Assert.Equal(Waiting(deed == "sheet" ? "Sheet1!A2" : "A2"), sheet.Window.Status.Message);

        // The way back is the same from everywhere.
        sheet.Tab.GoTo(0, SheetKit.Range("A2"));
        sheet.Cells.Focus();
        Pump();
        Assert.Equal(("5", true), (sheet.Box.Text, sheet.Box.IsFocused));
    }

    // Saving and closing ask for it: they must not go on without it, and must not be stopped by nothing.
    [AvaloniaFact]
    public async Task CommitOpensWhatWasRefusedOneAfterTheOther()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, ArrayValues());
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.GoTo("A2");
        foreach (var text in new[] { "5", "6", "7" })
        {
            sheet.Type(text);
            sheet.Press(PhysicalKey.Enter);
        }

        // Another entry for the same cell takes the place of the one before.
        sheet.GoTo("A2");
        sheet.Type("8");
        sheet.Press(PhysicalKey.Enter);
        sheet.GoTo("D9");
        var commit = sheet.Window.CommitEntryAsync(EntryEnd.Stay);
        gate.Set();
        Assert.False(await commit);
        Assert.Equal(("6", SheetKit.Cell("A3"), true, PartOfArray), (sheet.Box.Text, sheet.Entry!.Cell, sheet.Box.IsFocused, sheet.Window.Status.Message));
        sheet.Press(PhysicalKey.Escape);
        Assert.Equal((null, Waiting("A2")), (sheet.Entry, sheet.Window.Status.Message));
        Assert.False(await sheet.Window.CommitEntryAsync(EntryEnd.Stay));
        Assert.Equal(("8", SheetKit.Cell("A2")), (sheet.Box.Text, sheet.Entry!.Cell));
        sheet.Press(PhysicalKey.Escape);
        Assert.True(await sheet.Window.CommitEntryAsync(EntryEnd.Stay));
        Assert.Equal((null, null, "7"), (sheet.Entry, sheet.Window.Status.Message, sheet.Value("A4")));
    }

    [AvaloniaFact]
    public async Task AnEntryOnADamagedSheetComesBack()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, SampleFiles.BrokenBehind(300, -5), isWhole: false);
        await WaitAsync(() => sheet.Window.Host.IsOpen);
        sheet.Window.Host.Close();
        Layout(sheet.Window);
        await WaitAsync(() => sheet.Cells.IsFocused);
        sheet.GoTo("A2");
        sheet.Type("99");
        sheet.Press(PhysicalKey.Enter);
        await WaitAsync(() => sheet.Entry is not null);
        Layout(sheet.Window);
        Assert.Equal(("99", EntryMode.Edit, true, SheetKit.Cell("A2")), (sheet.Box.Text, sheet.Entry!.Mode, sheet.Box.IsFocused, sheet.Cells.Position.Selection.Input));
        Assert.Equal("The sheet could not be read to its end, so it cannot be changed.", sheet.Window.Status.Message);
        Assert.Equal("2", sheet.Value("A2"));

        // The reason is there again with its file.
        await sheet.Window.OpenFilesAsync([fixture.NewFile("b.xlsx")]);
        Pump();
        Assert.Null(sheet.Window.Status.Message);
        sheet.Window.Workspace.Select(sheet.Tab);
        await WaitAsync(() => sheet.Box.IsFocused);
        Assert.Equal("The sheet could not be read to its end, so it cannot be changed.", sheet.Window.Status.Message);

        // The other sheet can be changed.
        sheet.Press(PhysicalKey.Escape);
        sheet.Tab.ShowSheet(1);
        await WaitAsync(() => sheet.Cells.Scene is { Sheet.IsComplete: true });
        sheet.GoTo("A2");
        sheet.Type("99");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal("99", sheet.Value("A2"));
    }

    // ---- formulas ----

    [AvaloniaFact]
    public async Task F4CyclesTheReferenceAtTheCaret()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E1");
        sheet.Type("=A1");
        foreach (var expected in new[] { "=$A$1", "=A$1", "=$A1", "=A1" })
        {
            sheet.Press(PhysicalKey.F4);
            Assert.Equal((expected, expected, expected.Length), (sheet.Box.Text, sheet.Bar.Text, sheet.Box.CaretIndex));
        }
    }

    [AvaloniaFact]
    public async Task AClickPutsAReferenceWhereOneIsWanted()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E5");
        foreach (var (typed, cell, expected) in new[] { ("=", "A1", "=A1"), ("+", "B2", "=A1+B2"), ("*SUM(", "C3", "=A1+B2*SUM(C3"), (",", "A4", "=A1+B2*SUM(C3,A4") })
        {
            sheet.Type(typed);
            sheet.Click(cell);
            Assert.Equal((expected, expected, true, SheetKit.Range(cell)), (sheet.Box.Text, sheet.Bar.Text, sheet.Box.IsFocused, sheet.Cells.Chosen));
            Assert.Equal((EntryMode.Point, SheetKit.Cell("E5")), (sheet.Entry!.Mode, sheet.Cells.Position.Selection.Input));
        }

        // Another click takes the place of the last one, and a drag chooses a range.
        sheet.Click("B4");
        Assert.Equal("=A1+B2*SUM(C3,B4", sheet.Box.Text);
        sheet.Drag("A1", "B2");
        Assert.Equal(("=A1+B2*SUM(C3,A1:B2", SheetKit.Range("A1:B2")), (sheet.Box.Text, sheet.Cells.Chosen));

        // So do the arrows, from there on.
        sheet.Type(",");
        sheet.Press(PhysicalKey.ArrowLeft);
        sheet.Press(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
        Assert.Equal("=A1+B2*SUM(C3,A1:B2,D4:D5", sheet.Box.Text);

        // Behind a complete operand a click ends the entry.
        sheet.Type(")");
        sheet.Click("A6");
        Assert.Equal((null, SheetKit.Cell("A6")), (sheet.Entry, sheet.Cells.Position.Selection.Input));
        await sheet.SettleAsync();
        Assert.Equal("6661", sheet.Value("E5"));
        Assert.Null(sheet.Cells.Chosen);
    }

    [AvaloniaFact]
    public async Task AReferenceIsChosenOnAnotherSheet()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E5");
        sheet.Type("=");
        sheet.Tab.ShowSheet(1);
        await WaitAsync(() => sheet.Cells.Scene is not null);
        Layout(sheet.Window);

        // Its cell is not here, so the formula goes on in the bar.
        Assert.Equal((1, true, false), (sheet.Tab.ActiveSheet, sheet.Bar.IsFocused, sheet.Box.IsEffectivelyVisible));
        sheet.Click("A1");
        Assert.Equal(("='My data'!A1", true), (sheet.Bar.Text, sheet.Bar.IsFocused));
        sheet.Type("*3");
        sheet.Press(PhysicalKey.Enter);
        Assert.Equal((0, SheetKit.Cell("E6"), true), (sheet.Tab.ActiveSheet, sheet.Cells.Position.Selection.Input, sheet.Cells.IsFocused));
        await sheet.SettleAsync();
        Assert.Equal("21", sheet.Value("E5"));

        // Given up there it ends here too.
        sheet.Type("=");
        sheet.Tab.ShowSheet(1);
        Pump();
        sheet.Press(PhysicalKey.Escape);
        Assert.Equal((0, null, SheetKit.Cell("E6"), true), (sheet.Tab.ActiveSheet, sheet.Entry, sheet.Cells.Position.Selection.Input, sheet.Cells.IsFocused));

        // And back again without a choice the box has the keyboard.
        sheet.Type("=1+");
        sheet.Tab.ShowSheet(1);
        Pump();
        sheet.Tab.ShowSheet(0);
        Pump();
        Assert.Equal((true, "=1+"), (sheet.Box.IsFocused, sheet.Box.Text));
    }

    [AvaloniaFact]
    public async Task AGermanNumberIsANumberAndAFormulaKeepsItsCommas()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, culture: "de-DE");
        sheet.GoTo("E1");
        sheet.Type("1,5");
        sheet.Press(PhysicalKey.Enter);
        sheet.Type("=SUM(1,2)");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal((CellValue.Num(1.5), CellValue.Num(3)), (sheet.Cell("E1"), sheet.Cell("E2")));
        sheet.GoTo("E1");
        Assert.Equal("1,5", sheet.Bar.Text);
        sheet.GoTo("E2");
        Assert.Equal("=SUM(1,2)", sheet.Bar.Text);
    }

    [AvaloniaFact]
    public async Task AnUnknownFunctionIsNamed()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E1");
        sheet.Type("=SUBTOTL(9,A1)");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal("This function is not in Sheets yet.", sheet.Window.Status.Message);
        sheet.Window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal("#NAME?", sheet.Drawn("E1"));
        Assert.StartsWith("E1, #NAME?, formula.", sheet.Cells.Announcer.Last, StringComparison.Ordinal);
        sheet.GoTo("E1");
        Assert.Equal("=SUBTOTL(9,A1)", sheet.Bar.Text);
    }

    // ---- afterwards ----

    [AvaloniaTheory]
    [InlineData("0443", "Convert to number")]
    [InlineData("1-2", null)]
    public async Task ATextThatLooksLikeANumberSaysSo(string typed, string? action)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E1");
        sheet.Type(typed);
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Layout(sheet.Window);
        var note = Assert.IsType<Border>(sheet.Cells.Note);
        Assert.True(note.IsAttachedToVisualTree() && note.Bounds is { Width: > 0, Height: > 0 } && new Rect(sheet.Cells.Bounds.Size).Contains(note.Bounds));
        Assert.Contains(note.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Kept as text");
        Assert.Contains("Kept as text", sheet.Cells.Announcer.Last, StringComparison.Ordinal);
        Assert.Equal(typed, sheet.Value("E1"));
        var button = note.GetVisualDescendants().OfType<Button>().SingleOrDefault();
        Assert.Equal(action, button is null ? null : AutomationProperties.GetName(button));
        if (button is not null)
        {
            Click(button);
            await sheet.SettleAsync();
            Assert.Equal((CellValue.Num(443), null, true), (sheet.Cell("E1"), sheet.Cells.Note, sheet.Cells.IsFocused));
            return;
        }

        // It goes with the next key.
        sheet.Press(PhysicalKey.ArrowDown);
        Assert.Null(sheet.Cells.Note);
    }

    [AvaloniaFact]
    public async Task TheNewValueIsSaidOnce()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E1");
        var count = sheet.Cells.Announcer.Count;
        sheet.Type("=A1+1");
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal((count + 1, "E1, 2, formula. E2, empty"), (sheet.Cells.Announcer.Count, sheet.Cells.Announcer.Last));

        // Of several that were typed quickly the last one.
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        foreach (var text in new[] { "5", "6", "7" })
        {
            sheet.Type(text);
            sheet.Press(PhysicalKey.Enter);
        }

        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((count + 2, "E4, 7. E5, empty"), (sheet.Cells.Announcer.Count, sheet.Cells.Announcer.Last));
    }

    // Assistive technology sets the text of the bar without a key.
    [AvaloniaFact]
    public async Task ATextSetInTheBarIsAnEntry()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture);
        sheet.GoTo("E1");
        sheet.Bar.Text = "42";
        Pump();
        Assert.Equal(("42", true), (sheet.Entry?.Text, sheet.Bar.IsFocused));
        sheet.Press(PhysicalKey.Enter);
        await sheet.SettleAsync();
        Assert.Equal("42", sheet.Value("E1"));
    }

    private const string TypedIn = "This can only be chosen before anything is entered into the cells.";

    private static readonly string[] s_choices = [SheetsCommandIds.CsvSeparator, SheetsCommandIds.CsvDecimalMark, SheetsCommandIds.CsvColumnType];

    private static async Task<Sheet> OpenTextAsync(WindowFixture fixture)
    {
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv"));
        var sheet = new Sheet(window, window.Workspace.Active!);
        await WaitAsync(() => sheet.Cells.Scene is { Sheet.IsComplete: true } && sheet.Cells.IsFocused && sheet.Tab.Session.IsIdle && !sheet.Tab.IsReading);
        await WaitAsync(() => sheet.Tab.View.FixBar is FixBar { Separators: not null });
        return sheet;
    }

    // Reading the file again would forget what was typed.
    [AvaloniaFact]
    public async Task AnEntryTurnsOffTheChoicesOfATextFile()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenTextAsync(fixture);
        var bar = (FixBar)sheet.Tab.View.FixBar!;
        sheet.Window.Ribbon.ActiveTab = sheet.Window.Ribbon.Definition!.Tabs.Single(t => t.Letter == SheetsCommandCatalog.DataLetter);
        Layout(sheet.Window);
        AssertAre(null);
        sheet.Type("x");
        AssertAre(TypedIn);
        sheet.Press(PhysicalKey.Escape);
        AssertAre(null);

        // On its way, made, and taken back too, as it can be made again.
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.Type("x");
        sheet.Press(PhysicalKey.Enter);
        AssertAre(TypedIn);
        gate.Set();
        await sheet.SettleAsync();
        AssertAre(TypedIn);
        await sheet.Tab.Session.EditAsync(0, editor => editor.Undo());
        await sheet.SettleAsync();
        AssertAre(TypedIn);

        // Whoever asks all the same, a menu that was open or an older choice, gets nothing but the reason.
        var session = sheet.Tab.Session;
        await sheet.Tab.ChooseAsync(SheetsCommandIds.CsvSeparator, ",");
        await sheet.Tab.ReopenCsvAsync(session.Csv!.Options with { Separator = ',' });
        Assert.Same(session, sheet.Tab.Session);
        Assert.Equal(TypedIn, sheet.Window.Status.Message);

        void AssertAre(string? reason)
        {
            foreach (var (id, box) in s_choices.Zip([bar.Separators!, bar.DecimalMarks!, bar.Types!]))
            {
                Assert.Equal((id, reason, reason is null), (id, sheet.Tab.Choices!.ReasonOf(id), box.IsEnabled));
                var picker = sheet.Window.Ribbon.Band.GetVisualDescendants().OfType<RibbonPicker>().Single(each => each.Command.Id == id);
                Assert.Equal((id, reason, reason is null), (id, picker.Command.CurrentDisabledReason, picker.IsEffectivelyEnabled));
            }

            // The bar itself can be hidden and shown whatever was typed.
            Assert.Null(sheet.Tab.Choices!.ReasonOf(SheetsCommandIds.CsvBar));
        }
    }

    // The choice came first and the file is being read again when somebody begins to type.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATextFileIsNotReadAgainOverAnEntry(bool isEnded)
    {
        using var fixture = new WindowFixture();
        using var gate = new ManualResetEventSlim(initialState: true);
        fixture.BeforeShow += window =>
        {
            var opener = window.Flow.Opener;
            window.Flow.Opener = (path, isCsv, csv, token) =>
            {
                gate.Wait(TimeSpan.FromSeconds(60), CancellationToken.None);
                return opener(path, isCsv, csv, token);
            };
        };
        var sheet = await OpenTextAsync(fixture);
        var session = sheet.Tab.Session;
        gate.Reset();
        var choosing = sheet.Tab.ChooseAsync(SheetsCommandIds.CsvSeparator, ",");
        sheet.Window.KeyTextInput("x");
        if (isEnded)
        {
            sheet.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        }

        gate.Set();
        await choosing;
        Pump();
        Assert.Same(session, sheet.Tab.Session);
        Assert.Equal((TypedIn, ";", isEnded), (sheet.Window.Status.Message, sheet.Tab.Choices!.SelectedOf(SheetsCommandIds.CsvSeparator), sheet.Entry is null));
        if (!isEnded)
        {
            Assert.Equal(("x", true), (sheet.Box.Text, sheet.Box.IsFocused));
            sheet.Press(PhysicalKey.Enter);
        }

        await sheet.SettleAsync();
        Assert.Equal("x", sheet.Value("A1"));
    }

    /// <summary>The page of a file, and what a user does there.</summary>
    private sealed class Sheet(SheetsWindow window, SheetsTab tab)
    {
        public SheetsWindow Window { get; } = window;

        public SheetsTab Tab { get; } = tab;

        public GridView Cells => Tab.View.Cells;

        public EntryTextBox Box => Cells.EntryBox!;

        public Border Frame => (Border)Box.GetVisualParent()!;

        public EntryTextBox Bar => ((FormulaBar)Tab.View.FormulaBar!).ContentBox;

        public CellEdit? Entry => Tab.EntriesIfMade?.Edit;

        public void GoTo(string range)
        {
            Cells.GoTo(SheetKit.Range(range));
            Pump();
        }

        public void Type(string text)
        {
            foreach (var c in text)
            {
                Window.KeyTextInput(c.ToString());
                Pump();
            }
        }

        public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None) => WindowFixture.Press(Window, key, modifiers);

        /// <summary>Where a cell stands in the view of the cells.</summary>
        public Rect PlaceOf(string cell)
        {
            Layout(Window);
            Window.CaptureRenderedFrame()?.Dispose();
            var bounds = BoxOf(cell).Bounds;
            return new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        }

        public string Drawn(string cell) => BoxOf(cell).Text;

        public void Click(string cell, bool isSecond = false)
        {
            var at = PointIn(cell);
            if (!isSecond)
            {
                // Two clicks soon after each other are a double click also when nobody meant it: those of a test come from elsewhere in between.
                Window.MouseMove(new Point(1, 1));
            }

            Window.MouseDown(at, MouseButton.Left);
            Window.MouseUp(at, MouseButton.Left);
            Pump();
        }

        public void Drag(string from, string to)
        {
            Window.MouseDown(PointIn(from), MouseButton.Left);
            Window.MouseMove(PointIn(to), RawInputModifiers.LeftMouseButton);
            Pump();
            Window.MouseUp(PointIn(to), MouseButton.Left);
            Pump();
        }

        /// <summary>The worker does nothing until the gate is open.</summary>
        public Task<EditReply> HoldWorker(ManualResetEventSlim gate) => Tab.Session.EditAsync(0, _ =>
        {
            gate.Wait(TimeSpan.FromSeconds(60));
            return new EditOutcome(EditRefusal.Nothing, []);
        });

        /// <summary>Ends when everything that was entered is in the workbook and shown.</summary>
        public async Task SettleAsync()
        {
            await WaitAsync(() => Tab.EntriesIfMade?.Pending.IsEmpty != false && Tab.Session.IsIdle);
            Layout(Window);
            Assert.Equal(0, Tab.Session.Faults);
        }

        public CellValue Cell(string cell) => Cells.Scene!.Sheet.Cells.Get(SheetKit.Cell(cell).Row, SheetKit.Cell(cell).Col);

        public CellKind Kind(string cell) => Cell(cell).Kind;

        public string Value(string cell) => Cell(cell) is { Kind: CellKind.Text } text ? text.Text! : Cell(cell).Kind == CellKind.Empty ? string.Empty : Cell(cell).Number.ToString(CultureInfo.InvariantCulture);

        private Raffica.Sheets.Grid.CellBox BoxOf(string cell)
        {
            var frame = Cells.LastFrame!;
            var body = frame.Regions.Where(region => region.Kind == Raffica.Sheets.Grid.RegionKind.Body).SelectMany(region => region.Cells);
            return body.Single(box => box.Cell == SheetKit.Cell(cell));
        }

        private Point PointIn(string cell)
        {
            var place = Headers(cell);
            return Cells.TranslatePoint(place, Window)!.Value;
        }

        // An empty cell has no box, so its place is that of its headers.
        private Point Headers(string cell)
        {
            Layout(Window);
            Window.CaptureRenderedFrame()?.Dispose();
            var (at, regions) = (SheetKit.Cell(cell), Cells.LastFrame!.Regions);
            var column = regions.Where(region => region.Kind == Raffica.Sheets.Grid.RegionKind.ColumnHeaders).SelectMany(region => region.Cells).Single(box => box.Cell.Col == at.Col);
            var row = regions.Where(region => region.Kind == Raffica.Sheets.Grid.RegionKind.RowHeaders).SelectMany(region => region.Cells).Single(box => box.Cell.Row == at.Row);
            return new Point(column.Bounds.MidX, row.Bounds.MidY);
        }
    }
}
