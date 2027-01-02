using System.Globalization;
using System.Text;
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
        Assert.Same(tab.Session.Scene(Nth(0)), tab.View.Cells.Scene);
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
    public async Task APlaceOfAPageThatHoldsNothingTakesNoRoom()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"));
        var page = window.Workspace.Active!.View;
        Assert.Equal(new Size(page.Bounds.Width, page.Bounds.Height - page.FormulaBar!.Bounds.Height - page.SheetTabs!.Bounds.Height), page.Cells.Bounds.Size);
        Assert.NotNull(page.Cells.FocusAdorner);

        page.FormulaBar = null;
        page.SheetTabs = null;
        Layout(window);
        Assert.Equal(page.Bounds.Size, page.Cells.Bounds.Size);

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
        tab.ReadFailed += _ => raised++;
        using var said = new ManualResetEventSlim();
        tab.Session.Changed += () =>
        {
            if (tab.Session.Failure is not null)
            {
                said.Set();
            }
        };

        // The tab heard of the failure before this handler did, so its message is on the way to the UI thread, which waits here, when the tab goes.
        rest.Set();
        Assert.True(said.Wait(TimeSpan.FromSeconds(30), Token));
        window.Workspace.Close(tab);
        await WaitAsync(() => tab.Session.Stopped.IsCompleted);
        Layout(window);
        Assert.Equal(0, raised);
        Assert.False(window.Host.IsOpen);
        await using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
        }

        File.Delete(file);
        tab.ShowSheet(Nth(0));
        await tab.ReopenCsvAsync(new CsvOptions());
        Assert.Equal(0, raised);
    }

    // Its page is still on screen then.
    [AvaloniaFact]
    public async Task ADragEndsWithItsTab()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", SampleFiles.Records(1_000)));
        var tab = window.Workspace.Active!;
        var cells = tab.View.Cells;
        window.CaptureRenderedFrame()?.Dispose();
        window.MouseDown(cells.TranslatePoint(new Point(130, 50), window)!.Value, MouseButton.Left);
        window.MouseMove(cells.TranslatePoint(new Point(130, cells.Bounds.Height + 60), window)!.Value, RawInputModifiers.LeftMouseButton);
        Assert.Equal((true, true), (cells.IsDragging, cells.IsDragScrolling));
        tab.Dispose();
        Assert.Equal((false, false), (cells.IsDragging, cells.IsDragScrolling));
    }

    [AvaloniaFact]
    public async Task AReadThatFailsLaterShowsOneCardAndKeepsTheRows()
    {
        using var rest = new ManualResetEventSlim();
        using var others = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(step => step.Sheet != Nth(0) ? others : step.StopRow > ReadSteps.First ? rest : null);
        var window = await fixture.ShowWithAsync(fixture.NewFile("wages.xlsx", SampleFiles.BrokenBehind(1_000, -300, 500)));
        var tab = window.Workspace.Active!;
        var failures = 0;
        tab.ReadFailed += _ => failures++;
        Assert.False(window.Host.IsOpen);
        rest.Set();
        await WaitAsync(() => window.Host.IsOpen);

        var card = Card(window);
        Assert.Equal("The file could not be read to the end", card.Title);
        Assert.Equal(["The file could not be read to the end", "wages.xlsx", SheetsStrings.ReadFailedReason, "The file is damaged.", "OK"], card.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => t?.Length > 0));
        Press(window, PhysicalKey.Escape);
        Assert.False(window.Host.IsOpen);
        var sheet = tab.View.Cells.Scene!.Sheet;
        Assert.Equal((false, 200, CellValue.Num(200)), (sheet.IsComplete, sheet.LoadedRows, sheet.Cells.Get(199, 0)));

        // Said once, whatever the worker reads or cannot read and whatever happens to the tab afterwards.
        var changes = 0;
        tab.Session.Changed += () => Interlocked.Increment(ref changes);
        others.Set();
        await WaitAsync(() => tab.Session.Scene(Nth(1))?.Sheet.IsComplete == true && tab.Session.FailureOf(Nth(2)) is not null && Volatile.Read(ref changes) >= 4);
        Assert.Equal(1, failures);
        tab.ShowSheet(Nth(1));
        tab.ShowSheet(Nth(0));
        window.ShowStart();
        window.HideStart();
        Pump();
        Assert.Equal((1, false), (failures, window.Host.IsOpen));
        Assert.Same(tab, Assert.Single(window.Workspace.Tabs));
    }

    // As a program does it that writes its export again.
    [AvaloniaFact]
    public async Task ATextFileThatIsCutOffWhileItIsReadShowsOneCardAndKeepsTheRows()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest);
        var file = fixture.NewFile("export.csv", SampleFiles.Records(3_000));
        var window = await fixture.ShowWithAsync(file);
        var tab = window.Workspace.Active!;
        await using (var other = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            other.SetLength(100);
        }

        rest.Set();
        await WaitAsync(() => window.Host.IsOpen || tab.Session.Outline.IsComplete);

        Assert.True(window.Host.IsOpen);
        Assert.Equal("The file could not be read to the end", Card(window).Title);
        Assert.Contains(Card(window).GetVisualDescendants().OfType<TextBlock>(), t => t.Text == SheetsStrings.ReadFailedOther);
        Press(window, PhysicalKey.Escape);
        var sheet = tab.View.Cells.Scene!.Sheet;
        Assert.Equal((false, 201, CellValue.Num(200)), (sheet.IsComplete, sheet.LoadedRows, sheet.Cells.Get(200, 0)));
    }

    [AvaloniaFact]
    public async Task ARowThatNoSheetCanHoldIsNamedAsTheCause()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", [.. SampleFiles.Records(3_000), .. Encoding.UTF8.GetBytes("1;" + new string('x', 40_000) + "\n")]));
        await WaitAsync(() => window.Host.IsOpen);
        Assert.Contains(Card(window).GetVisualDescendants().OfType<TextBlock>(), t => t.Text == OpenErrors.Reason(OpenError.TooLarge));
        Assert.Equal(201, window.Workspace.Active!.View.Cells.Scene!.Sheet.LoadedRows);
    }

    [AvaloniaFact]
    public async Task EachSheetKeepsItsPlace()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(3_000, 3_000, 0)));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.Session.Outline.IsComplete && tab.View.Cells.Scene!.Sheet.IsComplete);
        Assert.Equal(Nth(0), tab.ActiveSheet);
        var changes = 0;
        tab.Changed += () => changes++;

        tab.View.Cells.GoTo(new CellRange(new CellRef(2_000, 1), new CellRef(2_001, 1)));
        tab.View.Cells.ZoomTo(150);
        var first = tab.View.Cells.Position;
        Assert.True(first.ScrollY > 1_000);
        tab.ShowSheet(Nth(1));
        Assert.Equal((Nth(1), 1), (tab.ActiveSheet, changes));
        Assert.Same(tab.Session.Scene(Nth(1)), tab.View.Cells.Scene);
        Assert.Equal((0.0, 100), (tab.View.Cells.Position.ScrollY, tab.View.Cells.Position.Zoom));
        tab.View.Cells.ScrollBy(0, 500);

        tab.ShowSheet(Nth(0));
        Assert.Equal((first.Selection, first.ScrollY, 150), (tab.View.Cells.Position.Selection, tab.View.Cells.Position.ScrollY, tab.View.Cells.Position.Zoom));
        tab.ShowSheet(Nth(1));
        Assert.Equal(500, tab.View.Cells.Position.ScrollY);
        var before = changes;
        tab.ShowSheet(Nth(1));
        Assert.Equal(before, changes);
        Assert.Throws<ArgumentOutOfRangeException>(() => tab.ShowSheet(Nth(3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => tab.ShowSheet(SheetId.None));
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
        tab.ShowSheet(Nth(2));
        Assert.Equal((null, null), (tab.View.Cells.Scene, tab.View.Statement));
        Layout(window);
        Assert.True(tab.View.Cells.IsKeyboardFocusWithin);
        await WaitAsync(() => tab.View.Statement is not null);
        Assert.Equal((null, "This sheet is loading."), (tab.View.Cells.Scene, tab.View.Statement));
        rest.Set();
        await WaitAsync(() => tab.View.Cells.Scene is not null);
        Assert.Null(tab.View.Statement);
        Assert.Same(tab.Session.Scene(Nth(2)), tab.View.Cells.Scene);
        Assert.Equal(0, tab.View.Cells.Position.ScrollY);

        tab.ShowSheet(Nth(0));
        Assert.Equal(100, tab.View.Cells.Position.ScrollY);
    }

    // Nearly every sheet is there within a few milliseconds: a word that comes and goes at each change of the sheet would only flicker.
    [AvaloniaFact]
    public async Task ThatASheetIsLoadingIsSaidAfterAMomentOnly()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        var waiting = new List<(Action Run, TimeSpan After, bool IsStopped)>();
        fixture.HoldBack(step => step.Sheet != Nth(0) ? rest : null);
        fixture.BeforeShow += window => window.RunLater = (run, after) =>
        {
            var index = waiting.Count;
            waiting.Add((run, after, false));
            return new Stop(() => waiting[index] = waiting[index] with { IsStopped = true });
        };
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(3, 3, 3, 3)));
        var tab = window.Workspace.Active!;
        Assert.Empty(waiting);

        // Back before the moment is over.
        tab.ShowSheet(Nth(1));
        Assert.Equal((null, TimeSpan.FromMilliseconds(200), false), (tab.View.Statement, waiting[0].After, waiting[0].IsStopped));
        tab.ShowSheet(Nth(0));
        Assert.True(waiting[0].IsStopped);

        // From one that is loading to the next the moment goes on, and once it was said it stays.
        tab.ShowSheet(Nth(1));
        tab.ShowSheet(Nth(2));
        Assert.Equal((2, false, null), (waiting.Count, waiting[1].IsStopped, tab.View.Statement));
        waiting[1].Run();
        Assert.Equal(SheetsStrings.SheetLoading, tab.View.Statement);
        tab.ShowSheet(Nth(3));
        Assert.Equal((2, SheetsStrings.SheetLoading), (waiting.Count, tab.View.Statement));

        rest.Set();
        await WaitAsync(() => tab.View.Cells.Scene is not null);
        Assert.Null(tab.View.Statement);
        await WaitAsync(() => tab.Session.Outline.IsComplete);
        tab.ShowSheet(Nth(1));
        Assert.Equal((2, null), (waiting.Count, tab.View.Statement));
    }

    // The moment can end between the cells and the word of the worker that they are there.
    [AvaloniaFact]
    public async Task ASheetThatIsFoundAfterTheMomentIsAnnouncedToo()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        var waiting = new List<Action>();
        fixture.HoldBack(rest, heldSheet: 1);
        fixture.BeforeShow += window => window.RunLater = (run, _) =>
        {
            waiting.Add(run);
            return new Stop(() => { });
        };
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(3, 3)));
        var tab = window.Workspace.Active!;
        tab.ShowSheet(Nth(1));
        Pump();
        var told = new List<SheetScene?>();
        tab.Changed += () => told.Add(tab.View.Cells.Scene);

        rest.Set();
        Assert.True(SpinWait.SpinUntil(() => tab.Session.Scene(Nth(1)) is not null && tab.Session.Outline.IsComplete, TimeSpan.FromSeconds(30)));
        Assert.Empty(told);
        Assert.Single(waiting)();
        Assert.Same(tab.Session.Scene(Nth(1)), Assert.Single(told));
        Assert.Null(tab.View.Statement);
        Pump();
        Assert.Single(told);
    }

    [AvaloniaFact]
    public async Task ATabThatClosesNoLongerWaits()
    {
        using var rest = new ManualResetEventSlim();
        using var fixture = new WindowFixture();
        fixture.HoldBack(rest, heldSheet: 1);
        var stopped = 0;
        fixture.BeforeShow += window => window.RunLater = (_, _) => new Stop(() => stopped++);
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(3, 3)));
        window.Workspace.Active!.ShowSheet(Nth(1));
        window.Workspace.Close(window.Workspace.Active);
        Assert.Equal(1, stopped);
    }

    [AvaloniaFact]
    public async Task EachSheetThatCannotBeReadSaysSo()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.BrokenBehind(-3, 0, 0, -3)));
        var tab = window.Workspace.Active!;
        foreach (var sheet in new[] { 1, 2 })
        {
            tab.ShowSheet(Nth(sheet));
            await WaitAsync(() => tab.View.Statement == "This sheet could not be read.");
            Assert.Null(tab.View.Cells.Scene);
        }

        // Also when it is chosen afterwards, at once.
        tab.ShowSheet(Nth(3));
        await WaitAsync(() => tab.View.Cells.Scene is not null);
        Assert.Null(tab.View.Statement);
        tab.ShowSheet(Nth(1));
        Assert.Equal(SheetsStrings.SheetNotRead, tab.View.Statement);
    }

    [AvaloniaFact]
    public async Task AWorkbookWithoutASheetOfCellsSaysSo()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.WithChartSheet("hidden")), fixture.NewFile("b.xlsx", SampleFiles.WithChartSheet("visible")));
        var (none, chart) = (window.Workspace.Tabs[0], window.Workspace.Tabs[1]);
        Assert.Equal((SheetId.None, "This workbook has no sheet of cells to show."), (none.ActiveSheet, none.View.Statement));
        Assert.Null(none.View.Cells.Scene);

        Assert.Equal((Nth(0), null), (chart.ActiveSheet, chart.View.Statement));
        chart.ShowSheet(Nth(1));
        Assert.Equal((Nth(1), "Charts are not shown yet."), (chart.ActiveSheet, chart.View.Statement));
        Layout(window);

        // The keys that go to the next sheet need someone who has the keyboard.
        Assert.True(chart.View.Cells.IsKeyboardFocusWithin);
        Assert.Null(chart.View.Cells.Scene);
        Assert.Equal(chart.View.Statement, ControlAutomationPeer.CreatePeerForElement(chart.View.Cells).GetHelpText());
        chart.ShowSheet(Nth(0));
        Assert.Null(chart.View.Statement);
        Assert.Same(chart.Session.Scene(Nth(0)), chart.View.Cells.Scene);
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
    public async Task AFileReadAgainThatFailsLaterSaysSoToo()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv"));
        var broken = fixture.NewFile("late.xlsx", SampleFiles.BrokenBehind(1_000));
        var opener = window.Flow.Opener;
        window.Flow.Opener = (_, _, _, token) => opener(broken, false, null, token);
        var failures = 0;
        window.Workspace.Active!.ReadFailed += _ => failures++;

        await window.Workspace.Active.ReopenCsvAsync(new CsvOptions { Separator = ',' }).WaitAsync(TimeSpan.FromSeconds(30), Token);
        await WaitAsync(() => window.Host.IsOpen);
        Assert.Equal(1, failures);
        Assert.Contains(Card(window).GetVisualDescendants().OfType<TextBlock>(), t => t.Text == SheetsStrings.ReadFailedReason);
    }

    // The hold is far longer than the patience of the test, so that only a drawn frame lets the rest be read. A file read again gets another session and no
    // other first frame: the view has drawn its own.
    [AvaloniaFact]
    public async Task TheRestIsReadOnceTheFirstFrameIsDrawnAlsoWhenTheFileIsReadAgain()
    {
        using var fixture = new WindowFixture();
        fixture.BeforeShow = window => window.Flow.Opener = (path, isCsv, csv, token) => WorkbookSession.OpenAsync(
            path, isCsv, csv, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), null, null, token, TimeSpan.FromMinutes(5));
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv", SampleFiles.Records(1_000)));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.Session.Outline.IsComplete);

        var first = tab.Session;
        await tab.ReopenCsvAsync(new CsvOptions { Separator = ',' }).WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.NotSame(first, tab.Session);
        await WaitAsync(() => tab.Session.Outline.IsComplete);
    }

    [AvaloniaFact]
    public async Task TheSessionsOfTheAppWaitForTheFirstFrame()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.csv"));
        Assert.Equal(WorkbookSession.RestHold, window.Workspace.Active!.Session.Hold);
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

    [AvaloniaFact]
    public async Task TheSessionIsToldWhatIsOnScreen()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", SampleFiles.Workbook(2_000, 50)));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.Session.Status.HasReadAll);

        // A formula that reads itself is a mark, and with one something is said of the cells in view alone.
        var reply = await tab.Session.EditAsync(Nth(0), editor => editor.SetFormula(Nth(0), new CellRef(0, 2), "C1+1"));
        Assert.True(reply.Outcome.IsDone);
        await WaitAsync(() => tab.Session.Scene(Nth(0))!.Facts.Marks.Count > 0);
        await WaitAsync(() => ReferenceEquals(tab.Session.Scene(Nth(0)), tab.View.Cells.Scene));
        var facts = tab.View.Cells.Scene!.Facts;
        Assert.True(facts.Area.Contains(new CellRef(5, 1)) && !facts.Area.Contains(new CellRef(1_990, 1)));

        // After a scroll of those that are in view then, and on another sheet of its cells.
        Layout(window);
        tab.View.Cells.GoTo(new CellRange(new CellRef(1_990, 1), new CellRef(1_990, 1)));
        await WaitAsync(() => tab.Session.Scene(Nth(0))!.Facts.Area.Contains(new CellRef(1_990, 1)));
        Assert.False(tab.Session.Scene(Nth(1))!.Facts.Area.Contains(new CellRef(5, 1)));
        tab.ShowSheet(Nth(1));
        await WaitAsync(() => tab.Session.Scene(Nth(1))!.Facts.Area.Contains(new CellRef(5, 1)));
    }

    private sealed class Stop(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }
}
