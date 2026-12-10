using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Documents;
using Xunit;
using static Raffica.WriteApp.Tests.Frame.WriteFrameHelpers;

namespace Raffica.WriteApp.Tests.Frame;

/// <summary>
/// Start while documents are open (call 2 of milestone 1.3.2): the File tab and the spine label show today's start view in the document slot; the tab row, the band, the panes, the
/// notification and the status bar leave, quick access hides and the chips stay with none current. Esc, a chip, Ctrl+Tab or an arriving document return.
/// </summary>
public sealed class WriteStartTests
{
    private static void AssertStart(WriteWindow window, int documents)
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

    private static void AssertDocument(WriteWindow window, WriteTab active)
    {
        Assert.False(window.IsStartShown);
        Assert.Same(window.DocumentPane, window.Frame.Document);
        Assert.Same(window.Ribbon.TabRow, window.Frame.TabRow);
        Assert.Same(window.Ribbon.Band, window.Frame.Band);
        Assert.Same(window.Status, window.Frame.StatusBar);
        Assert.True(window.Bar.ShowQuickAccess);
        Assert.Same(active, window.Workspace.Active);
        Assert.Same(active.Tab, window.Bar.Tabs.Selected);
    }

    private static void PressKey(WriteWindow window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        WindowFixture.Pump();
    }

    private static void ClickChip(WriteWindow window, WriteTab tab)
    {
        Layout(window);
        var at = CentreOf(window, ChipOf(window, tab));
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        WindowFixture.Pump();
    }

    [AvaloniaTheory]
    [InlineData("file")]
    [InlineData("spine")]
    public async Task FileAndTheSpineShowStart(string way)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        window.RunCommand(Raffica.Write.Commands.WriteCommandIds.Outline);
        Layout(window);
        Assert.NotNull(window.Frame.LeftPane);

        Click(way == "file" ? window.Ribbon.FileTab! : window.Bar.Spine);
        Layout(window);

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
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");

        window.ShowStart();
        PressKey(window, PhysicalKey.Escape);
        AssertDocument(window, tabs[1]);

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
        using var fixture = new WindowFixture();
        var arriving = fixture.Copy(WindowFixture.Poi, "arriving.docx");
        var window = fixture.Show();
        var first = (await OpenCopiesAsync(fixture, window, "a.docx"))[0];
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
                Click(window.Bar.Tabs.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_New"));
                break;
            default:
                // The document that is open already, opened again: it is selected, and Start gives way to it.
                await window.OpenFilesAsync([first.Path!]);
                break;
        }

        await WindowFixture.WaitAsync(() => !window.IsStartShown && window.Workspace.Active is { } active && (way == "open again" ? ReferenceEquals(active, first) : !ReferenceEquals(active, first)));
        AssertDocument(window, window.Workspace.Active!);
    }

    [AvaloniaFact]
    public async Task ClosingTheLastDocumentOnStartKeepsStart()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        window.ShowStart();

        // Closing a document while Start shows keeps Start, with no chip current.
        Click(ChipOf(window, tabs[1]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        AssertStart(window, 1);

        // Closing the last one keeps Start, now without chips.
        Click(ChipOf(window, tabs[0]).GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close"));
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
        AssertStart(window, 0);
        Assert.False(window.IsStartShown);
    }

    [AvaloniaFact]
    public async Task CtrlTabOnStartReturns()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        window.ShowStart();

        PressKey(window, PhysicalKey.Tab, RawInputModifiers.Control);

        AssertDocument(window, tabs[0]);
    }
}
