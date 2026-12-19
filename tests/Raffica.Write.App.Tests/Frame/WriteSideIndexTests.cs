using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;
using Raffica.WriteApp.Tests.Commands;
using Raffica.WriteApp.Tests.Panes;
using Xunit;
using static Raffica.WriteApp.Tests.Frame.WriteFrameHelpers;

namespace Raffica.WriteApp.Tests.Frame;

/// <summary>
/// The side indexes of the Write window (B1 spec 5.7) and the panes they open: one tab per pane command, current while its pane is open; the header of a pane counts and closes, and the
/// footer holds the commands of the selection. Closing a pane by its tab, its header or its command gives the keyboard to the document.
/// </summary>
public sealed class WriteSideIndexTests
{
    private static readonly string[] s_left = [WriteCommandIds.Outline];
    private static readonly string[] s_right = [WriteCommandIds.CommentPane, WriteCommandIds.RevisionsPane, WriteCommandIds.SectionsPane, WriteCommandIds.FormattingPane];

    private static string P(string text, string? style = null) => OutlinePaneTests.P(text, style);

    private static string Ins(int id, string text) => $"<w:p><w:ins w:id=\"{id}\" w:author=\"Ann\"><w:r><w:t>{text}</w:t></w:r></w:ins></w:p>";

    // Three headings, two tracked changes and two sections.
    private static string Sample(WindowFixture fixture) => OutlinePaneTests.WriteDocx(
        fixture.Folder,
        "sample.docx",
        P("One", "Chapter") + P("Two", "SubChapter") + P("Three", "Chapter") + Ins(1, "first") + Ins(2, "second")
        + "<w:p><w:pPr><w:sectPr/></w:pPr><w:r><w:t>end of the section</w:t></w:r></w:p>" + P("Last") + "<w:sectPr/>");

    private static async Task<(WriteWindow Window, WriteTab Tab)> OpenAsync(WindowFixture fixture, string? path = null)
    {
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path ?? Sample(fixture))).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true, IsLayoutComplete: true } && tab.Runner.FullModelReady);
        await WindowFixture.AtRestAsync(window);
        Layout(window);
        return (window, tab);
    }

    private static CommandDefinition Command(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).First(c => c.Id == id);

    private static SideTab TabOf(WriteWindow window, string id) =>
        ((Visual)window.LeftIndex).GetVisualDescendants().Concat(window.RightIndex.GetVisualDescendants()).OfType<SideTab>()
            .Single(t => ReferenceEquals(t.Definition.Command, Command(window, id)));

    private static void Press(WriteWindow window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        WindowFixture.Pump();
    }

    private static void ClickTab(WriteWindow window, string id) => PointerClick(window, TabOf(window, id));

    private static Button CloseButton(Pane pane) => pane.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Close");

    [AvaloniaTheory]
    [InlineData("en", "Outline", "Comments", "Changes", "Sections", "Formatting")]
    [InlineData("de", "Gliederung", "Kommentare", "Änderungen", "Abschnitte", "Formatierung")]
    public async Task TheTabsAreTheTable(string language, params string[] names) => await InLanguageAsync(language, async () =>
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture);

        Assert.Equal(PaneSide.Left, window.LeftIndex.Side);
        Assert.Equal(PaneSide.Right, window.RightIndex.Side);
        Assert.Same(window.LeftIndex, window.Frame.LeftIndex);
        Assert.Same(window.RightIndex, window.Frame.RightIndex);
        Assert.Equal(s_left, window.LeftIndex.Tabs.Select(t => t.Command.Id));
        Assert.Equal(s_right, window.RightIndex.Tabs.Select(t => t.Command.Id));
        Assert.Equal(names, window.LeftIndex.Tabs.Concat(window.RightIndex.Tabs).Select(t => t.Label));

        foreach (var id in s_left.Concat(s_right))
        {
            var command = Command(window, id);
            var tab = TabOf(window, id);
            Assert.Equal(command.IconKey, tab.Definition.IconKey);
            Assert.True(tab.IsEnabled, id);
            Assert.False(tab.IsCurrent, id);
            Assert.False(command.IsChecked, id);

            // The command, run from anywhere, makes the tab current; run again it does not.
            Assert.True(window.RunCommand(id), id);
            Assert.True(command.IsChecked, id);
            Assert.True(tab.IsCurrent, id);
            Assert.True(window.RunCommand(id), id);
            Assert.False(tab.IsCurrent, id);
        }
    });

    [AvaloniaFact]
    public async Task ATabOfADisabledCommandIsOffAndSaysWhy()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (_, tab) = (window, Assert.IsType<Opened>(await window.Flow.OpenAsync(Sample(fixture))).Tab);
        Layout(window);

        // Every pane command needs a document only: with one open each tab is on, and a tab is off exactly when its command is.
        foreach (var id in s_left.Concat(s_right))
        {
            Assert.Equal(Command(window, id).IsEnabled, TabOf(window, id).IsEnabled);
        }

        // With a document open the outline is the one pane the rules can hold back; its tab is off then and says why.
        var off = WriteRibbon.Create(new Dictionary<string, Action>(), new WriteCommandRules(() => true, () => 1, outlineAvailable: () => false))
            .Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).First(c => c.Id == WriteCommandIds.Outline);
        var tabs = window.LeftIndex.Tabs;
        window.LeftIndex.Tabs = [new SideTabDefinition(WriteStrings.PaneOutline, off.IconKey, off)];
        Layout(window);
        var outline = window.LeftIndex.GetVisualDescendants().OfType<SideTab>().Single();
        Assert.False(outline.IsEnabled);
        var tip = Assert.IsType<Raffica.Shell.Controls.TooltipContent>(ToolTip.GetTip(outline));
        Assert.Equal(WriteStrings.PaneOutline, tip.Title);
        Assert.Equal(WriteStrings.ReasonOutlineSoon, tip.Description);
        Assert.True(ToolTip.GetShowOnDisabled(outline));
        window.LeftIndex.Tabs = tabs;
        Layout(window);

        // The tabs leave the frame with the last document.
        window.Workspace.Close(tab);
        WindowFixture.Pump();
        Assert.All(s_left.Concat(s_right), id => Assert.False(Command(window, id).IsEnabled));
        Assert.Null(window.Frame.LeftIndex);
        Assert.Null(window.Frame.RightIndex);
    }

    [AvaloniaFact]
    public async Task TheCurrentTabClosesItsPane()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);

        foreach (var id in s_left.Concat(s_right))
        {
            var host = id == WriteCommandIds.Outline ? window.OutlineHost : window.FormattingHost;
            ClickTab(window, id);
            Assert.True(TabOf(window, id).IsCurrent, id);
            Assert.True(host.IsOpen, id);
            Assert.True(host.IsKeyboardFocusWithin, $"{id}: the pane has the keyboard");

            ClickTab(window, id);
            await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
            Assert.False(TabOf(window, id).IsCurrent, id);
            Assert.False(host.IsOpen, id);
        }

        Assert.Same(tab, window.Workspace.Active);
    }

    [AvaloniaFact]
    public async Task OneTabOpensAnotherPaneOnItsSide()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);
        ClickTab(window, WriteCommandIds.Outline);
        ClickTab(window, WriteCommandIds.CommentPane);
        Assert.Same(window.CommentsOf(tab), window.FormattingHost.Content);

        ClickTab(window, WriteCommandIds.SectionsPane);

        Assert.Same(window.SectionsOf(tab), window.FormattingHost.Content);
        Assert.False(TabOf(window, WriteCommandIds.CommentPane).IsCurrent);
        Assert.True(TabOf(window, WriteCommandIds.SectionsPane).IsCurrent);

        // The other side keeps its pane.
        Assert.True(window.IsOutlineOpen);
        Assert.True(TabOf(window, WriteCommandIds.Outline).IsCurrent);
    }

    [AvaloniaFact]
    public async Task ThePaneHeadersCountAndClose()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);
        var view = window.ActiveView!;
        var session = tab.EnsureEditor();
        var paragraph = (Paragraph)tab.Docx.Model.Body.Blocks[0];
        session.SetSelection(new TextRange(new TextPosition(StoryRef.Body, paragraph, 0), new TextPosition(StoryRef.Body, paragraph, 3)));
        Assert.NotNull(view.ApplyOperation(ed => ed.AddComment(session.Selection!.Value, "look here", new CommentAuthor("Ann", "A"))));
        WindowFixture.Pump();

        (string Id, int? Count, string Title)[] panes =
        [
            (WriteCommandIds.Outline, 3, "Outline"),
            (WriteCommandIds.CommentPane, 1, "Comments"),
            (WriteCommandIds.RevisionsPane, 2, "Changes"),
            (WriteCommandIds.SectionsPane, 2, "Sections"),
            (WriteCommandIds.FormattingPane, null, "Formatting"),
        ];
        foreach (var (id, count, title) in panes)
        {
            ClickTab(window, id);
            var host = id == WriteCommandIds.Outline ? window.OutlineHost : window.FormattingHost;
            Assert.Equal(title, host.Title);
            Assert.Equal(count, host.Count);
            Assert.Same(Command(window, id), host.CloseCommand);

            // The close button runs the command of the pane, with the name of the pane, and gives the keyboard to the document.
            var close = CloseButton(host);
            Assert.Equal(ShellStrings.PaneClose(title), AutomationProperties.GetName(close));
            Click(close);
            Assert.False(host.IsOpen, id);
            Assert.False(Command(window, id).IsChecked, id);
            Assert.False(TabOf(window, id).IsCurrent, id);
            await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        }
    }

    [AvaloniaFact]
    public async Task TheOutlineFooterMovesHeadings()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);
        ClickTab(window, WriteCommandIds.Outline);
        var pane = window.OutlineOf(tab)!;

        // The reasons of the buttons are read from the editing session; before there is one the commands are offered.
        var at = new TextPosition(StoryRef.Body, (Paragraph)tab.Docx.Model.Body.Blocks[0], 0);
        tab.EnsureEditor().SetSelection(new TextRange(at, at));
        WindowFixture.Pump();
        pane.RefreshButtons();
        var footer = Assert.IsType<Control>(window.OutlineHost.Footer, exactMatch: false);
        Assert.Contains(footer.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == WriteStrings.OutlineFooterLabel && t.Classes.Contains("index-small"));
        string[] ids = [WriteCommandIds.MoveUp, WriteCommandIds.MoveDown, WriteCommandIds.Promote, WriteCommandIds.Demote];
        Assert.All(ids, id => Assert.True(footer.IsVisualAncestorOf(pane.ButtonOf(id)), id));
        Assert.All(ids, id => Assert.Equal(26, pane.ButtonOf(id).Bounds.Width));

        pane.List.SelectedIndex = 0;
        WindowFixture.Pump();
        Assert.True(pane.ButtonOf(WriteCommandIds.MoveDown).IsEnabled);
        Assert.False(pane.ButtonOf(WriteCommandIds.MoveUp).IsEnabled);
        Click(pane.ButtonOf(WriteCommandIds.MoveDown));
        pane.FlushRefresh();
        WindowFixture.Pump();
        Assert.Equal(["Three", "One", "Two"], pane.Entries.Select(e => e.Text));
    }

    [AvaloniaFact]
    public async Task LeavingStartBringsBackTheIndexesAndPanes()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);
        ClickTab(window, WriteCommandIds.Outline);
        ClickTab(window, WriteCommandIds.RevisionsPane);

        window.ShowStart();
        Layout(window);
        Assert.Null(window.Frame.LeftIndex);
        Assert.Null(window.Frame.RightIndex);
        Assert.Null(window.Frame.LeftPane);
        Assert.Null(window.Frame.RightPane);

        window.HideStart();
        Layout(window);
        Assert.Same(window.LeftIndex, window.Frame.LeftIndex);
        Assert.Same(window.RightIndex, window.Frame.RightIndex);
        Assert.True(window.LeftIndex.IsEffectivelyVisible);
        Assert.True(window.RightIndex.IsEffectivelyVisible);
        Assert.True(window.IsOutlineOpen);
        Assert.Same(window.OutlineOf(tab), window.OutlineHost.Content);
        Assert.Same(window.RevisionsOf(tab), window.FormattingHost.Content);
        Assert.True(TabOf(window, WriteCommandIds.Outline).IsCurrent);
        Assert.True(TabOf(window, WriteCommandIds.RevisionsPane).IsCurrent);
    }

    [AvaloniaFact]
    public async Task F6ReachesBothIndexesAndTheStatusBar()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture);
        ClickTab(window, WriteCommandIds.Outline);
        ClickTab(window, WriteCommandIds.SectionsPane);
        Assert.True(window.FormattingHost.IsKeyboardFocusWithin);

        // The walk begins after the pane that has the keyboard.
        (Control Stop, string Name)[] ring =
        [
            (window.RightIndex, ShellStrings.SideIndexRight),
            (window.Status, ShellStrings.PaneStatusBar),
            (window.LeftIndex, ShellStrings.SideIndexLeft),
            (window.OutlineHost, "Outline"),
            (window.DocumentPane, ShellStrings.PaneDocument),
            (window.FormattingHost, "Sections"),
        ];
        foreach (var (stop, name) in ring.Concat(ring))
        {
            Press(window, PhysicalKey.F6);
            Assert.True(stop.IsKeyboardFocusWithin, $"F6 reaches {name}");
            Assert.True(((IPaneStop)stop).IsPaneFocused, name);
            Assert.Equal(ShellStrings.FocusPane(name), window.Status.FocusPane);
        }

        // Backwards, and over a closed pane.
        Assert.True(window.RunCommand(WriteCommandIds.Outline));
        WindowFixture.Pump();
        Press(window, PhysicalKey.Escape);
        Assert.True(window.DocumentPane.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.Status.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.F6);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.F6);
        Assert.True(window.DocumentPane.IsKeyboardFocusWithin);
    }

    // A click in a pane is where F6 goes on, on a control that takes the keyboard and on the title of the pane that does not.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task F6GoesOnFromTheRightPaneThatWasClicked(bool onAControl)
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);
        ClickTab(window, WriteCommandIds.CommentPane);
        Assert.True(window.ActiveView!.Focus());
        var pane = window.FormattingHost;
        Control target = onAControl ? pane.GetVisualDescendants().OfType<CheckBox>().First(c => c.IsEffectivelyVisible) : pane.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Title");

        PointerClick(window, target);
        Assert.Equal(onAControl, pane.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.F6);
        Assert.True(window.RightIndex.IsKeyboardFocusWithin, $"{Focused(window)}");

        PointerClick(window, target);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.ActiveView.IsFocused, $"{Focused(window)}");
    }

    [AvaloniaFact]
    public async Task ThePlaceNamedByTheStatusBarFollowsAPaneOpenedAndClosedFromItsTab()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture);

        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.Enter);
        Layout(window);
        Assert.True(window.OutlineHost.IsKeyboardFocusWithin);
        Assert.Equal(ShellStrings.FocusPane("Outline"), window.Status.FocusPane);
        Assert.False(window.LeftIndex.IsPaneFocused);

        // Back to the tab and close: the document has the keyboard and the mark.
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.Enter);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        Assert.False(window.OutlineHost.IsOpen);
        Assert.Equal(ShellStrings.FocusPane(ShellStrings.PaneDocument), window.Status.FocusPane);
        Assert.True(window.DocumentPane.IsPaneFocused);
    }

    // A pane that opens is not laid out yet: the command forces no layout pass of the window (it cost 15 to 25 ms on the thesis) and the pane takes the keyboard in the next pass; a pane that is closed again
    // before that pass never takes it.
    [AvaloniaFact]
    public async Task APaneThatOpensTakesTheKeyboardInTheNextLayoutPassAndNotAfterItClosed()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture);

        window.ShowRightPane(RightPane.Comments);
        Assert.False(window.FormattingHost.IsKeyboardFocusWithin);
        Layout(window);
        Assert.True(window.FormattingHost.IsKeyboardFocusWithin);

        window.ShowRightPane(RightPane.None);
        Layout(window);
        window.ShowRightPane(RightPane.Comments);
        window.ShowRightPane(RightPane.None);
        Layout(window);
        Assert.False(window.FormattingHost.IsKeyboardFocusWithin);
    }

    // The page is asked to take the focus a turn after the pane closed: a control the user went to in that turn keeps it.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AControlTheUserGoesToRightAfterAPaneClosedKeepsTheKeyboard(bool byKeyboard)
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture);
        ClickTab(window, WriteCommandIds.SectionsPane);
        if (byKeyboard)
        {
            Press(window, PhysicalKey.F6);
            Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        }

        Assert.True(window.FormattingHost.IsKeyboardFocusWithin);
        var button = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().First(b => b.IsEffectivelyEnabled && b.IsEffectivelyVisible);

        Assert.True(window.RunCommand(WriteCommandIds.SectionsPane));
        Assert.False(window.FormattingHost.IsOpen);
        Assert.True(button.Focus(NavigationMethod.Tab));
        await Task.Delay(100);
        WindowFixture.Pump();

        Assert.True(button.IsFocused, "the keyboard went to " + Focused(window));
    }

    // The find box is the first control of the document while the find bar is open, so F6 goes there; a pane that closes gives the keyboard to the page all the same.
    [AvaloniaFact]
    public async Task APaneClosedWithTheFindBarOpenGivesTheKeyboardToThePage()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);
        Assert.True(window.RunCommand(WriteCommandIds.FindOpen));
        Layout(window);
        var box = window.ActiveFind!.Bar.FindBox;
        Assert.True(box.IsKeyboardFocusWithin);

        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.Enter);
        Layout(window);
        Assert.True(window.OutlineHost.IsKeyboardFocusWithin);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Press(window, PhysicalKey.Enter);
        Assert.False(window.OutlineHost.IsOpen);
        Assert.True(window.ActiveView!.IsFocused, $"{Focused(window)}");
        await Task.Delay(100);
        Layout(window);
        Assert.True(window.ActiveView.IsFocused, $"{Focused(window)}");
        Assert.True(window.DocumentPane.IsPaneFocused);

        window.KeyTextInput("x");
        WindowFixture.Pump();
        Assert.True(string.IsNullOrEmpty(box.Text));
        Assert.True(tab.IsDirty);

        // F6 itself still goes to the find box.
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Press(window, PhysicalKey.F6);
        Assert.True(box.IsKeyboardFocusWithin, $"{Focused(window)}");
    }

    private static Control Focused(WriteWindow window) => Assert.IsType<Control>(window.FocusManager!.GetFocusedElement(), exactMatch: false);

    private static bool HasRing(Control control) => control.Classes.Contains(":focus-visible");

    // A pane that a click opens takes the keyboard without the ring; the next key that moves the focus shows it. Opened with the keyboard, the ring is there at once.
    [AvaloniaTheory]
    [InlineData(WriteCommandIds.Outline)]
    [InlineData(WriteCommandIds.CommentPane)]
    [InlineData(WriteCommandIds.RevisionsPane)]
    [InlineData(WriteCommandIds.SectionsPane)]
    [InlineData(WriteCommandIds.FormattingPane)]
    public async Task APaneOpenedByAClickShowsNoRing(string id)
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture);
        var pane = s_left.Contains(id) ? window.OutlineHost : window.FormattingHost;

        ClickTab(window, id);
        await ReadAsync();
        Assert.False(HasRing(Focused(window)), Focused(window).ToString());
        Press(window, PhysicalKey.Tab);
        Assert.True(HasRing(Focused(window)), Focused(window).ToString());

        // With the keyboard: Enter on the tab, reached by F6 and the arrow keys.
        ClickTab(window, id);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        while (!TabOf(window, id).IsFocused)
        {
            Press(window, TabOf(window, id).FindAncestorOfType<SideIndex>()!.IsKeyboardFocusWithin ? PhysicalKey.ArrowDown : PhysicalKey.F6);
        }

        Press(window, PhysicalKey.Enter);
        Layout(window);
        await ReadAsync();
        Assert.True(HasRing(Focused(window)), Focused(window).ToString());

        async Task ReadAsync()
        {
            Assert.True(pane.IsOpen);
            if (window.OutlineOf(tab) is { } outline && s_left.Contains(id))
            {
                await outline.LoadTask;
                Layout(window);
            }

            Assert.True(pane.IsKeyboardFocusWithin);
        }
    }

    // The button of the ribbon, with the pointer and with Enter.
    [AvaloniaFact]
    public async Task TheRingFollowsTheWayAPaneWasOpenedElsewhere()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture);
        window.Ribbon.ActiveTab = window.Ribbon.Definition!.Tabs.Single(t => t.Letter == WriteRibbon.ViewLetter);
        Layout(window);
        var button = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Single(b => b.Definition.Id == WriteCommandIds.SectionsPane);
        PointerClick(window, button);
        Assert.True(window.FormattingHost.IsKeyboardFocusWithin);
        Assert.False(HasRing(Focused(window)));

        PointerClick(window, button);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        Assert.True(button.Focus(NavigationMethod.Tab));
        Press(window, PhysicalKey.Enter);
        Layout(window);
        Assert.True(window.FormattingHost.IsKeyboardFocusWithin);
        Assert.True(HasRing(Focused(window)));
    }

    [AvaloniaFact]
    public async Task ATabChangeFromAPaneGivesTheKeyboardToTheDocument()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture);
        var second = Assert.IsType<Opened>(await window.Flow.OpenAsync(fixture.Copy(WindowFixture.Poi, "b.docx"))).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        ClickTab(window, WriteCommandIds.Outline);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Press(window, PhysicalKey.F6);
        Assert.Equal(ShellStrings.FocusPane("Outline"), window.Status.FocusPane);
        Assert.True(window.OutlineHost.IsKeyboardFocusWithin);

        window.Workspace.Select(first);
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true } view && ReferenceEquals(view.Tab, first));

        Assert.False(window.OutlineHost.IsPaneFocused);
        Assert.NotEqual(ShellStrings.FocusPane("Outline"), window.Status.FocusPane);
        Assert.NotSame(second, window.Workspace.Active);
    }

    [AvaloniaTheory]
    [InlineData(WriteCommandIds.Outline)]
    [InlineData(WriteCommandIds.SectionsPane)]
    public async Task ATabChangeFromTheCloseButtonOfAPaneGivesTheKeyboardToTheDocument(string id)
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture);
        Assert.IsType<Opened>(await window.Flow.OpenAsync(fixture.Copy(WindowFixture.Poi, "b.docx")));
        await WindowFixture.AtRestAsync(window);
        ClickTab(window, id);
        var host = id == WriteCommandIds.Outline ? window.OutlineHost : window.FormattingHost;
        Assert.True(CloseButton(host).Focus(NavigationMethod.Tab));

        window.Workspace.Select(first);
        await Task.Delay(100);
        Layout(window);

        Assert.True(window.ActiveView is { IsFocused: true } view && ReferenceEquals(view.Tab, first));

        // Enter belongs to the document now and closes no pane.
        Press(window, PhysicalKey.Enter);
        Assert.True(host.IsOpen);
    }

    [AvaloniaFact]
    public async Task ATabChangeFromASideIndexGivesTheKeyboardToTheDocument()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture);
        Assert.IsType<Opened>(await window.Flow.OpenAsync(fixture.Copy(WindowFixture.Poi, "b.docx")));
        await WindowFixture.AtRestAsync(window);
        Press(window, PhysicalKey.F6);
        Assert.True(window.RightIndex.IsKeyboardFocusWithin);

        window.Workspace.Select(first);
        await Task.Delay(100);
        Layout(window);

        Assert.True(window.ActiveView is { IsFocused: true } view && ReferenceEquals(view.Tab, first));
        Assert.Equal(ShellStrings.FocusPane(ShellStrings.PaneDocument), window.Status.FocusPane);
    }

    [AvaloniaFact]
    public async Task FieldCodesSixAndSevenFocusPaneOrIndex()
    {
        using var fixture = new WindowFixture { KeyTips = true };
        var (window, _) = await OpenAsync(fixture);

        void Tap(PhysicalKey key)
        {
            window.ActiveView!.Focus();
            WindowFixture.Pump();
            window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
            window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
            Layout(window);
            Assert.Equal(window.OutlineHost.IsOpen ? null : "6", BadgeOn(window.LeftIndex));
            Assert.Equal(window.FormattingHost.IsOpen ? null : "7", BadgeOn(window.RightIndex));
            Press(window, key);
        }

        // With the panes closed the codes go to the index of the side, with a pane open to the pane.
        Tap(PhysicalKey.Digit6);
        Assert.True(window.LeftIndex.IsKeyboardFocusWithin);
        Tap(PhysicalKey.Digit7);
        Assert.True(window.RightIndex.IsKeyboardFocusWithin);

        ClickTab(window, WriteCommandIds.Outline);
        ClickTab(window, WriteCommandIds.FormattingPane);
        Tap(PhysicalKey.Digit6);
        Assert.True(window.OutlineHost.IsKeyboardFocusWithin);
        Tap(PhysicalKey.Digit7);
        Assert.True(window.FormattingHost.IsKeyboardFocusWithin);
    }

    // The code of a side stands at the top of its pane or index, over no text, icon or button, in both languages and with every pane of the side.
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task TheCodesOfTheSidesStandAtTheTopAndCoverNothing(string language) => await InLanguageAsync(language, async () =>
    {
        using var fixture = new WindowFixture { KeyTips = true };
        var (window, _) = await OpenAsync(fixture);

        void Check()
        {
            window.ActiveView!.Focus();
            WindowFixture.Pump();
            window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
            window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
            Layout(window);
            Assert.Empty(BadgeFit.FindOnSide(window, window.OutlineHost, window.LeftIndex));
            Assert.Empty(BadgeFit.FindOnSide(window, window.FormattingHost, window.RightIndex));
            Press(window, PhysicalKey.Escape);
        }

        Check();
        foreach (var definition in window.LeftIndex.Tabs.Concat(window.RightIndex.Tabs))
        {
            if (definition.Command.EnabledWhen?.Invoke() is false)
            {
                continue;
            }

            ClickTab(window, definition.Command.Id);
            Check();
        }
    });

    [AvaloniaFact]
    public async Task HomeAndEndInAnIndexStayInTheIndex()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        Press(window, PhysicalKey.F6, RawInputModifiers.Shift);
        while (!window.RightIndex.IsKeyboardFocusWithin)
        {
            Press(window, PhysicalKey.F6);
        }

        Press(window, PhysicalKey.End);
        Assert.True(TabOf(window, WriteCommandIds.FormattingPane).IsFocused);
        Press(window, PhysicalKey.Home);
        Assert.True(TabOf(window, WriteCommandIds.CommentPane).IsFocused);
    }
}
