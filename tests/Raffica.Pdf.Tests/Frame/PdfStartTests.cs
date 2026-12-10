using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Pdf.Annotating;
using Raffica.Pdf.Documents;
using Raffica.Pdf.Panes;
using Raffica.Pdf.Tests.Redacting;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.Pdf.Tests.Frame.PdfFrameHelpers;

namespace Raffica.Pdf.Tests.Frame;

/// <summary>
/// Start while documents are open (call 2 of milestone 1.3.2), as in Write: the File tab and the spine label show today's start view in the document slot; the tab row, the band, the panes,
/// the notification and the status bar leave, quick access hides and the chips stay with none current. Esc, a chip, Ctrl+Tab or an arriving document return; a mode of the document waits behind Start.
/// </summary>
public sealed class PdfStartTests
{
    private static void AssertStart(PdfWindow window, int documents)
    {
        Assert.True(window.IsStartShown || documents == 0);
        Assert.Same(window.Start, window.Frame.Document);
        Assert.Null(window.Frame.TabRow);
        Assert.Null(window.Frame.Band);
        Assert.Null(window.Frame.StatusBar);
        Assert.Null(window.Frame.Notification);
        Assert.Null(window.Frame.LeftPane);
        Assert.Null(window.Frame.RightPane);
        Assert.False(window.Bar.ShowQuickAccess);
        Assert.Equal(documents, window.Bar.Tabs.Items.Count);
        Assert.Null(window.Bar.Tabs.Selected);
    }

    private static void AssertDocument(PdfWindow window, PdfTab active)
    {
        Assert.False(window.IsStartShown);
        Assert.Same(window.DocumentPane, window.Frame.Document);
        Assert.Same(window.Ribbon.TabRow, window.Frame.TabRow);
        Assert.Same(window.Ribbon.Band, window.Frame.Band);
        Assert.Same(window.Status, window.Frame.StatusBar);
        Assert.Same(window.NavigationPane, window.Frame.LeftPane);
        Assert.Same(window.CommentsPane, window.Frame.RightPane);
        Assert.True(window.Bar.ShowQuickAccess);
        Assert.Same(active, window.Workspace.Active);
        Assert.Same(active.Tab, window.Bar.Tabs.Selected);
        Assert.Same(window.ViewOf(active), window.DocumentPane.Content);
    }

    [AvaloniaTheory]
    [InlineData("file")]
    [InlineData("spine")]
    public async Task FileAndTheSpineShowStart(string way)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        window.ShowSearchBar();
        PdfRibbonLayoutTests.Layout(window);
        Assert.NotNull(window.ShownSearchBar);

        Click(way == "file" ? window.Ribbon.FileTab! : window.Bar.Spine);
        PdfRibbonLayoutTests.Layout(window);

        AssertStart(window, 2);
        Assert.True(window.Bar.Tabs.IsEffectivelyVisible);
        Assert.All(tabs, t => Assert.True(ChipOf(window, t).IsEffectivelyVisible));
        Assert.All(tabs, t => Assert.False(ChipOf(window, t).IsSelected));

        // The workspace keeps its active document behind Start; File and the spine do nothing while Start shows.
        Assert.Same(tabs[1], window.Workspace.Active);
        Click(window.Bar.Spine);
        AssertStart(window, 2);
    }

    [AvaloniaFact]
    public async Task EscOrAChipReturns()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");

        // The find bar and the pages pane leave with Start and come back with the document.
        window.ShowSearchBar();
        var bar = window.ShownSearchBar;
        Assert.NotNull(bar);
        window.ShowStart();
        AssertStart(window, 2);
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tabs[1]);
        Assert.Same(bar, window.ShownSearchBar);
        Assert.Same(window.SearchOf(tabs[1]), bar.Session);
        Assert.True(window.NavigationPane.IsOpen);
        window.CloseSearchBar();

        // A click on the chip that was current returns to it (no chip is current on Start, so any click is a choice).
        window.ShowStart();
        AssertStart(window, 2);
        ClickChip(window, tabs[1]);
        AssertDocument(window, tabs[1]);

        // A click on another chip returns to that document.
        window.ShowStart();
        ClickChip(window, tabs[0]);
        AssertDocument(window, tabs[0]);
    }

    [AvaloniaTheory]
    [InlineData("tile")]
    [InlineData("drop")]
    [InlineData("recent")]
    [InlineData("handover")]
    [InlineData("plus")]
    [InlineData("open again")]
    public async Task StartGivesWayToAnArrivingDocument(string way)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var arriving = Copy(fixture, "arriving.pdf");
        var first = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        window.ShowStart();
        AssertStart(window, 1);

        switch (way)
        {
            case "tile":
                window.FilePicker = () => Task.FromResult<IReadOnlyList<string>>([arriving]);
                Click(window.Start.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("start-tile")));
                break;
            case "drop":
                // A drop opens its files through OpenFilesAsync (OnDrop, OpenDroppedAsync).
                await window.OpenFilesAsync([arriving]);
                break;
            case "recent":
                _ = await window.OpenRecentAsync(new RecentFile(Path.GetFileName(arriving), Path.GetDirectoryName(arriving)!, DateTimeOffset.UtcNow));
                break;
            case "handover":
                await Task.Run(() => window.OnHandover([arriving]), TestContext.Current.CancellationToken);
                break;
            case "plus":
                // The PDF app has no new document: "+" opens a file (call 4).
                window.FilePicker = () => Task.FromResult<IReadOnlyList<string>>([arriving]);
                Click(Plus(window));
                break;
            default:
                // The document that is open already, opened again: it is selected, and Start gives way to it.
                await window.OpenFilesAsync([first.Path!]);
                break;
        }

        await ViewFixture.WaitAsync(() => !window.IsStartShown && window.Workspace.Active is { } active && (way == "open again" ? ReferenceEquals(active, first) : !ReferenceEquals(active, first)));
        AssertDocument(window, window.Workspace.Active!);
    }

    [AvaloniaFact]
    public async Task ClosingTheLastDocumentOnStartKeepsStart()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        window.ShowStart();

        // Closing a document while Start shows keeps Start, with no chip current.
        Click(ChipOf(window, tabs[1]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        AssertStart(window, 1);

        // Closing the last one keeps Start, now without chips.
        Click(ChipOf(window, tabs[0]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
        AssertStart(window, 0);
        Assert.False(window.IsStartShown);
    }

    [AvaloniaFact]
    public async Task CtrlTabOnStartReturns()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        window.ShowStart();

        PressKey(window, PhysicalKey.Tab, RawInputModifiers.Control);

        AssertDocument(window, tabs[0]);
    }

    [AvaloniaFact]
    public async Task ACommandChosenFromTheSearchLeavesStartFirst()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf");
        window.ShowStart();

        // The command acts on the active document, so Start gives way to it (as in Write).
        window.ChooseFromSearch(window.CommandOf(Raffica.Pdf.Commands.PdfCommandIds.PagesPane)!);

        AssertDocument(window, tabs[0]);
    }

    // A result of the search that acts on the page view (go to page N, an outline entry) leaves Start first, so the page it goes to is the one that shows.
    [AvaloniaTheory]
    [InlineData("goto")]
    [InlineData("outline")]
    public async Task AResultOfTheSearchThatGoesToAPageLeavesStartFirst(string kind)
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = await window.Flow.OpenAsync(Copy(fixture, "o.pdf", "outline.pdf")) ?? throw new InvalidOperationException("o.pdf did not open");
        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true } && window.OutlineOf(tab)?.Flat is not null);
        var palette = window.TitleSearch.ExtraResults!;
        Assert.Equal(0, window.ViewOf(tab)!.CurrentPage);

        window.ShowStart();
        AssertStart(window, 1);
        var entry = kind == "goto"
            ? Assert.Single(palette("2"), e => e.Group == PdfStrings.PaletteGroupGoTo)
            : Assert.Single(palette("Abschnitt 1.1"), e => e.Group == PdfStrings.PaletteGroupOutline);
        entry.Run();
        ViewFixture.Pump();

        AssertDocument(window, tab);
        Assert.Equal(1, window.ViewOf(tab)!.CurrentPage);
    }

    [AvaloniaFact]
    public async Task StartWaitsForTheOrganizeMode()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        window.ToggleOrganize();
        await ViewFixture.WaitAsync(() => tab.OrganizeIfCreated is { IsActive: true });
        tab.Organize.Selection.Set(tab.Session.Document!.PageCount, [0]);
        Assert.True(tab.Organize.Rotate(90).IsDone);
        var plan = tab.Organize.Plan;
        var version = tab.Organize.Version;
        Assert.False(plan.IsIdentity);

        // Start shown during a plan keeps the plan: nothing ends, applies or discards it, and no card asks.
        Click(window.Ribbon.FileTab!);
        AssertStart(window, 1);
        Assert.Null(window.Host.ActiveDialog);
        Assert.True(tab.OrganizeIfCreated!.IsActive);
        Assert.Same(plan, tab.Organize.Plan);
        Assert.Equal(version, tab.Organize.Version);

        // Returning shows it unchanged: the organize list in the pages pane.
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tab);
        Assert.True(tab.Organize.IsActive);
        Assert.Same(plan, tab.Organize.Plan);
        Assert.Equal(version, tab.Organize.Version);
        Assert.NotNull(Assert.IsType<PagesPane>(window.NavigationPane.Content).Organize);
        Assert.True(window.NavigationPane.IsOpen);
    }

    [AvaloniaFact]
    public async Task StartWaitsForTheRedactMode()
    {
        using var rig = await RedactUiRig.OpenAsync("redact-covered.pdf");
        var window = rig.Window;
        await rig.EnterModeAsync();
        Assert.True(await rig.MarkTermAsync("Zephyrstraße 17") > 0);
        var plan = rig.Session.Plan;
        var version = rig.Session.Version;

        // Start shown during a redaction plan keeps the plan; the pane of the mode leaves with the right slot.
        Click(window.Bar.Spine);
        AssertStart(window, 1);
        Assert.Null(window.Host.ActiveDialog);
        Assert.True(rig.Session.IsActive);
        Assert.Same(plan, rig.Session.Plan);
        Assert.Equal(version, rig.Session.Version);

        // Returning shows the plan unchanged in the pane of the mode.
        ClickChip(window, rig.Tab);
        AssertDocument(window, rig.Tab);
        Assert.True(rig.Session.IsActive);
        Assert.Same(plan, rig.Session.Plan);
        Assert.Equal(version, rig.Session.Version);
        Assert.True(window.CommentsPane.IsOpen);
        Assert.Same(window.RedactOf(rig.Tab)!.Pane, window.CommentsPane.Content);
    }

    [AvaloniaFact]
    public async Task StartKeepsTheAnnotateTool()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tab = (await OpenCopiesAsync(fixture, "a.pdf"))[0];
        window.Tools.Choose(AnnotateTool.Highlight);
        Assert.Equal(AnnotateTool.Highlight, window.Tools.Tool);

        // Esc on Start returns to the document; it does not end the tool (Esc ends the tool only from the document).
        window.ShowStart();
        Assert.Equal(AnnotateTool.Highlight, window.Tools.Tool);
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tab);
        Assert.Equal(AnnotateTool.Highlight, window.Tools.Tool);
    }
}
