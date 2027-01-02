using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Distribution.About;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.SheetsApp.Tests.Bars;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests;

/// <summary>What the start of the app does not do: nothing of a feature exists before it is used.</summary>
public sealed class StartupTests
{
    [AvaloniaFact]
    public async Task StartupCreatesNoAboutSettingsOrPaneWork()
    {
        var reads = 0;
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.NewFile("a.xlsx"));
        fixture.BeforeShow = window =>
        {
            window.NoticesSource = () =>
            {
                reads++;
                return string.Empty;
            };

            // Before the window is on screen the recent list is not read, so Start has not made its table.
            Assert.Null(window.Start.Recent);
            Assert.Equal(0, window.Start.FilesBuildCount);
        };
        var window = fixture.Show();
        await WaitAsync(() => window.Start.Recent is not null);
        HideAndLayOut(window);

        Assert.Equal(0, reads);
        Assert.Null(window.Host.ActiveDialog);
        Assert.Equal((null, null, null), (window.Frame.LeftPane, window.Navigator, window.NavigatorHost.Content));
        Assert.Null(window.Frame.RightPane);
        Assert.Null(window.Status.ZoomMenu);
    }

    // The fonts are the dearest of it: they are looked for when the first file has something to draw.
    [AvaloniaFact]
    public async Task StartupCreatesNoDocumentWork()
    {
        using var fixture = new WindowFixture();
        fixture.SeedRecent(fixture.NewFile("a.xlsx"));
        var opened = 0;
        fixture.BeforeShow = window =>
        {
            var opener = window.Flow.Opener;
            window.Flow.Opener = (path, isCsv, csv, token) =>
            {
                opened++;
                Assert.False(window.HasShaper);
                return opener(path, isCsv, csv, token);
            };
        };
        var window = fixture.Show();
        await WaitAsync(() => window.Start.Recent is not null);
        HideAndLayOut(window);
        Assert.Equal((0, false, 0, null), (opened, window.HasShaper, window.Workspace.Tabs.Count, window.DocumentPane.Content));

        await window.OpenFilesAsync([Path.Combine(fixture.Folder, "gone.xlsx"), fixture.NewFile("not.ods", SampleFiles.OpenDocument)]);
        Assert.Equal((0, false), (opened, window.HasShaper));
        await window.OpenFilesAsync([fixture.NewFile("b.csv")]);
        Assert.Equal((1, true), (opened, window.HasShaper));
    }

    // Looking at cells, moving and scrolling makes nothing of what typing needs. The first character makes it.
    [AvaloniaFact]
    public async Task StartupCreatesNoEditorWork()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => tab.View.Cells.Scene is { Sheet.IsComplete: true } && tab.View.Cells.IsFocused);
        window.CaptureRenderedFrame()?.Dispose();
        foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.Enter, PhysicalKey.Tab, PhysicalKey.PageDown, PhysicalKey.Escape })
        {
            Press(window, key);
        }

        window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal((null, null, null, null), (tab.EntriesIfMade, tab.View.Cells.EntryBox, tab.View.Cells.Note, window.Status.Message));
        Assert.Null(window.Clips);

        window.KeyTextInput("1");
        Pump();
        Assert.Equal(("1", "1"), (tab.EntriesIfMade?.Edit?.Text, tab.View.Cells.EntryBox?.Text));
    }

    // Clicks and keys on the tabs make no box for a name, no menu and no line of a drag.
    [AvaloniaFact]
    public async Task NothingThatChangesTheSheetsIsMadeBeforeItIsUsed()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        var strip = tabs.Strip;
        tabs.Window.CaptureRenderedFrame()?.Dispose();
        Assert.Equal((null, null, false, null), (strip.NameBox, strip.Menu, strip.HasDrag, strip.DropLine));
        Assert.Empty(strip.GetVisualDescendants().OfType<TextBox>());

        tabs.TabOf("One").Focus(NavigationMethod.Tab);
        Press(tabs.Window, PhysicalKey.ArrowRight);
        Press(tabs.Window, PhysicalKey.Enter);
        tabs.Click(tabs.TabOf("One"));
        Assert.Equal((null, null, null), (strip.NameBox, strip.Menu, strip.DropLine));
        Assert.Null(tabs.Sheet.Tab.EntriesIfMade);

        tabs.Click(tabs.TabOf("Two"), MouseButton.Right);
        Assert.NotNull(strip.Menu);
        Press(tabs.Window, PhysicalKey.Escape);
        tabs.Rename("Two");
        Assert.NotNull(strip.NameBox);
    }

    // The bars above the cells: a workbook with nothing to say has none, and the one of a text file is empty until its cells were drawn.
    [AvaloniaFact]
    public async Task NoBarIsMadeBeforeAFileNeedsIt()
    {
        using var fixture = new WindowFixture();
        var emptyBars = 0;
        fixture.BeforeShow = window => window.Workspace.ActiveChanged += () => emptyBars += window.Workspace.Active?.View.FixBar is FixBar { Separators: null } ? 1 : 0;
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"));
        window.CaptureRenderedFrame()?.Dispose();
        Pump();
        Assert.Equal((null, null, 0), (window.Workspace.Active!.View.FixBar, window.Workspace.Active.View.Notes, emptyBars));

        await window.OpenFilesAsync([fixture.NewFile("b.csv")]);
        Assert.Equal(1, emptyBars);
        Assert.Null(window.Workspace.Active!.View.Notes);
    }

    // A check needs the update flow or an HTTP client: the compiled app names neither (the About card of the same library shows that the reading works), and the window has no place for its result.
    [AvaloniaFact]
    public async Task TheWindowNeverChecksForUpdates()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await WaitAsync(() => window.Start.Recent is not null);
        HideAndLayOut(window);
        Assert.Null(window.Bar.Trailing);

        using var app = new PEReader(File.OpenRead(typeof(SheetsWindow).Assembly.Location));
        var metadata = app.GetMetadataReader();
        var used = metadata.TypeReferences
            .Select(metadata.GetTypeReference)
            .Select(t => $"{metadata.GetString(t.Namespace)}.{metadata.GetString(t.Name)}")
            .ToList();
        Assert.Contains(typeof(AboutCard).FullName, used);
        Assert.DoesNotContain(used, t => t.StartsWith("Raffica.Distribution.Updating.", StringComparison.Ordinal) || t.StartsWith("System.Net.", StringComparison.Ordinal));
    }

    // A start with files: the parts that belong to a file are there, and what the user has to ask for is not.
    [AvaloniaFact]
    public async Task StartupCreatesNoNavigatorStatisticsLinkOrPickerWork()
    {
        using var fixture = new WindowFixture();
        var (stats, dialogs) = (0, 0);
        fixture.BeforeShow = window =>
        {
            var calculate = window.CalculateStats;
            window.CalculateStats = (sheet, selection, token) =>
            {
                Interlocked.Increment(ref stats);
                return calculate(sheet, selection, token);
            };
            window.FilePicker = _ =>
            {
                dialogs++;
                return Task.FromResult<IReadOnlyList<string>>([]);
            };
        };
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx"), fixture.NewFile("b.csv"));
        await WaitAsync(() => window.Start.Recent is not null && window.Workspace.Tabs.All(t => !t.IsReading));
        window.CaptureRenderedFrame()?.Dispose();
        Layout(window);
        window.RefreshCommandStates();

        Assert.Equal((null, null, null), (window.Navigator, window.NavigatorHost.Content, window.Frame.LeftPane));
        Assert.Equal((0, 0, 0), (stats, window.ListReads, dialogs));
        Assert.Null(window.Host.ActiveDialog);
        Assert.Empty(fixture.Addresses);

        // The same probes see the work once it is asked for.
        window.Ribbon.OpenPicker(window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == SheetsCommandIds.CsvSeparator));
        window.RunCommand(SheetsCommandIds.SelectAll);
        window.RunCommand(SheetsCommandIds.Navigator);
        await WaitAsync(() => Volatile.Read(ref stats) > 0);
        Assert.NotEqual(0, window.ListReads);
        Assert.NotNull(window.Navigator);
    }

    // The band costs more than the first picture. It comes two frames behind it, so that the picture is on the screen by then.
    [AvaloniaFact]
    public async Task TheRibbonBandWaitsForTheFirstFrame()
    {
        using var fixture = new WindowFixture();
        var (timeouts, held) = (new List<TimeSpan>(), new List<bool>());
        fixture.BeforeShow = window =>
        {
            window.FirstCellsDrawn += () => window.RequestAnimationFrame(_ => Look(window));
            var later = window.RunLater;
            window.RunLater = (run, after) =>
            {
                if (run == window.Ribbon.ReleaseBand)
                {
                    timeouts.Add(after);
                    return new ManualResetEventSlim();
                }

                return later(run, after);
            };
        };
        var window = fixture.Show(deferRibbon: true, fixture.NewFile("a.xlsx"));
        await WaitAsync(() => held.Contains(false));

        // Each time ahead of the release, which was asked for in the same turn.
        Assert.True(held.Count > 2 && held[0] && held[1], string.Join(' ', held));
        Assert.NotEmpty(window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>());

        // Without a picture it comes too, a second after the place of the document.
        Assert.Equal([TimeSpan.FromSeconds(1)], timeouts);

        void Look(SheetsWindow shown)
        {
            held.Add(shown.Ribbon.IsBandHeld);
            shown.RequestAnimationFrame(_ => Look(shown));
        }
    }

    [AvaloniaFact]
    public async Task TheHeldBandIsShownOnceTheDocumentHasBeenOnScreenForAMoment()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show(deferRibbon: true);
        await Task.Delay(1200, TestContext.Current.CancellationToken);
        Pump();
        Assert.True(window.Ribbon.IsBandHeld, "Start shows no band, so its time has not begun");

        HideAndLayOut(window);
        Assert.True(window.Ribbon.IsBandHeld);
        await WaitAsync(() => !window.Ribbon.IsBandHeld);
        Assert.NotEmpty(window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>());
    }

    // A band wider than the default window would be laid out in full on every start and then made again in the compact form.
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void EveryTabShowsItsFullBandInTheDefaultWindow(string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        PretendWorkbook(window);
        window.HideStart();
        Assert.Equal(1280, window.Width);
        foreach (var tab in window.Ribbon.Definition!.Tabs)
        {
            window.Ribbon.ActiveTab = tab;
            Layout(window);
            Assert.False(window.Ribbon.IsEffectivelyCompact, tab.Name);
        }
    }

    private static void HideAndLayOut(SheetsWindow window)
    {
        window.HideStart();
        Layout(window);
    }
}
