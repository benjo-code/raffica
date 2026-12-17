using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Panes;
using Raffica.WriteApp.Tests.Commands;
using Xunit;

namespace Raffica.WriteApp.Tests.Panes;

/// <summary>The shared pieces of the right-slot panes (Task 0 of milestone 4.6b): the disabled-with-reason rule, the lifecycle base class and the per-tab registry that the window dispatches through.</summary>
public sealed class RightSlotPaneTests
{
    private static async Task<(WriteWindow Window, WriteTab Tab)> OpenAsync(WindowFixture fixture, string name, WriteWindow? into = null)
    {
        var path = StyledDocx.Write(fixture.Folder, name, StyledDocx.Styles, "<w:r><w:t>one</w:t></w:r>");
        var window = into ?? fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        return (window, tab);
    }

    // A pane that only records what the lifecycle asks of it.
    private sealed class ProbePane : RightSlotPane
    {
        public ProbePane(WriteTab tab, bool followsNewEditors = false, bool start = true)
            : base(tab, TimeSpan.FromMilliseconds(30), followsNewEditors)
        {
            if (start)
            {
                Start();
            }
        }

        public int Follows { get; private set; }

        public int Unfollows { get; private set; }

        public int Shows { get; private set; }

        public int ControlUpdates { get; private set; }

        public int HiddenCalls { get; private set; }

        protected override void Follow()
        {
            Follows++;
        }

        protected override void Unfollow()
        {
            Unfollows++;
        }

        protected override void ShowNow()
        {
            Shows++;
        }

        protected override void UpdateControls()
        {
            ControlUpdates++;
        }

        protected override void OnHidden()
        {
            HiddenCalls++;
        }
    }

    private sealed class FakePane : IRightSlotPane
    {
        public event Action? SheetChanged
        {
            add { }
            remove { }
        }

        public int? Count => null;

        public Control? Footer => null;

        public int Disposed { get; private set; }

        public void Hidden()
        {
        }

        public void Shown()
        {
        }

        public void FocusContent()
        {
        }

        public void RequestRefresh()
        {
        }

        public void RefreshButtons()
        {
        }

        public void Dispose() => Disposed++;
    }

    private sealed class OtherFakePane : IRightSlotPane
    {
        public event Action? SheetChanged
        {
            add { }
            remove { }
        }

        public int? Count => null;

        public Control? Footer => null;

        public void Hidden()
        {
        }

        public void Shown()
        {
        }

        public void FocusContent()
        {
        }

        public void RequestRefresh()
        {
        }

        public void RefreshButtons()
        {
        }

        public void Dispose()
        {
        }
    }

    // ---- DisabledReason ----

    [AvaloniaFact]
    public void AReasonDisablesTheControlAndShowsItOnTheMouseAndToAssistiveTechnology()
    {
        var button = new Button();
        DisabledReason.Apply(button, "Select a row first.");

        Assert.False(button.IsEnabled);
        Assert.Equal("Select a row first.", ToolTip.GetTip(button));
        Assert.True(ToolTip.GetShowOnDisabled(button));
        Assert.Equal("Select a row first.", AutomationProperties.GetHelpText(button));
    }

    [AvaloniaFact]
    public void NoReasonEnablesTheControlAndClearsTheTipAndTheHelp()
    {
        var button = new Button();
        DisabledReason.Apply(button, "Why not.");
        DisabledReason.Apply(button, null);

        Assert.True(button.IsEnabled);
        Assert.Null(ToolTip.GetTip(button));
        Assert.True(ToolTip.GetShowOnDisabled(button));
        Assert.Equal(string.Empty, AutomationProperties.GetHelpText(button));
    }

    [AvaloniaFact]
    public void ADisabledControlWithoutAReasonStaysDisabled()
    {
        var button = new Button();
        DisabledReason.Apply(button, false, null);

        Assert.False(button.IsEnabled);
        Assert.Null(ToolTip.GetTip(button));
        Assert.Equal(string.Empty, AutomationProperties.GetHelpText(button));

        DisabledReason.Apply(button, true, null);
        Assert.True(button.IsEnabled);
    }

    // ---- RightSlotPane ----

    [AvaloniaFact]
    public async Task StartFollowsAndShowsOnce()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");

        using var pane = new ProbePane(tab);

        Assert.Equal(1, pane.Follows);
        Assert.Equal(1, pane.Shows);
        Assert.Equal(1, pane.RefreshCount);
        Assert.False(pane.Refresh.TimerCreated);
    }

    [AvaloniaFact]
    public async Task ARequestWaitsForThePauseAndFlushRunsIt()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        using var pane = new ProbePane(tab);

        pane.RequestRefresh();
        pane.RequestRefresh();
        Assert.True(pane.Refresh.IsPending);
        Assert.Equal(1, pane.Shows);

        pane.Refresh.Flush();
        Assert.Equal(2, pane.Shows);
        Assert.Equal(2, pane.RefreshCount);
    }

    [AvaloniaFact]
    public async Task HiddenLetsGoDropsTheWaitingRefreshAndReadsNothing()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        using var pane = new ProbePane(tab);
        pane.RequestRefresh();

        pane.Hidden();

        Assert.Equal(1, pane.Unfollows);
        Assert.Equal(1, pane.HiddenCalls);
        Assert.False(pane.Refresh.IsPending);

        pane.RequestRefresh();
        pane.RefreshButtons();
        pane.Refresh.Flush();
        Assert.False(pane.Refresh.IsPending);
        Assert.Equal(0, pane.ControlUpdates);
        Assert.Equal(1, pane.Shows);

        pane.Hidden();
        Assert.Equal(1, pane.Unfollows);
        Assert.Equal(1, pane.HiddenCalls);
    }

    [AvaloniaFact]
    public async Task ShownFollowsAgainAndReadsOnce()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        using var pane = new ProbePane(tab);

        pane.Shown();
        Assert.Equal(1, pane.Follows);
        Assert.Equal(1, pane.Shows);

        pane.Hidden();
        pane.Shown();
        Assert.Equal(2, pane.Follows);
        Assert.Equal(2, pane.Shows);
    }

    [AvaloniaFact]
    public async Task RefreshButtonsAsksTheControlsOnlyWhileLive()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        var pane = new ProbePane(tab);

        pane.RefreshButtons();
        Assert.Equal(1, pane.ControlUpdates);

        pane.Dispose();
        pane.RefreshButtons();
        pane.RequestRefresh();
        Assert.Equal(1, pane.ControlUpdates);
        Assert.False(pane.Refresh.IsPending);
    }

    [AvaloniaFact]
    public async Task DisposeLetsGoOnceAndStopsTheTimer()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        var pane = new ProbePane(tab);
        pane.RequestRefresh();

        pane.Dispose();
        pane.Dispose();

        Assert.True(pane.IsDisposed);
        Assert.Equal(1, pane.Unfollows);
        Assert.False(pane.Refresh.IsPending);

        pane.Shown();
        pane.Hidden();
        Assert.Equal(1, pane.Unfollows);
        Assert.Equal(1, pane.Follows);
    }

    // A pane whose constructor fails before Start (a missing string, say) must leave nothing hooked on the tab.
    private sealed class FailingPane : RightSlotPane
    {
        public FailingPane(WriteTab tab, int[] calls)
            : base(tab, TimeSpan.FromMilliseconds(30), followsNewEditors: true)
        {
            Calls = calls;
            throw new InvalidOperationException("the content could not be built");
        }

        private int[] Calls { get; }

        protected override void Follow() => Calls[0]++;

        protected override void Unfollow() => Calls[1]++;

        protected override void ShowNow() => Calls[2]++;

        protected override void UpdateControls() => Calls[3]++;
    }

    // A pane whose first read fails inside Start must not stay hooked either.
    private sealed class FailingFirstReadPane : RightSlotPane
    {
        private readonly int[] _calls;

        public FailingFirstReadPane(WriteTab tab, int[] calls)
            : base(tab, TimeSpan.FromMilliseconds(30), followsNewEditors: true)
        {
            _calls = calls;
            Start();
        }

        protected override void Follow() => _calls[0]++;

        protected override void Unfollow() => _calls[1]++;

        protected override void ShowNow() => throw new InvalidOperationException("the first read failed");

        protected override void UpdateControls() => _calls[3]++;
    }

    [AvaloniaFact]
    public async Task APaneWhoseFirstReadFailsInStartLeavesNothingHookedOnTheTab()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, "doc.docx");
        _ = await OpenAsync(fixture, "second.docx", window);
        var calls = new int[4];

        Assert.Throws<InvalidOperationException>(() => new FailingFirstReadPane(tab, calls));
        var followed = calls[0];
        var unfollowed = calls[1];

        _ = tab.EnsureEditor();
        window.Workspace.Close(tab);
        WindowFixture.Pump();

        Assert.Equal(followed, calls[0]);
        Assert.Equal(unfollowed, calls[1]);
    }

    [AvaloniaFact]
    public async Task APaneThatFailsBeforeStartLeavesNothingOnTheTab()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, "doc.docx");
        _ = await OpenAsync(fixture, "second.docx", window);
        var calls = new int[4];

        Assert.Throws<InvalidOperationException>(() => new FailingPane(tab, calls));

        _ = tab.EnsureEditor();
        window.Workspace.Close(tab);
        WindowFixture.Pump();

        Assert.Equal([0, 0, 0, 0], calls);
    }

    [AvaloniaFact]
    public async Task ThePaneGoesWithItsTab()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, "first.docx");
        _ = await OpenAsync(fixture, "second.docx", window);
        var pane = new ProbePane(first);

        window.Workspace.Close(first);
        WindowFixture.Pump();

        Assert.True(pane.IsDisposed);
        Assert.Equal(1, pane.Unfollows);
    }

    [AvaloniaFact]
    public async Task AnEditorMadeLaterIsFollowedOnlyByAPaneThatAsksForIt()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        using var following = new ProbePane(tab, followsNewEditors: true);
        using var deaf = new ProbePane(tab);
        Assert.Null(tab.Editor);

        _ = tab.EnsureEditor();

        Assert.Equal(2, following.Follows);
        Assert.True(following.Refresh.IsPending);
        Assert.Equal(1, deaf.Follows);
        Assert.False(deaf.Refresh.IsPending);
    }

    [AvaloniaFact]
    public async Task AHiddenPaneIgnoresANewEditorAndADisposedPaneLeavesTheEvent()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        using var hidden = new ProbePane(tab, followsNewEditors: true);
        var disposed = new ProbePane(tab, followsNewEditors: true);
        hidden.Hidden();
        disposed.Dispose();

        _ = tab.EnsureEditor();

        Assert.Equal(1, hidden.Follows);
        Assert.Equal(1, disposed.Follows);
        Assert.False(hidden.Refresh.IsPending);
    }

    // ---- RightPaneRegistry ----

    [AvaloniaFact]
    public async Task APaneIsMadeOnFirstUseOncePerTab()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, "first.docx");
        var (_, second) = await OpenAsync(fixture, "second.docx", window);
        var made = new List<WriteTab>();
        var registry = new RightPaneRegistry();
        registry.Register(RightPane.Sections, () => "Sections", tab =>
        {
            made.Add(tab);
            return new FakePane();
        });

        Assert.Empty(made);
        Assert.Null(registry.Find(RightPane.Sections, first));

        var pane = registry.PaneOf(RightPane.Sections, first);
        Assert.Same(pane, registry.PaneOf(RightPane.Sections, first));
        Assert.Same(pane, registry.Find(RightPane.Sections, first));
        Assert.NotSame(pane, registry.PaneOf(RightPane.Sections, second));
        Assert.Equal([first, second], made);
    }

    [AvaloniaFact]
    public async Task AFactoryThatThrowsLeavesNoPaneAndTheNextAskMakesAgain()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        var made = 0;
        var registry = new RightPaneRegistry();
        registry.Register(RightPane.Sections, () => "Sections", _ =>
        {
            made++;
            return made == 1 ? throw new InvalidOperationException("no pane yet") : new FakePane();
        });

        Assert.Throws<InvalidOperationException>(() => registry.PaneOf(RightPane.Sections, tab));
        Assert.Null(registry.Find(RightPane.Sections, tab));
        Assert.True(registry.Exists(RightPane.Sections));

        var pane = registry.PaneOf(RightPane.Sections, tab);
        Assert.Equal(2, made);
        Assert.Same(pane, registry.Find(RightPane.Sections, tab));
    }

    [AvaloniaFact]
    public async Task ForgetDisposesEveryPaneOfTheTabAndLeavesTheOthers()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, "first.docx");
        var (_, second) = await OpenAsync(fixture, "second.docx", window);
        var registry = new RightPaneRegistry();
        registry.Register(RightPane.Formatting, () => "Formatting", _ => new FakePane());
        registry.Register(RightPane.Revisions, () => "Revisions", _ => new FakePane());
        var a = (FakePane)registry.PaneOf(RightPane.Formatting, first);
        var b = (FakePane)registry.PaneOf(RightPane.Revisions, first);
        var kept = (FakePane)registry.PaneOf(RightPane.Formatting, second);

        registry.Forget(first);

        Assert.Equal(1, a.Disposed);
        Assert.Equal(1, b.Disposed);
        Assert.Equal(0, kept.Disposed);
        Assert.Null(registry.Find(RightPane.Formatting, first));
        Assert.Null(registry.Find(RightPane.Revisions, first));
        Assert.Same(kept, registry.Find(RightPane.Formatting, second));

        registry.Forget(first);
        Assert.Equal(1, a.Disposed);
    }

    [AvaloniaFact]
    public async Task ThePanesOfOneKindDoNotShareAnEntry()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        var registry = new RightPaneRegistry();
        registry.Register(RightPane.Formatting, () => "Formatting", _ => new FakePane());
        registry.Register(RightPane.Sections, () => "Sections", _ => new OtherFakePane());

        _ = registry.PaneOf(RightPane.Formatting, tab);

        Assert.Null(registry.Find(RightPane.Sections, tab));
        Assert.NotNull(registry.Find<FakePane>(RightPane.Formatting, tab));
        Assert.Null(registry.Find<OtherFakePane>(RightPane.Formatting, tab));
    }

    [AvaloniaFact]
    public async Task APaneThatIsNotRegisteredDoesNotExist()
    {
        using var fixture = new WindowFixture();
        var (_, tab) = await OpenAsync(fixture, "doc.docx");
        var registry = new RightPaneRegistry();
        registry.Register(RightPane.Formatting, () => "Formatting", _ => new FakePane());

        Assert.True(registry.Exists(RightPane.None));
        Assert.True(registry.Exists(RightPane.Formatting));
        Assert.False(registry.Exists(RightPane.Comments));
        Assert.Throws<NotSupportedException>(() => registry.PaneOf(RightPane.Comments, tab));
        Assert.Throws<NotSupportedException>(() => registry.PaneOf(RightPane.None, tab));
        Assert.Null(registry.Find(RightPane.Comments, tab));
        Assert.Null(registry.Find(RightPane.None, tab));
        Assert.Null(registry.TitleOf(RightPane.Comments));
    }

    [AvaloniaFact]
    public void TheTitleIsReadWhenAsked()
    {
        var registry = new RightPaneRegistry();
        var title = "first";
        registry.Register(RightPane.Sections, () => title, _ => new FakePane());

        Assert.Equal("first", registry.TitleOf(RightPane.Sections));
        title = "second";
        Assert.Equal("second", registry.TitleOf(RightPane.Sections));
    }
}
