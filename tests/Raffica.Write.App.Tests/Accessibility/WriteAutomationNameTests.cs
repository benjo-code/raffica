using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.WriteApp.Tests.Commands;
using Raffica.WriteApp.Tests.Dialogs;
using Raffica.WriteApp.Tests.Panes;
using Xunit;

namespace Raffica.WriteApp.Tests.Accessibility;

/// <summary>
/// Every control a person can operate has a name a screen reader can say (milestone 4.8, Task 8): the window with each pane shown and each card of the app. The walk is the gallery's
/// <c>AutomationNameTests</c> (an icon with no name is found), copied because that class is internal to the shell tests.
/// </summary>
public sealed class WriteAutomationNameTests
{
    private static readonly string[] s_panes =
    [
        WriteCommandIds.Outline,
        WriteCommandIds.FormattingPane,
        WriteCommandIds.SectionsPane,
        WriteCommandIds.RevisionsPane,
        WriteCommandIds.CommentPane,
    ];

    /// <summary>The interactive controls below <paramref name="root"/> (visual tree and the logical tree of menus) whose automation peer has no name.</summary>
    internal static List<string> Unnamed(Control root) => Unnamed(root, out _);

    internal static List<string> Unnamed(Control root, out int checkedCount)
    {
        var controls = root.GetVisualDescendants().OfType<Control>()
            .Concat(root.GetLogicalDescendants().OfType<Control>())
            .Append(root)
            .Where(IsInteractive)
            .Distinct()
            .ToList();
        checkedCount = controls.Count;
        var problems = new List<string>();
        foreach (var control in controls)
        {
            if (!HasName(control))
            {
                problems.Add($"{control.GetType().Name} '{control.Name}' (content: {ContentOf(control)?.GetType().Name ?? "-"}, in {PathOf(control)})");
            }
        }

        return problems;
    }

    /// <summary>Controls of one parent that say the same name (a reader cannot tell the buttons of a row apart).</summary>
    internal static List<string> SameNameAsASibling(Control root)
    {
        var problems = new List<string>();
        foreach (var group in root.GetVisualDescendants().OfType<Control>().Where(c => IsInteractive(c) && c is not ListBoxItem).GroupBy(c => c.GetVisualParent()))
        {
            foreach (var same in group.Where(c => NameOf(c) is { Length: > 0 }).GroupBy(NameOf).Where(g => g.Count() > 1))
            {
                problems.Add($"{same.Count()} controls of {group.Key?.GetType().Name} are all called '{same.Key}' ({string.Join(", ", same.Select(c => c.GetType().Name))})");
            }
        }

        return problems;
    }

    private static string? NameOf(Control control) => AutomationProperties.GetName(control) is { Length: > 0 } explicitName ? explicitName : ControlAutomationPeer.CreatePeerForElement(control).GetName();

    // Where a control is: its nearest ancestors by name or type, so that a finding can be found.
    private static string PathOf(Control control)
    {
        var parts = new List<string>();
        for (var parent = control.GetVisualParent(); parent is not null && parts.Count < 4; parent = parent.GetVisualParent())
        {
            parts.Add(parent is Control { Name: { Length: > 0 } name } ? $"{parent.GetType().Name}#{name}" : parent.GetType().Name);
        }

        return string.Join(" < ", parts);
    }

    private static object? ContentOf(Control c) => c switch
    {
        ContentControl cc => cc.Content,
        MenuItem mi => mi.Header,
        _ => null,
    };

    /// <summary>
    /// An explicit automation name, or a peer name that really is text. A peer falls back to <c>ToString()</c> of a non-text content, which for an icon is its type name: that is no name,
    /// so it does not count.
    /// </summary>
    private static bool HasName(Control control)
    {
        if (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)))
        {
            return true;
        }

        // A control labelled by another one (a text box beside its caption) is named by it.
        if (AutomationProperties.GetLabeledBy(control) is { } label && (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(label)) || label is TextBlock { Text.Length: > 0 }))
        {
            return true;
        }

        var name = ControlAutomationPeer.CreatePeerForElement(control).GetName();
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var content = ContentOf(control);
        return content is null || content is string || name != content.ToString();
    }

    // The line buttons inside a slider or a scroll bar are parts of that control (the slider or the bar carries the name), not controls of their own.
    private static bool IsInteractive(Control c) =>
        c is Button or ToggleButton or CheckBox or RadioButton or TextBox or ComboBox or MenuItem or ListBoxItem or TabItem
        && !(c is RepeatButton && c.FindAncestorOfType<RangeBase>() is not null);

    [AvaloniaFact]
    public async Task EveryInteractiveControlOfTheWindowHasAName()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        // A document that gives every pane its rows: a heading, a comment, a tracked insertion and deletion, a section break.
        const string date = "w:date=\"2026-01-01T00:00:00Z\"";
        var path = CommentsPaneTests.WriteWithComments(
            fixture.Folder,
            "names.docx",
            [CommentsPaneTests.CommentXml(1, "A remark")],
            "<w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t>Heading</w:t></w:r>",
            CommentsPaneTests.Marked(1, "Some ", "commented", " text"),
            $"<w:ins w:id=\"11\" w:author=\"Ann\" {date}><w:r><w:t>added</w:t></w:r></w:ins><w:del w:id=\"12\" w:author=\"Bob\" {date}><w:r><w:delText>removed</w:delText></w:r></w:del>",
            "<w:pPr><w:sectPr><w:type w:val=\"nextPage\"/></w:sectPr></w:pPr><w:r><w:t>Section one</w:t></w:r>",
            "<w:r><w:t>Section two</w:t></w:r>");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.Runner.LeaseWaitTimeout = TimeSpan.FromSeconds(60);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady || tab.Runner.IsFaulted);
        Assert.True(tab.Runner.FullModelReady);
        _ = tab.EnsureEditor();
        WindowFixture.Pump();
        window.UpdateLayout();

        var findings = new List<string>();
        var problems = Unnamed(window, out var inspected);
        findings.AddRange(problems.Select(p => "window: " + p));

        findings.AddRange(SameNameAsASibling(window).Select(p => "window: " + p));
        var counts = new List<int> { inspected };

        // Each tab of the ribbon in turn (a tab builds its band when it is shown).
        foreach (var ribbonTab in window.Ribbon.Definition!.Tabs)
        {
            window.Ribbon.ActiveTab = ribbonTab;
            WindowFixture.Pump();
            window.UpdateLayout();
            var inTab = Unnamed(window, out var inspectedInTab);
            findings.AddRange(inTab.Select(p => $"ribbon tab {ribbonTab.Name}: {p}"));
            findings.AddRange(SameNameAsASibling(window).Select(p => $"ribbon tab {ribbonTab.Name}: {p}"));
            counts.Add(inspectedInTab);
        }

        // Each pane in turn (the right slot shows one at a time; the outline is on the left).
        foreach (var id in s_panes)
        {
            Assert.True(window.RunCommand(id), id);
            WindowFixture.Pump();
            await Task.Delay(400);
            WindowFixture.Pump();
            window.UpdateLayout();
            var inPane = Unnamed(window, out var inspectedWithPane);
            findings.AddRange(SameNameAsASibling(window).Select(p => $"{id}: {p}"));
            findings.AddRange(inPane.Select(p => $"{id}: {p}"));

            counts.Add(inspectedWithPane);

            Assert.True(window.RunCommand(id), id);
            WindowFixture.Pump();
        }

        // The find bar with its replace row, the command search and the settings card.
        foreach (var id in new[] { WriteCommandIds.FindReplace, WriteCommandIds.Search })
        {
            Assert.True(window.RunCommand(id), id);
            WindowFixture.Pump();
            window.UpdateLayout();
            var surface = Unnamed(window, out var inspectedSurface);
            findings.AddRange(surface.Select(p => $"{id}: {p}"));
            counts.Add(inspectedSurface);
        }

        Assert.Empty(findings.Distinct());
        // The walk did look at controls: the window alone, every ribbon tab and every pane have dozens of them.
        Assert.All(counts, count => Assert.True(count > 20, "the walk found too few controls: " + count));
    }

    [AvaloniaFact]
    public void EveryCardOfTheAppHasNamedControls()
    {
        var findings = new List<string>();
        foreach (var (key, make) in CardFooterTests.Entries())
        {
            using var card = new CardWindow(make());
            foreach (var problem in Unnamed(card.Window))
            {
                findings.Add($"{key}: {problem}");
            }
        }

        Assert.Empty(findings.Distinct());
    }

    [AvaloniaFact]
    public async Task AControlWithoutANameInTheWindowAndFourButtonsWithOneNameAreFound()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = StyledDocx.Write(fixture.Folder, "planted.docx", StyledDocx.Styles, "<w:r><w:t>one</w:t></w:r>");
        _ = Assert.IsType<Opened>(await window.Flow.OpenAsync(path));
        WindowFixture.Pump();
        Assert.Empty(Unnamed(window));

        // A planted icon button with no name, in the real window.
        var host = window.GetVisualDescendants().OfType<StackPanel>().First();
        var planted = new Button { Content = new StrokeIcon { Size = 16 } };
        host.Children.Add(planted);
        window.UpdateLayout();
        Assert.Contains(Unnamed(window), p => p.StartsWith("Button", StringComparison.Ordinal));
        AutomationProperties.SetName(planted, "Bold");
        Assert.Empty(Unnamed(window));

        // Four buttons that are all called the same are found as well (what the outline pane's disabled buttons were).
        var row = new StackPanel();
        for (var i = 0; i < 4; i++)
        {
            var button = new Button { Content = new StrokeIcon { Size = 16 } };
            AutomationProperties.SetName(button, "Choose a heading first");
            row.Children.Add(button);
        }

        host.Children.Add(row);
        window.UpdateLayout();
        Assert.Contains(SameNameAsASibling(window), p => p.Contains("4 controls", StringComparison.Ordinal));
    }

    // How long the first count of the words takes is the machine's: the walk has to find a name for their item before it, too.
    [AvaloniaFact]
    public async Task EveryControlHasANameBeforeTheFirstCountOfTheWords()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = StyledDocx.Write(fixture.Folder, "uncounted.docx", StyledDocx.Styles, "<w:r><w:t>one</w:t></w:r>");
        _ = Assert.IsType<Opened>(await window.Flow.OpenAsync(path));
        window.UpdateLayout();

        var words = window.StatusItems.Words;
        Assert.Null(words.Text);
        Assert.Contains(words, window.GetVisualDescendants());
        Assert.Empty(Unnamed(window));
        Assert.Equal(WriteStrings.StatusWordsFlyoutTitle, AutomationProperties.GetName(words));

        await WindowFixture.WaitAsync(() => words.IsVisible);
        Assert.Equal("1 word", AutomationProperties.GetName(words));
    }

    [AvaloniaFact]
    public void AnIconButtonWithoutAnAutomationNameIsFound()
    {
        var button = new Button { Content = new StrokeIcon { Size = 16 } };
        button.Classes.Add("icon");
        var window = new Window { Content = new StackPanel { Children = { button } } };
        window.Show();

        Assert.Single(Unnamed(window));

        AutomationProperties.SetName(button, "Bold");
        Assert.Empty(Unnamed(window));
        window.Close();
    }
}
