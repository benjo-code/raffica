using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Editing;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests;

/// <summary>What the window shows of the calculation, and its two commands.</summary>
public sealed class CalculationTests
{
    private const string ByHand = "<calcPr calcMode=\"manual\" calcId=\"191029\"/>";

    /// <summary>B1 reads A1, and C1 reads B1.</summary>
    private static byte[] Chain(string calculation = "", string before = "", string after = "") => new XlsxBuilder().Workbook(after: calculation).Sheet(
        "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1+1</f><v>2</v></c><c r=\"C1\"><f>B1+1</f><v>3</v></c></row>", before, after).Build();

    private static List<StatusItem> Items(SheetsWindow window) => [.. window.Status.Leading.OfType<StatusItem>().Where(i => i.IsVisible)];

    private static string Shown(SheetsWindow window) => string.Join('|', Items(window).Select(i => i.Text));

    private static BoxMark MarkOf(EditedSheet sheet, string cell)
    {
        Layout(sheet.Window);
        sheet.Window.CaptureRenderedFrame()?.Dispose();
        return Box(sheet, cell)!.Mark;
    }

    private static CellBox? Box(EditedSheet sheet, string cell) =>
        sheet.Cells.LastFrame!.Regions.Where(r => r.Kind == RegionKind.Body).SelectMany(r => r.Cells).SingleOrDefault(b => b.Cell == SheetKit.Cell(cell));

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static void Enter(EditedSheet sheet, string cell, string text)
    {
        sheet.GoTo(cell);
        sheet.Type(text);
        sheet.Press(PhysicalKey.Enter);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithTheCalculationByHandTheCellsWaitForTheUser(bool isKey)
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Chain(ByHand));
        var window = sheet.Window;
        await sheet.SettleAsync();
        Assert.True(CommandOf(window, SheetsCommandIds.CalculateManually).IsChecked);
        Assert.Empty(window.Status.Leading);

        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(window) == "Calculate");
        await sheet.SettleAsync();
        Assert.Equal(("2", BoxMark.Waits, BoxMark.Waits, BoxMark.None), (sheet.Value("B1"), MarkOf(sheet, "B1"), MarkOf(sheet, "C1"), MarkOf(sheet, "A1")));

        if (isKey)
        {
            sheet.Press(PhysicalKey.F9);
        }
        else
        {
            Items(window).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        await WaitAsync(() => Shown(window).Length == 0);
        await sheet.SettleAsync();
        Assert.Equal(("6", "7", BoxMark.None), (sheet.Value("B1"), sheet.Value("C1"), MarkOf(sheet, "B1")));
    }

    [AvaloniaFact]
    public async Task TheSwitchHoldsAndReleasesTheCalculation()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Chain());
        var window = sheet.Window;
        await sheet.SettleAsync();
        var command = CommandOf(window, SheetsCommandIds.CalculateManually);
        Assert.False(command.IsChecked);
        window.RunCommand(SheetsCommandIds.CalculateManually);
        await WaitAsync(() => command.IsChecked);
        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(window) == "Calculate");
        Assert.Equal("2", sheet.Value("B1"));

        window.RunCommand(SheetsCommandIds.CalculateManually);
        await WaitAsync(() => Shown(window).Length == 0 && !command.IsChecked);
        await sheet.SettleAsync();
        Assert.Equal(("6", "7"), (sheet.Value("B1"), sheet.Value("C1")));
    }

    [AvaloniaFact]
    public async Task ItIsSaidThatNotEverythingIsShown()
    {
        using var fixture = new WindowFixture();
        var isBroken = false;
        var seams = new SessionSeams { BeforeScene = _ => _ = isBroken ? throw new InvalidOperationException("a broken scene") : default };
        fixture.BeforeShow += window => window.Flow.Opener = (path, isCsv, csv, token) => WorkbookSession.OpenAsync(
            path, isCsv, csv, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), null, null, token, seams: seams);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", Chain()));
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        await WaitAsync(() => sheet.Cells.IsFocused);
        await sheet.SettleAsync();

        isBroken = true;
        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(window) == "Not everything is shown");
        Assert.StartsWith("Part of the workbook could not be shown", window.Status.Message, StringComparison.Ordinal);
        Assert.True(sheet.Tab.IsDirty);

        isBroken = false;
        Enter(sheet, "A2", "6");
        await WaitAsync(() => Shown(window).Length == 0);
        Assert.Equal(("5", "6", "6"), (sheet.Value("A1"), sheet.Value("B1"), sheet.Value("A2")));
    }

    // The worker is held behind the scene of the edit, whose formulas wait: at once nothing is said of them, and after a moment it is.
    [AvaloniaFact]
    public async Task ACalculationIsShownOnlyWhenItTakesAWhile()
    {
        using var fixture = new WindowFixture();
        using var goOn = new ManualResetEventSlim();
        WorkbookSession? session = null;
        var now = 0.0;
        var seams = new SessionSeams
        {
            Clock = () => now += 5,
            AfterPublish = _ =>
            {
                if (session?.Status.Calculation.Phase == CalcPhase.Calculating)
                {
                    goOn.Wait(TimeSpan.FromSeconds(60), CancellationToken.None);
                }
            },
        };
        var window = await fixture.ShowWithAsync();
        window.Flow.Opener = async (path, isCsv, csv, token) =>
            session = await WorkbookSession.OpenAsync(path, isCsv, csv, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), null, null, token, default, seams);
        var (timers, later) = (new List<Action>(), window.RunLater);
        window.RunLater = (run, after) =>
        {
            if (after != TimeSpan.FromMilliseconds(200))
            {
                return later(run, after);
            }

            timers.Add(run);
            return new Stop(() => timers.Remove(run));
        };
        await window.OpenFilesAsync([fixture.NewFile("a.xlsx", Chain())]);
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        sheet.Cells.MacOsKeys = false;
        await WaitAsync(() => sheet.Tab.Session.IsIdle && sheet.Cells.Scene is { Sheet.IsComplete: true });
        Layout(window);
        timers.Clear();
        var changes = 0;
        sheet.Tab.Changed += () => changes++;

        var edit = sheet.Tab.Session.EditAsync(Nth(0), editor => editor.SetValues(Nth(0), default, new[,] { { CellValue.Num(5) } }));
        await WaitAsync(() => sheet.Value("A1") == "5");
        Pump();
        Assert.Equal((1, 1), (timers.Count, changes));
        Assert.Equal((string.Empty, BoxMark.None), (Shown(window), MarkOf(sheet, "C1")));

        timers[0]();
        Pump();
        Assert.Equal(("Calculating", BoxMark.Waits), (Shown(window), MarkOf(sheet, "C1")));

        goOn.Set();
        await edit;
        await WaitAsync(() => Shown(window).Length == 0);
        await sheet.SettleAsync();
        Assert.Equal(("7", BoxMark.None, 0), (sheet.Value("C1"), MarkOf(sheet, "C1"), timers.Count));
    }

    // The worker is at something long, as a save, and the user looks elsewhere: nobody has said of those cells what they are worth.
    [AvaloniaTheory]
    [InlineData("scroll")]
    [InlineData("sheet")]
    public async Task ACellOfWhichNothingIsKnownIsNotShownAsCurrent(string way)
    {
        const string Rows = "<row r=\"5000\"><c r=\"B5000\"><f>One!A1+1</f><v>2</v></c><c r=\"C5000\"><v>7</v></c><c r=\"D5000\"/></row>";
        using var fixture = new WindowFixture();
        using var gate = new ManualResetEventSlim();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Workbook(after: ByHand)
            .Sheet($"<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>A1+1</f><v>2</v></c></row>{Rows}", name: "One")
            .Sheet(Rows, name: "Two").Build());
        await sheet.SettleAsync();
        await WaitAsync(() => !sheet.Tab.IsReading);

        // Nothing waits: whatever is not known is quiet about it.
        LookElsewhere();
        Assert.Equal((BoxMark.None, BoxMark.None), (MarkOf(sheet, "B5000"), MarkOf(sheet, "C5000")));
        await sheet.SettleAsync();
        sheet.Tab.GoTo(Nth(0), SheetKit.Range("A1"));
        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(sheet.Window) == "Calculate");
        await sheet.SettleAsync();
        Assert.Equal((BoxMark.Waits, BoxMark.None), (MarkOf(sheet, "B1"), MarkOf(sheet, "A1")));

        _ = sheet.HoldWorker(gate);
        LookElsewhere();
        Assert.Equal((BoxMark.Waits, BoxMark.Waits), (MarkOf(sheet, "B5000"), MarkOf(sheet, "C5000")));
        Assert.Null(Box(sheet, "D5000"));
        gate.Set();
        await sheet.SettleAsync();
        Assert.Equal((BoxMark.Waits, BoxMark.None), (MarkOf(sheet, "B5000"), MarkOf(sheet, "C5000")));

        void LookElsewhere()
        {
            sheet.Tab.GoTo(Nth(way == "sheet" ? 1 : 0), SheetKit.Range("B5000"));
            Pump();
        }
    }

    [AvaloniaFact]
    public async Task AScreenReaderHearsThatAValueIsNotUpToDate()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><f>LARGE(A1:A1,1)</f><v>1</v></c><c r=\"C1\"><f>A1+1</f><v>2</v></c></row>").Build());
        await sheet.SettleAsync();
        sheet.GoTo("B1");
        Assert.Equal("B1, 1, formula", sheet.Cells.Announcer.Last);
        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(sheet.Window).Length > 0);
        await sheet.SettleAsync();
        sheet.GoTo("B1");
        Assert.Equal("B1, 1, formula, not up to date", sheet.Cells.Announcer.Last);
        sheet.GoTo("C1");
        Assert.Equal("C1, 6, formula", sheet.Cells.Announcer.Last);

        var item = Items(sheet.Window).Single();
        Assert.Equal(("1 cell not up to date", "1 cell not up to date"), (item.Text, AutomationProperties.GetName(item)));
        Assert.StartsWith("Goes to the next of these cells.", AutomationProperties.GetHelpText(item), StringComparison.Ordinal);
    }

    // What is said of a cell comes with the scene of its place.
    [AvaloniaFact]
    public async Task ACellFarAwayIsSaidAgainWhenItIsKnownToBeOld()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"5000\"><c r=\"B5000\"><f>LARGE(A1:A1,1)</f><v>1</v></c><c r=\"C5000\"><v>7</v></c></row>").Build());
        await sheet.SettleAsync();
        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(sheet.Window).Length > 0);
        await sheet.SettleAsync();
        Items(sheet.Window).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() =>
        {
            Layout(sheet.Window);
            sheet.Window.CaptureRenderedFrame()?.Dispose();
            return sheet.Cells.Announcer.Last == "B5000, 1, formula, not up to date";
        });
    }

    // What cannot be shown has no place to go to, which is said.
    [AvaloniaFact]
    public async Task CellsOnAHiddenSheetAreCountedAndNotGoneTo()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder()
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", name: "One")
            .Sheet("<row r=\"1\"><c r=\"A1\"><f>LARGE(One!A1:A1,1)</f><v>1</v></c></row>", name: "Two", state: "hidden").Build());
        await sheet.SettleAsync();
        await WaitAsync(() => !sheet.Tab.IsReading);
        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(sheet.Window) == "1 cell not up to date");
        await sheet.SettleAsync();
        Items(sheet.Window).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitAsync(() => sheet.Window.Status.Message is not null);
        Assert.Equal(("These cells are on sheets that are hidden or could not be read.", Nth(0)), (sheet.Window.Status.Message, sheet.Tab.ActiveSheet));
    }

    // A sheet that cannot be read can hold formulas of which nobody knows.
    [AvaloniaFact]
    public async Task ASheetThatCannotBeReadMakesTheValuesUncertain()
    {
        using var fixture = new WindowFixture();
        fixture.HoldBack(static _ => null);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", new XlsxBuilder()
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>")
            .Sheet("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row><row r=\"2\"><c r=\"A2\"><v>1</w></c></row>").Build()));
        await WaitAsync(() => window.Host.IsOpen);
        window.Host.Close();
        Pump();
        var sheet = new EditedSheet(window, window.Workspace.Active!);
        sheet.Cells.MacOsKeys = false;
        Assert.Empty(window.Status.Leading);
        sheet.Cells.Focus();
        Enter(sheet, "A1", "5");
        await WaitAsync(() => Shown(window) == "Values may be out of date");
        Items(window).Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Some formulas of this file could not be read. Values that depend on them may be old without a mark.", window.Status.Message);
    }

    [AvaloniaFact]
    public async Task TheCommandsSayWhyTheyAreOff()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Chain());
        await sheet.SettleAsync();
        var (now, byHand) = (CommandOf(sheet.Window, SheetsCommandIds.CalculateNow), CommandOf(sheet.Window, SheetsCommandIds.CalculateManually));
        Assert.True(now.IsEnabled && byHand.IsEnabled);
        sheet.GoTo("A1");
        sheet.Type("5");
        Assert.Equal((false, true, "Finish the entry in the cell first."), (now.IsEnabled, byHand.IsEnabled, now.CurrentDisabledReason));
        sheet.Press(PhysicalKey.F9);
        Assert.Equal("5", sheet.Entry?.Text);
        sheet.Press(PhysicalKey.Escape);
        Assert.True(now.IsEnabled);
    }

    // The colours come after the frame of the scene, from the engine.
    [AvaloniaFact]
    public async Task ARuleWithAFormulaColoursTheCellsInView()
    {
        var styles = $"<styleSheet xmlns=\"{XlsxBuilder.Main}\"><cellXfs><xf/></cellXfs><dxfs><dxf><font><b/></font></dxf></dxfs></styleSheet>";
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, new XlsxBuilder().Styles(styles).Sheet(
            "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\"><v>3</v></c></row><row r=\"2\"><c r=\"A2\"><v>4</v></c></row>",
            after: "<conditionalFormatting sqref=\"A1:A2\"><cfRule type=\"expression\" priority=\"1\" dxfId=\"0\"><formula>A1&gt;$B$1</formula></cfRule></conditionalFormatting>").Build());
        await sheet.SettleAsync();
        await WaitAsync(() => IsBold("A2"));
        Assert.False(IsBold("A1"));
        Assert.Null(sheet.Tab.View.Notes);
        Enter(sheet, "B1", "0");
        await sheet.SettleAsync();
        await WaitAsync(() => IsBold("A1") && IsBold("A2"));

        bool IsBold(string cell)
        {
            Layout(sheet.Window);
            sheet.Window.CaptureRenderedFrame()?.Dispose();
            return Box(sheet, cell)!.Look.Font.Bold;
        }
    }

    // Only the engine knows that it lacks the function, so the note comes when it was asked.
    [AvaloniaFact]
    public async Task ARuleThatCannotBeCalculatedIsNamed()
    {
        using var fixture = new WindowFixture();
        var sheet = await EditedSheet.OpenAsync(fixture, Chain(after:
            "<conditionalFormatting sqref=\"A1:A2\"><cfRule type=\"expression\" priority=\"1\"><formula>LARGE(A1:A9,1)&gt;1</formula></cfRule></conditionalFormatting>"));
        await WaitAsync(() => sheet.Tab.View.Notes is NotesBar { IsVisible: true });
        Assert.Equal("1 color rule of this sheet is not applied.", ((NotesBar)sheet.Tab.View.Notes!).Text);
        await sheet.SettleAsync();
    }

    private sealed class Stop(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }
}
