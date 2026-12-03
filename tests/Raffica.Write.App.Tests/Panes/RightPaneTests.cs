using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
        Assert.True(window.FormattingHost!.IsOpen);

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
        Assert.Equal(WriteStrings.CmdFormatting, window.FormattingHost!.Title);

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
        for (var i = 0; i < 3 && !window.FormattingHost!.IsPaneFocused; i++)
        {
            window.KeyPressQwerty(PhysicalKey.F6, RawInputModifiers.None);
            WindowFixture.Pump();
        }

        Assert.True(window.FormattingHost!.IsPaneFocused);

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
}
