using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Panes;
using Raffica.WriteApp.Tests.Commands;
using Xunit;

namespace Raffica.WriteApp.Tests.Panes;

/// <summary>The right slot holds one pane at a time (Task 8 of milestone 4.6a): the choice, its exclusion, the title, the tab that closes and the F6 ring.</summary>
public sealed class RightPaneTests
{
    private static async Task<(WriteWindow Window, WriteTab Tab)> OpenAsync(WindowFixture fixture, string name, WriteWindow? into = null)
    {
        var path = StyledDocx.Write(fixture.Folder, name, StyledDocx.Styles, "<w:r><w:t>one</w:t></w:r>", "<w:r><w:t>two</w:t></w:r>");
        var window = into ?? fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        _ = tab.EnsureEditor();
        return (window, tab);
    }

    private static void Run(WriteWindow window, string id)
    {
        Assert.True(window.RunCommand(id));
        WindowFixture.Pump();
    }

    [AvaloniaFact]
    public async Task TheFormattingAndSectionsToggleExcludeEachOther()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, "doc.docx");
        Run(window, WriteCommandIds.FormattingPane);
        Assert.True(window.IsFormattingOpen);
        Assert.False(window.IsSectionsOpen);

        Run(window, WriteCommandIds.SectionsPane);
        Assert.True(window.IsSectionsOpen);
        Assert.False(window.IsFormattingOpen);

        Run(window, WriteCommandIds.FormattingPane);
        Assert.True(window.IsFormattingOpen);
        Assert.False(window.IsSectionsOpen);
    }

    [AvaloniaFact]
    public async Task TogglingTheShownPaneHidesTheSlot()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, "doc.docx");
        Run(window, WriteCommandIds.SectionsPane);
        Assert.True(window.FormattingHost.IsOpen);

        Run(window, WriteCommandIds.SectionsPane);
        Assert.False(window.FormattingHost.IsOpen);
        Assert.False(window.IsSectionsOpen);
        Assert.False(window.IsFormattingOpen);

        Run(window, WriteCommandIds.FormattingPane);
        Assert.True(window.FormattingHost.IsOpen);
        Run(window, WriteCommandIds.FormattingPane);
        Assert.False(window.FormattingHost.IsOpen);
    }

    [AvaloniaFact]
    public async Task AClosedTabForgetsItsPane()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, "first.docx");
        Run(window, WriteCommandIds.FormattingPane);
        Assert.NotNull(window.FormattingOf(first));
        Run(window, WriteCommandIds.FormattingPane);
        Run(window, WriteCommandIds.SectionsPane);
        Assert.NotNull(window.SectionsOf(first));

        var (_, second) = await OpenAsync(fixture, "second.docx", window);
        window.Workspace.Close(first);
        WindowFixture.Pump();

        Assert.Null(window.FormattingOf(first));
        Assert.Null(window.SectionsOf(first));
        Assert.Equal(second, window.Workspace.Active);
    }

    [AvaloniaFact]
    public async Task TheTitleFollowsThePane()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, "doc.docx");
        Run(window, WriteCommandIds.FormattingPane);
        Assert.Equal(WriteStrings.CmdFormatting, window.FormattingHost.Title);

        Run(window, WriteCommandIds.SectionsPane);
        Assert.Equal(WriteStrings.CmdSections, window.FormattingHost.Title);

        Run(window, WriteCommandIds.SectionsPane);
        Run(window, WriteCommandIds.FormattingPane);
        Assert.Equal(WriteStrings.CmdFormatting, window.FormattingHost.Title);
    }

    [AvaloniaFact]
    public async Task F6VisitsThePaneOnlyWhileItIsShown()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, "doc.docx");
        Run(window, WriteCommandIds.SectionsPane);
        window.ActiveView!.Focus();
        WindowFixture.Pump();
        for (var i = 0; i < 3 && !window.FormattingHost.IsPaneFocused; i++)
        {
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            WindowFixture.Pump();
        }

        Assert.True(window.FormattingHost.IsPaneFocused);

        Run(window, WriteCommandIds.SectionsPane);
        window.ActiveView!.Focus();
        WindowFixture.Pump();
        for (var i = 0; i < 4; i++)
        {
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            WindowFixture.Pump();
            Assert.False(window.FormattingHost.IsPaneFocused);
            Assert.False(window.FormattingHost.IsKeyboardFocusWithin);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task F6RunsOutlineDocumentRightPaneAndStatusBar(bool outlineFirst)
    {
        using var fixture = new WindowFixture();
        var path = StyledDocx.Write(fixture.Folder, "headed.docx", StyledDocx.StylesWithHeading2, "<w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t>One</w:t></w:r>", "<w:r><w:t>two</w:t></w:r>");
        var window = fixture.Show();
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady && window.ActiveView is { IsEffectivelyVisible: true });
        string[] panes = outlineFirst ? [WriteCommandIds.Outline, WriteCommandIds.SectionsPane] : [WriteCommandIds.SectionsPane, WriteCommandIds.Outline];
        foreach (var pane in panes)
        {
            Run(window, pane);
        }

        await window.OutlineOf(tab)!.LoadTask;
        window.ActiveView!.Focus();
        WindowFixture.Pump();

        // Two rounds, in the order of the window from left to right, whichever pane was made first.
        var visited = new List<string?>();
        for (var i = 0; i < 12; i++)
        {
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            WindowFixture.Pump();
            visited.Add(window.Status.FocusPane);
        }

        string[] ring = [.. new[] { ShellStrings.SideIndexLeft, WriteStrings.PaneOutline, ShellStrings.PaneDocument, WriteStrings.CmdSections, ShellStrings.SideIndexRight, ShellStrings.PaneStatusBar }.Select(ShellStrings.FocusPane)];
        var start = Array.IndexOf(ring, visited[0]);
        Assert.Equal(Enumerable.Range(start, 12).Select(i => ring[i % 6]), visited);
    }

    [AvaloniaFact]
    public async Task CurrentFollowsShowRightPaneAndToggleSwitchesTheSame()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, "doc.docx");
        Assert.Equal(RightPane.None, window.Current);

        window.ShowRightPane(RightPane.Revisions);
        WindowFixture.Pump();
        Assert.Equal(RightPane.Revisions, window.Current);
        Assert.True(window.IsRevisionsOpen);
        Assert.False(window.IsFormattingOpen);
        Assert.False(window.IsSectionsOpen);
        Assert.Equal(WriteStrings.RevisionsTitle, window.FormattingHost.Title);

        window.ToggleRightPane(RightPane.Revisions);
        WindowFixture.Pump();
        Assert.Equal(RightPane.None, window.Current);
        Assert.False(window.FormattingHost.IsOpen);

        window.ToggleRightPane(RightPane.Sections);
        Assert.Equal(RightPane.Sections, window.Current);
        window.ToggleRightPane(RightPane.Revisions);
        Assert.Equal(RightPane.Revisions, window.Current);
        Assert.False(window.IsSectionsOpen);
        window.ShowRightPane(RightPane.None);
        Assert.Equal(RightPane.None, window.Current);
    }

    [AvaloniaFact]
    public async Task APaneThatCannotBeBuiltLeavesTheChoiceAndTheSlotAsTheyWere()
    {
        using var fixture = new WindowFixture();
        var (window, _) = await OpenAsync(fixture, "doc.docx");
        Run(window, WriteCommandIds.SectionsPane);
        Assert.True(window.IsSectionsOpen);

        // A pane that is not one of the kinds throws before the choice or the slot change (RightPane.None is the closed slot, a value outside the enum is no pane).
        Assert.Throws<NotSupportedException>(() => window.ShowRightPane((RightPane)99));
        Assert.Equal(RightPane.Sections, window.Current);
        Assert.True(window.IsSectionsOpen);
        Assert.True(window.FormattingHost.IsOpen);
        Assert.Equal(WriteStrings.CmdSections, window.FormattingHost.Title);

        // Nothing is left unbuildable: the next valid choice works.
        window.ShowRightPane(RightPane.Revisions);
        Assert.True(window.IsRevisionsOpen);
        Assert.Throws<NotSupportedException>(() => window.ToggleRightPane((RightPane)99));
        Assert.Equal(RightPane.Revisions, window.Current);
        window.ShowRightPane(RightPane.None);
        Assert.Throws<NotSupportedException>(() => window.ShowRightPane((RightPane)99));
        Assert.Equal(RightPane.None, window.Current);
        window.ShowRightPane(RightPane.Formatting);
        Assert.True(window.IsFormattingOpen);
    }

    [AvaloniaFact]
    public async Task TheCommentsPaneIsRegisteredAndExcludesTheOthers()
    {
        using var fixture = new WindowFixture();
        var (window, tab) = await OpenAsync(fixture, "doc.docx");
        Run(window, WriteCommandIds.RevisionsPane);
        Assert.True(window.IsRevisionsOpen);

        window.ShowRightPane(RightPane.Comments);
        WindowFixture.Pump();
        Assert.True(window.IsCommentsOpen);
        Assert.False(window.IsRevisionsOpen);
        Assert.Equal(RightPane.Comments, window.Current);
        Assert.Equal(WriteStrings.CommentsTitle, window.FormattingHost.Title);
        Assert.Same(window.CommentsOf(tab), window.FormattingHost.Content);

        window.ToggleRightPane(RightPane.Comments);
        Assert.Equal(RightPane.None, window.Current);
        Assert.False(window.IsCommentsOpen);
        window.ToggleRightPane(RightPane.Comments);
        Assert.True(window.IsCommentsOpen);
        window.ShowRightPane(RightPane.Formatting);
        Assert.False(window.IsCommentsOpen);
        Assert.True(window.IsFormattingOpen);
    }

    [AvaloniaFact]
    public async Task AClosedTabForgetsItsCommentsPane()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, "first.docx");
        window.ShowRightPane(RightPane.Comments);
        Assert.NotNull(window.CommentsOf(first));
        var (_, second) = await OpenAsync(fixture, "second.docx", window);
        window.Workspace.Close(first);
        WindowFixture.Pump();
        Assert.Null(window.CommentsOf(first));
        Assert.Equal(second, window.Workspace.Active);
    }

    [AvaloniaFact]
    public async Task TheChoiceIsTheWindowsAndFollowsTheActiveTab()
    {
        using var fixture = new WindowFixture();
        var (window, first) = await OpenAsync(fixture, "first.docx");
        window.ShowRightPane(RightPane.Revisions);
        WindowFixture.Pump();
        var firstPane = window.RevisionsOf(first)!;
        Assert.Same(firstPane, window.FormattingHost.Content);

        // A second tab takes the same choice: its own pane fills the slot and the first one lets go.
        var (_, second) = await OpenAsync(fixture, "second.docx", window);
        WindowFixture.Pump();
        Assert.Equal(RightPane.Revisions, window.Current);
        Assert.True(window.IsRevisionsOpen);
        var secondPane = window.RevisionsOf(second)!;
        Assert.NotNull(secondPane);
        Assert.NotSame(firstPane, secondPane);
        Assert.Same(secondPane, window.FormattingHost.Content);

        // Back on the first tab the slot holds its pane again; closing the first tab forgets it.
        window.Workspace.Select(first);
        WindowFixture.Pump();
        Assert.Equal(RightPane.Revisions, window.Current);
        Assert.Same(firstPane, window.FormattingHost.Content);
        window.Workspace.Close(first);
        WindowFixture.Pump();
        Assert.Null(window.RevisionsOf(first));
        Assert.True(firstPane.IsDisposed);
        Assert.Same(secondPane, window.FormattingHost.Content);
    }
}
