using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Model;
using Raffica.Sheets.Platform.MacOS;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Commands;

/// <summary>The commands that add, rename, delete and move the sheet on screen: what they do, and why they are off.</summary>
public sealed class SheetTabCommandTests
{
    private const string OneRow = "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>";
    private const string RevisionsType = "application/vnd.openxmlformats-officedocument.spreadsheetml.revisionHeaders+xml";

    private static readonly string[] s_ids =
        [SheetsCommandIds.AddSheet, SheetsCommandIds.RenameSheet, SheetsCommandIds.DeleteSheet, SheetsCommandIds.MoveSheetLeft, SheetsCommandIds.MoveSheetRight];

    /// <summary>A workbook with these sheets; one in round brackets is hidden.</summary>
    private static XlsxBuilder Sheets(string names) => names.Split(' ').Aggregate(
        new XlsxBuilder(),
        (builder, name) => builder.Sheet(OneRow, name: name.Trim('(', ')'), state: name.StartsWith('(') ? "hidden" : null));

    private static async Task<EditedSheet> OpenAsync(WindowFixture fixture, byte[] content, string shown)
    {
        var sheet = await EditedSheet.OpenAsync(fixture, content);
        await WaitAsync(() => !sheet.Tab.IsReading && sheet.Tab.Session.IsIdle);
        Show(sheet, shown);
        return sheet;
    }

    private static void Show(EditedSheet sheet, string name)
    {
        sheet.Tab.ShowSheet(sheet.Tab.Outline.Sheets.Single(each => each.Name == name).Id);
        Layout(sheet.Window);
    }

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    /// <summary>Why each of the five commands is off, null for one that is on.</summary>
    private static List<string?> Reasons(SheetsWindow window)
    {
        List<CommandDefinition> commands = [.. s_ids.Select(id => CommandOf(window, id))];
        Assert.All(commands, each => Assert.Equal(each.IsEnabled, each.DisabledReason?.Invoke() is null));
        return [.. commands.Select(each => each.DisabledReason?.Invoke())];
    }

    private static string Names(EditedSheet sheet) => string.Join(' ', sheet.Tab.Outline.Sheets.Select(each => each.Id == sheet.Tab.ActiveSheet ? $"[{each.Name}]" : each.Name));

    private static async Task RunAsync(EditedSheet sheet, string id)
    {
        sheet.Window.RunCommand(id);
        await sheet.SettleAsync();
    }

    // The list keeps the selected tab where it is, also far outside.
    private static bool IsInView(SheetTabStrip strip, int index)
    {
        var (tab, scroll) = (strip.List.ContainerFromIndex(index)!, strip.List.Scroll!);
        return tab.IsVisible && tab.Bounds.X > scroll.Offset.X - 0.5 && tab.Bounds.Right < scroll.Offset.X + scroll.Viewport.Width + 0.5;
    }

    [AvaloniaFact]
    public async Task TheCommandsActOnTheSheetOnScreen()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets("One (Secret) Two Three").Build(), "Two");
        (string Id, string After)[] steps =
        [
            (SheetsCommandIds.AddSheet, "One Secret [Sheet1] Two Three"),
            (SheetsCommandIds.MoveSheetRight, "One Secret Two [Sheet1] Three"),
            (SheetsCommandIds.MoveSheetRight, "One Secret Two Three [Sheet1]"),
            (SheetsCommandIds.MoveSheetLeft, "One Secret Two [Sheet1] Three"),
            (SheetsCommandIds.DeleteSheet, "One Secret Two [Three]"),
        ];
        foreach (var (id, after) in steps)
        {
            await RunAsync(sheet, id);
            Assert.Equal((after, true), (Names(sheet), sheet.Cells.IsFocused));
        }

        // Without a question, because it can be undone.
        Assert.False(sheet.Window.Host.IsOpen);
        sheet.Press(PhysicalKey.Z, sheet.Command);
        await sheet.SettleAsync();
        Assert.Equal("One Secret Two [Sheet1] Three", Names(sheet));
    }

    // The last one of the cells stays, also beside a chart sheet; a chart sheet goes as long as anything else is there.
    [AvaloniaTheory]
    [InlineData("One Two Three", "One", null, "first", null)]
    [InlineData("One Two Three", "Two", null, null, null)]
    [InlineData("One Two Three", "Three", null, null, "last")]
    [InlineData("(Secret) One Two (More)", "One", null, "first", null)]
    [InlineData("(Secret) One Two (More)", "Two", null, null, "last")]
    [InlineData("(Secret) One (More)", "One", "only", "first", "last")]
    public async Task TheReasonsSayWhatTheSheetsDoNotAllow(string names, string shown, string? delete, string? left, string? right)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets(names).Build(), shown);
        Assert.Equal([null, null, ReasonOf(delete), ReasonOf(left), ReasonOf(right)], Reasons(sheet.Window));
    }

    [AvaloniaFact]
    public async Task AChartSheetGoesAndTheOnlySheetOfCellsStays()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, SampleFiles.WithChartSheet("visible"), "a");
        Assert.Equal([null, null, ReasonOf("only"), ReasonOf("first"), null], Reasons(sheet.Window));
        Show(sheet, "b");
        Assert.Equal([null, null, null, null, ReasonOf("last")], Reasons(sheet.Window));
        await RunAsync(sheet, SheetsCommandIds.DeleteSheet);
        Assert.Equal("[a]", Names(sheet));
        Assert.Equal([null, null, ReasonOf("only"), ReasonOf("first"), ReasonOf("last")], Reasons(sheet.Window));
    }

    [AvaloniaFact]
    public async Task AWorkbookWithoutASheetToShowGetsOne()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", Sheets("(One) (Two)").Build()));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => !tab.IsReading && tab.Session.IsIdle);
        Assert.Equal(SheetId.None, tab.ActiveSheet);
        var none = SheetsStrings.NoSheetOfCells;
        Assert.Equal([null, none, none, none, none], Reasons(window));
        window.RunCommand(SheetsCommandIds.AddSheet);
        await WaitAsync(() => tab.ActiveSheet != SheetId.None && tab.View.Cells.Scene is not null);
        Assert.Equal(["One", "Two", "Sheet1"], tab.Outline.Sheets.Select(each => each.Name));
    }

    [AvaloniaTheory]
    [InlineData("<workbookProtection lockStructure=\"1\"/>", false)]
    [InlineData("", true)]
    public async Task AWorkbookThatKeepsItsSheetsSaysSo(string protection, bool isShared)
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest, heldSheet: 1);
        var content = Sheets("One Two Three").Workbook(before: protection);
        if (isShared)
        {
            content.Part("xl/revisions/revisionHeaders.xml", "<headers/>", RevisionsType, "xl/workbook.xml", XlsxBuilder.Rel + "/revisionHeaders");
        }

        // At once: it does not pass when everything is read.
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", content.Build()));
        var reason = isShared ? SheetsStrings.RefusedSharedWorkbook : SheetsStrings.RefusedStructureProtected;
        Assert.True(window.Workspace.Active!.IsReading);
        Assert.All(Reasons(window), each => Assert.Equal(reason, each));
        rest.Set();
        await WaitAsync(() => !window.Workspace.Active!.IsReading);
        Assert.All(Reasons(window), each => Assert.Equal(reason, each));
    }

    // A key has no button whose tooltip could say it.
    [AvaloniaFact]
    public async Task ShiftF11SaysWhyThereIsNoNewSheet()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets("One Two").Workbook(before: "<workbookProtection lockStructure=\"1\"/>").Build(), "Two");
        sheet.Press(PhysicalKey.F11, RawInputModifiers.Shift);
        await sheet.SettleAsync();
        Assert.Equal(("One [Two]", SheetsStrings.RefusedStructureProtected), (Names(sheet), sheet.Window.Status.Message));
    }

    // The first cells of the sheet take away what was said before they came. It is said again then, once, and only what still holds.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReasonIsSaidAgainOnceWhenTheCellsCome(bool isLocked)
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest, heldSheet: 1);
        var content = Sheets("One Two").Workbook(before: isLocked ? "<workbookProtection lockStructure=\"1\"/>" : string.Empty).Build();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", content));
        var tab = window.Workspace.Active!;
        tab.ShowSheet(tab.Outline.Sheets[1].Id);
        Layout(window);
        Assert.Null(tab.View.Cells.Scene);
        var reason = isLocked ? SheetsStrings.RefusedStructureProtected : "All sheets have to be read first.";
        var said = new List<string?>();
        tab.Noted += said.Add;
        for (var i = 0; i < 3; i++)
        {
            Press(window, PhysicalKey.F11, RawInputModifiers.Shift);
        }

        Assert.Equal([reason, reason, reason], said);
        said.Clear();
        rest.Set();
        await WaitAsync(() => tab.View.Cells.Scene is not null && !tab.IsReading && tab.Session.IsIdle);
        Assert.Equal(isLocked ? [reason] : [], said);
        Assert.Equal(isLocked ? reason : null, window.Status.Message);
        tab.View.Cells.GoTo(SheetKit.Range("B2"));
        Assert.Equal(isLocked ? 1 : 0, said.Count);
    }

    [AvaloniaFact]
    public async Task WindowsThatAreProtectedLeaveTheSheetsAlone()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets("One Two Three").Workbook(before: "<workbookProtection lockWindows=\"1\"/>").Build(), "Two");
        Assert.All(Reasons(sheet.Window), Assert.Null);
    }

    [AvaloniaFact]
    public async Task TheSheetsAreReadBeforeTheyChange()
    {
        using var fixture = new WindowFixture();
        using var rest = new ManualResetEventSlim();
        fixture.HoldBack(rest, heldSheet: 1);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", Sheets("One Two").Build()));
        Assert.All(Reasons(window), each => Assert.Equal("All sheets have to be read first.", each));
        Press(window, PhysicalKey.F11, RawInputModifiers.Shift);
        Assert.Equal("All sheets have to be read first.", window.Status.Message);
        rest.Set();
        await WaitAsync(() => !window.Workspace.Active!.IsReading && window.Workspace.Active!.Session.IsIdle);
        Assert.Equal(["One", "Two"], window.Workspace.Active!.Outline.Sheets.Select(each => each.Name));
        Assert.Equal([null, null, null, ReasonOf("first"), null], Reasons(window));
    }

    [AvaloniaFact]
    public async Task ASlowChangeTurnsThemOffAndTheKeySaysSo()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets("One Two Three").Build(), "Two");
        var asked = 0;
        sheet.Window.CommandStatesMeasured = _ => asked++;
        using var gate = new ManualResetEventSlim();
        _ = sheet.HoldWorker(gate);
        sheet.Window.RunCommand(SheetsCommandIds.MoveSheetLeft);
        await WaitAsync(() => sheet.Window.Status.Hint == SheetsStrings.StatusWorking);
        Pump();
        Assert.True(asked > 0);
        Assert.All(Reasons(sheet.Window), each => Assert.Equal(SheetsStrings.ReasonStillWorking, each));
        sheet.Press(PhysicalKey.F11, RawInputModifiers.Shift);
        Assert.Equal(SheetsStrings.ReasonStillWorking, sheet.Window.Status.Message);
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal("[Two] One Three", Names(sheet));
        Assert.Equal([null, null, null, ReasonOf("first"), null], Reasons(sheet.Window));
    }

    // The buttons are asked again when it is over.
    [AvaloniaFact]
    public async Task TheButtonsFollowTheSheets()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets("One Two").Build(), "One");
        sheet.Window.Width = 1280;
        Layout(sheet.Window);
        Assert.Equal((true, false, true), States());
        await RunAsync(sheet, SheetsCommandIds.MoveSheetRight);
        Assert.Equal((true, true, false), States());
        await RunAsync(sheet, SheetsCommandIds.DeleteSheet);
        Assert.Equal((false, false, false), States());

        (bool Delete, bool Left, bool Right) States() => (IsOn(SheetsCommandIds.DeleteSheet), IsOn(SheetsCommandIds.MoveSheetLeft), IsOn(SheetsCommandIds.MoveSheetRight));

        bool IsOn(string id) => sheet.Window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Single(b => b.Definition.Id == id).IsEffectivelyEnabled;
    }

    // An entry that is open goes before the new sheet, wherever the keyboard is.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShiftF11EndsTheEntryAndAddsASheet(bool isInBar)
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets("One Two").Build(), "Two");
        sheet.GoTo("B2");
        if (isInBar)
        {
            sheet.Tab.Entries.Begin("4", inBar: true);
            Layout(sheet.Window);
        }
        else
        {
            sheet.Type("4");
        }

        Assert.Equal("4", sheet.Entry?.Text);
        sheet.Press(PhysicalKey.F11, RawInputModifiers.Shift);
        await sheet.SettleAsync();
        Assert.Equal(("One [Sheet1] Two", true), (Names(sheet), sheet.Cells.IsFocused));
        Show(sheet, "Two");
        Assert.Equal("4", sheet.Value("B2"));
    }

    [AvaloniaFact]
    public async Task AFormulaThatCannotBeReadKeepsTheSheets()
    {
        using var fixture = new WindowFixture();
        var sheet = await OpenAsync(fixture, Sheets("One Two").Build(), "Two");
        foreach (var id in new[] { SheetsCommandIds.AddSheet, SheetsCommandIds.RenameSheet, SheetsCommandIds.DeleteSheet })
        {
            sheet.Type("=1+");
            sheet.Window.RunCommand(id);
            await sheet.SettleAsync();
            Assert.Equal(("One [Two]", "=1+", true), (Names(sheet), sheet.Entry?.Text, sheet.Box.IsFocused));
            sheet.Press(PhysicalKey.Escape);
        }
    }

    // The box for the name stands on the tab, so the tab comes into view, and the box gets the keyboard from whichever part of the window it was asked.
    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("entry")]
    [InlineData("search")]
    [InlineData("menu")]
    public async Task RenameGoesToTheTab(string from)
    {
        using var fixture = new WindowFixture();
        var names = string.Join(' ', Enumerable.Range(1, 60).Select(i => string.Create(CultureInfo.InvariantCulture, $"Sheet{i}")));
        var sheet = await OpenAsync(fixture, Sheets(names).Build(), "Sheet50");
        var (window, strip) = (sheet.Window, (SheetTabStrip)sheet.Tab.View.SheetTabs!);
        strip.List.ScrollIntoView(0);
        Layout(window);
        Assert.False(IsInView(strip, 49));
        switch (from)
        {
            case "button":
                window.RunCommand(SheetsCommandIds.RenameSheet);
                break;
            case "entry":
                sheet.Type("8");
                window.RunCommand(SheetsCommandIds.RenameSheet);
                break;
            case "search":
                window.Bar.Search.FocusAndSelect();
                window.ChooseFromSearch(CommandOf(window, SheetsCommandIds.RenameSheet));
                break;
            default:
                var menu = SheetsMacMenu.Attach(window);
                window.ShowStart();
                Layout(window);
                menu.Menu.Items.OfType<NativeMenuItem>().Single(each => each.Header == "Edit").Menu!.Items.OfType<NativeMenuItem>().Single(each => each.Header == "Rename sheet").Command!.Execute(null);
                break;
        }

        await sheet.SettleAsync();
        await WaitAsync(() => strip.NameBox is { IsFocused: true });
        Layout(window);
        Assert.Equal(("Sheet50", "Sheet50", true), (strip.NameBox!.Text, strip.NameBox.SelectedText, IsInView(strip, 49)));
        Assert.Equal(strip.List.ContainerFromIndex(49)!.TranslatePoint(default, window)!.Value.X, strip.NameBox.TranslatePoint(default, window)!.Value.X, 1.0);
        Assert.Equal((false, sheet.Tab), (window.IsStartShown, window.Workspace.Active));
        Assert.Equal(from == "entry", sheet.Tab.IsDirty);
    }

    private static string? ReasonOf(string? what) => what switch
    {
        "only" => SheetsStrings.RefusedLastSheet,
        "first" => SheetsStrings.ReasonFirstSheet,
        "last" => SheetsStrings.ReasonLastSheet,
        _ => null,
    };
}
