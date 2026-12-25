using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Csv;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Documents;

public sealed class TabTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DocumentTabItem ChipOf(SheetsWindow window, SheetsTab tab) =>
        window.Bar.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().Single(i => ReferenceEquals(i.Model, tab.Chip));

    // ---- a tab and its window ----

    [AvaloniaFact]
    public async Task StartGivesWayToAnArrivingDocument()
    {
        using var fixture = new WindowFixture();
        var file = fixture.NewFile("a.xlsx");
        var window = fixture.Show();
        Assert.True(window.IsStartShown);
        await window.OpenFilesAsync([file]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        Layout(window);

        var tab = Assert.Single(window.Workspace.Tabs);
        Assert.False(window.IsStartShown);
        Assert.Same(window.DocumentPane, window.Frame.Document);
        Assert.Same(tab.View, window.DocumentPane.Content);
        Assert.Same(tab.Chip, window.Bar.Tabs.Selected);
        Assert.Equal("a.xlsx - Raffica Sheets", window.Title);
        Assert.True(tab.View.Cells.IsKeyboardFocusWithin);

        // The active cell shows where the keys go; the ring is for who goes round the parts of the window.
        Assert.DoesNotContain(":focus-visible", tab.View.Cells.Classes);
        Press(window, PhysicalKey.F6);
        Assert.False(tab.View.Cells.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.Contains(":focus-visible", tab.View.Cells.Classes);
        Assert.Same(tab.Session.Scene(0), tab.View.Cells.Scene);
        Assert.NotNull(tab.View.Cells.LastFrame);

        window.ShowStart();
        Assert.Equal("Raffica Sheets", window.Title);
        await window.OpenFilesAsync([fixture.NewFile("b.csv")]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        Assert.False(window.IsStartShown);
        Assert.Equal("b.csv - Raffica Sheets", window.Title);
    }

    [AvaloniaFact]
    public async Task TheChipsSelectCloseAndMoveTheFiles()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"), fixture.NewFile("b.xlsx"), fixture.NewFile("c.csv"));
        var (a, b, c) = (window.Workspace.Tabs[0], window.Workspace.Tabs[1], window.Workspace.Tabs[2]);
        Assert.Same(c, window.Workspace.Active);

        // A chip, also in front of Start, where the one of the active file is a choice too.
        window.Bar.Tabs.Selected = a.Chip;
        Layout(window);
        Assert.Same(a.View, window.DocumentPane.Content);
        Assert.True(a.View.Cells.IsKeyboardFocusWithin);
        window.ShowStart();
        window.Bar.Tabs.Selected = a.Chip;
        Assert.False(window.IsStartShown);
        Assert.Same(a.Chip, window.Bar.Tabs.Selected);

        // The keys go round, and Start is left.
        Press(window, PhysicalKey.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Same(c, window.Workspace.Active);
        window.ShowStart();
        Press(window, PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(a, window.Workspace.Active);
        Assert.False(window.IsStartShown);

        // A move of the chips: Shift+F10 and "Move right" report it as a drag does.
        window.Workspace.Move(a, 2);
        Assert.Equal([b.Chip, c.Chip, a.Chip], window.Bar.Tabs.Items);
        Assert.Same(a.Chip, window.Bar.Tabs.Selected);

        // Delete closes the file of the chip that has the keyboard, and Start stays.
        window.ShowStart();
        Layout(window);
        ChipOf(window, b).Focus(NavigationMethod.Tab);
        Press(window, PhysicalKey.Delete);
        Assert.Equal([c, a], window.Workspace.Tabs);
        Assert.True(window.IsStartShown);
        window.HideStart();
        window.RunCommand(SheetsCommandIds.CloseTab);
        Assert.Equal([c], window.Workspace.Tabs);
        Assert.Same(c.View, window.DocumentPane.Content);
        Assert.False(window.IsStartShown);

        // The last one gives way to Start.
        Press(window, PhysicalKey.W, RawInputModifiers.Control);
        Assert.Empty(window.Workspace.Tabs);
        Assert.Empty(window.Bar.Tabs.Items);
        Assert.True(window.IsStartShown);
        Assert.Equal("Raffica Sheets", window.Title);
        Assert.False(window.HasWorkbook());
    }

    [AvaloniaFact]
    public async Task TheBandWaitsForTheFirstPicture()
    {
        using var fixture = new WindowFixture();
        var file = fixture.NewFile("a.xlsx");
        var window = fixture.Show(deferRibbon: true);
        Assert.True(window.Ribbon.IsBandHeld);
        await window.OpenFilesAsync([file]).WaitAsync(TimeSpan.FromSeconds(30), Token);
        var drawn = false;
        window.Workspace.Active!.View.Cells.FirstFrameDrawn += () => drawn = true;
        Layout(window);
        window.CaptureRenderedFrame()?.Dispose();
        Pump();
        Assert.True(drawn);
        Assert.False(window.Ribbon.IsBandHeld);
    }

    [AvaloniaFact]
    public async Task APlaceOfAPageThatHoldsNothingTakesNoRoom()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"));
        var page = window.Workspace.Active!.View;
        Assert.Equal(page.Bounds.Size, page.Cells.Bounds.Size);
        Assert.NotNull(page.Cells.FocusAdorner);

        page.FormulaBar = new Border { Height = 30 };
        page.Notes = new Border { Height = 7 };
        page.FixBar = new Border { Height = 5 };
        page.SheetTabs = new Border { Height = 28 };
        Layout(window);
        Assert.Equal(page.Bounds.Height - 70, page.Cells.Bounds.Height);
        double[] tops = [.. new Control[] { page.FormulaBar, page.Notes, page.FixBar, page.Cells, page.SheetTabs }.Select(c => c.TranslatePoint(default, page)!.Value.Y)];
        Assert.Equal([0, 30, 37, 42, page.Bounds.Height - 28], tops);
        Assert.Equal("Cells", ControlAutomationPeer.CreatePeerForElement(page.Cells).GetName());
    }

    // ---- a tab and its session ----

    [AvaloniaFact]
    public async Task WhatIsReadLaterIsShown()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(5_000)));
        var tab = window.Workspace.Active!;
        Assert.Equal(200, tab.View.Cells.Scene!.Sheet.LoadedRows);
        tab.View.Cells.ScrollBy(0, 600);
        var shown = tab.View.Cells.Position;

        rest.Set();
        await WaitAsync(() => tab.View.Cells.Scene!.Sheet.IsComplete);
        Assert.Equal(CellValue.Num(5_000), tab.View.Cells.Scene!.Sheet.Cells.Get(4_999, 0));
        Assert.Equal((shown.ScrollY, 600.0), (tab.View.Cells.Position.ScrollY, shown.ScrollY));
    }

    [AvaloniaFact]
    public async Task HundredsOfSheetsArriveAtOnce()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook([300, .. Enumerable.Repeat(2, 300)])));
        var tab = window.Workspace.Active!;
        Pump();
        var changes = 0;
        tab.Changed += () => changes++;

        // The UI thread does something else meanwhile.
        rest.Set();
        Assert.True(SpinWait.SpinUntil(() => tab.Session.Outline.IsComplete, TimeSpan.FromSeconds(30)));
        Assert.Equal(0, changes);
        await WaitAsync(() => changes > 0);
        Assert.InRange(changes, 1, 2);
    }

    [AvaloniaFact]
    public async Task ClosingATabWhileItReadsRaisesNothingLater()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);
        var file = fixture.NewFile("a.xlsx", SampleFiles.BrokenBehind(1_000));
        var window = await fixture.ShowWithAsync(file, fixture.NewFile("b.xlsx"));
        var tab = window.Workspace.Tabs[0];
        Pump();
        var raised = 0;
        tab.Changed += () => raised++;
        tab.ReadFailed += () => raised++;

        // What the worker said is on its way to the UI thread when the tab goes.
        rest.Set();
        Assert.True(SpinWait.SpinUntil(() => tab.Session.Failure is not null, TimeSpan.FromSeconds(30)));
        window.Workspace.Close(tab);
        await WaitAsync(() => tab.Session.Stopped.IsCompleted);
        Layout(window);
        Assert.Equal(0, raised);
        Assert.False(window.Host.IsOpen);
        await using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        File.Delete(file);
        tab.ShowSheet(0);
        await tab.ReopenCsvAsync(new CsvOptions());
        Assert.Equal(0, raised);
    }

    [AvaloniaFact]
    public async Task AReadThatFailsLaterShowsOneCardAndKeepsTheRows()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);
        var window = await fixture.ShowWithAsync(fixture.NewFile("wages.xlsx", SampleFiles.BrokenBehind(1_000)));
        var tab = window.Workspace.Active!;
        Assert.False(window.Host.IsOpen);
        rest.Set();
        await WaitAsync(() => window.Host.IsOpen);

        var card = Card(window);
        Assert.Equal("The file could not be read to the end", card.Title);
        Assert.Equal(["The file could not be read to the end", "wages.xlsx", SheetsStrings.ReadFailedReason, "OK"], card.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => t?.Length > 0));
        Press(window, PhysicalKey.Escape);
        Assert.False(window.Host.IsOpen);
        var sheet = tab.View.Cells.Scene!.Sheet;
        Assert.Equal((false, 200, CellValue.Num(200)), (sheet.IsComplete, sheet.LoadedRows, sheet.Cells.Get(199, 0)));

        // Said once, whatever happens to the tab afterwards.
        tab.ShowSheet(0);
        window.ShowStart();
        window.HideStart();
        await Task.Delay(100, Token);
        Pump();
        Assert.False(window.Host.IsOpen);
        Assert.Same(tab, Assert.Single(window.Workspace.Tabs));
    }

    [AvaloniaFact]
    public async Task EachSheetKeepsItsPlace()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(3_000, 3_000, 0)));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.Session.Outline.IsComplete && tab.View.Cells.Scene!.Sheet.IsComplete);
        Assert.Equal(0, tab.ActiveSheet);
        var changes = 0;
        tab.Changed += () => changes++;

        tab.View.Cells.GoTo(new CellRange(new CellRef(2_000, 1), new CellRef(2_001, 1)));
        tab.View.Cells.ZoomTo(150);
        var first = tab.View.Cells.Position;
        Assert.True(first.ScrollY > 1_000);
        tab.ShowSheet(1);
        Assert.Equal((1, 1), (tab.ActiveSheet, changes));
        Assert.Same(tab.Session.Scene(1), tab.View.Cells.Scene);
        Assert.Equal((0.0, 100), (tab.View.Cells.Position.ScrollY, tab.View.Cells.Position.Zoom));
        tab.View.Cells.ScrollBy(0, 500);

        tab.ShowSheet(0);
        Assert.Equal((first.Selection, first.ScrollY, 150), (tab.View.Cells.Position.Selection, tab.View.Cells.Position.ScrollY, tab.View.Cells.Position.Zoom));
        tab.ShowSheet(1);
        Assert.Equal(500, tab.View.Cells.Position.ScrollY);
        var before = changes;
        tab.ShowSheet(1);
        Assert.Equal(before, changes);
        Assert.Throws<ArgumentOutOfRangeException>(() => tab.ShowSheet(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => tab.ShowSheet(-1));
    }

    [AvaloniaFact]
    public async Task ASheetThatWasNotReadYetComesWhenItIs()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest, heldSheet: 2);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(1_000, 10, 1_000)));
        var tab = window.Workspace.Active!;
        tab.View.Cells.ScrollBy(0, 100);
        tab.ShowSheet(2);
        Assert.Equal((null, null), (tab.View.Cells.Scene, tab.View.Statement));
        Layout(window);
        Assert.True(tab.View.Cells.IsKeyboardFocusWithin);
        rest.Set();
        await WaitAsync(() => tab.View.Cells.Scene is not null);
        Assert.Same(tab.Session.Scene(2), tab.View.Cells.Scene);
        Assert.Equal(0, tab.View.Cells.Position.ScrollY);

        tab.ShowSheet(0);
        Assert.Equal(100, tab.View.Cells.Position.ScrollY);
    }

    [AvaloniaFact]
    public async Task AWorkbookWithoutASheetOfCellsSaysSo()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.WithChartSheet("hidden")), fixture.NewFile("b.xlsx", SampleFiles.WithChartSheet("visible")));
        var (none, chart) = (window.Workspace.Tabs[0], window.Workspace.Tabs[1]);
        Assert.Equal((-1, "This workbook has no sheet of cells to show."), (none.ActiveSheet, none.View.Statement));
        Assert.Null(none.View.Cells.Scene);

        Assert.Equal((0, null), (chart.ActiveSheet, chart.View.Statement));
        chart.ShowSheet(1);
        Assert.Equal((1, "This sheet has no cells to show."), (chart.ActiveSheet, chart.View.Statement));
        Layout(window);

        // The keys that go to the next sheet need someone who has the keyboard.
        Assert.True(chart.View.Cells.IsKeyboardFocusWithin);
        Assert.Null(chart.View.Cells.Scene);
        Assert.Equal(chart.View.Statement, ControlAutomationPeer.CreatePeerForElement(chart.View.Cells).GetHelpText());
        chart.ShowSheet(0);
        Assert.Null(chart.View.Statement);
        Assert.Same(chart.Session.Scene(0), chart.View.Cells.Scene);
    }

    // ---- a text file read again ----

    [AvaloniaFact]
    public async Task ATextFileReadAgainStaysOnScreenUntilTheNewOneIsThere()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", SampleFiles.Records(1_000)));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.View.Cells.Scene!.Sheet.IsComplete);
        var old = tab.Session;
        tab.View.Cells.GoTo(new CellRange(new CellRef(700, 0), new CellRef(700, 0)));
        var scroll = tab.View.Cells.Position.ScrollY;
        var opener = window.Flow.Opener;
        var gate = new TaskCompletionSource();
        window.Flow.Opener = async (path, isCsv, csv, token) =>
        {
            var session = await opener(path, isCsv, csv, token);
            await gate.Task;
            return session;
        };
        var changes = 0;
        tab.Changed += () => changes++;

        var reading = tab.ReopenCsvAsync(old.Csv!.Options with { Separator = ',' });
        await Task.Delay(50, Token);
        Pump();
        Assert.Same(old, tab.Session);
        Assert.Equal(0, changes);
        Assert.False(old.Stopped.IsCompleted);

        gate.SetResult();
        await WaitAsync(() => reading.IsCompletedSuccessfully);
        Assert.NotSame(old, tab.Session);
        Assert.True(changes > 0);
        Assert.Equal((',', "1;n1"), (tab.Session.Csv!.Format.Separator, tab.View.Cells.Scene!.Sheet.Cells.Get(1, 0).Text));
        await WaitAsync(() => old.Stopped.IsCompleted && tab.View.Cells.Scene.Sheet.IsComplete);
        Assert.Equal((new CellRef(700, 0), scroll), (tab.View.Cells.Position.Selection.Active, tab.View.Cells.Position.ScrollY));
        Assert.False(window.Host.IsOpen);
    }

    [AvaloniaFact]
    public async Task TheLastOfTwoChoicesCounts()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv"));
        var tab = window.Workspace.Active!;
        var opener = window.Flow.Opener;
        var (gate, late) = (new TaskCompletionSource(), new TaskCompletionSource<WorkbookSession>());
        window.Flow.Opener = async (path, isCsv, csv, _) =>
        {
            // Whatever the cancellation of the first one would have done, it comes too late.
            var session = await opener(path, isCsv, csv, CancellationToken.None);
            if (csv!.Separator == ',')
            {
                late.SetResult(session);
                await gate.Task;
            }

            return session;
        };

        var first = tab.ReopenCsvAsync(new CsvOptions { Separator = ',' });
        await WaitAsync(() => late.Task.IsCompleted);
        var second = tab.ReopenCsvAsync(new CsvOptions { Separator = '|' });
        await WaitAsync(() => second.IsCompletedSuccessfully);
        Assert.Equal('|', tab.Session.Csv!.Format.Separator);
        gate.SetResult();
        await WaitAsync(() => first.IsCompletedSuccessfully);
        Assert.Equal('|', tab.Session.Csv.Format.Separator);
        var dropped = await late.Task;
        await WaitAsync(() => dropped.Stopped.IsCompleted);
        Assert.False(tab.Session.Stopped.IsCompleted);
    }

    [AvaloniaFact]
    public async Task AFileThatIsGoneKeepsWhatIsShown()
    {
        using var fixture = new WindowFixture();
        var file = fixture.NewFile("a.csv");
        var window = await fixture.ShowWithAsync(file);
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.Session.Outline.IsComplete);
        Pump();
        var (session, scene) = (tab.Session, tab.View.Cells.Scene);
        File.Delete(file);
        var changes = 0;
        tab.Changed += () => changes++;

        var reading = tab.ReopenCsvAsync(new CsvOptions { Separator = ',' });
        await WaitAsync(() => reading.IsCompletedSuccessfully && window.Host.IsOpen);
        Assert.Same(session, tab.Session);
        Assert.Same(scene, tab.View.Cells.Scene);

        // Who shows the choice learns that it is the old one again.
        Assert.Equal(1, changes);
        Assert.Contains(Card(window).GetVisualDescendants().OfType<TextBlock>(), t => t.Text == OpenErrors.Reason(OpenError.NotFound));
    }

    [AvaloniaFact]
    public async Task AWorkbookIsNoTextFileToReadAgain()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => window.Workspace.Active!.ReopenCsvAsync(new CsvOptions()));
    }

    [AvaloniaFact]
    public async Task NumbersAreShownAsTheRegionWritesThem()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using var fixture = new WindowFixture();
            var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", "x;y\n1.5;2\n"u8.ToArray()));
            Assert.Equal("de-DE", window.Workspace.Active!.View.Cells.Scene!.Styles.Culture.Name);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
