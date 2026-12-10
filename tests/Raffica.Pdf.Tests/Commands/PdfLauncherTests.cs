using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Frame;
using Xunit;

namespace Raffica.Pdf.Tests.Commands;

/// <summary>The corner arrows of the PDF band (call 9 of milestone 1.3.2): three groups, each running a command of the catalog that opens the pane or card holding the rest of the group.</summary>
public sealed class PdfLauncherTests
{
    /// <summary>The table of call 9: tab letter, group label key, the command its arrow runs.</summary>
    private static readonly (string Letter, string Label, string Id)[] Table =
    [
        (PdfRibbon.HomeLetter, "GroupPages", PdfCommandIds.PagesPane),
        (PdfRibbon.AnnotateLetter, "GroupEdit", PdfCommandIds.MarksPane),
        (PdfRibbon.EditLetter, "GroupScan", PdfCommandIds.OcrLanguages),
    ];

    private static RibbonGroupDefinition GroupOf(RibbonDefinition definition, string letter, string labelKey)
    {
        var catalog = PdfCommandCatalog.Tabs.Single(t => t.Letter == letter);
        var index = catalog.Groups.ToList().FindIndex(g => g.LabelKey == labelKey);
        Assert.True(index >= 0, labelKey);
        return definition.Tabs.Single(t => t.Letter == letter).Groups[index];
    }

    private static CommandDefinition CommandOf(RibbonDefinition definition, string id) =>
        definition.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    [AvaloniaFact]
    public async Task EveryLauncherOfTheTableExists()
    {
        using var fixture = WindowFixture.Create(width: 3200);
        var window = fixture.Window;
        var definition = window.Ribbon.Definition!;

        // The table and nothing else: three groups have an arrow, each the very command of the ribbon (one definition, so one state and one reason).
        Assert.Equal(Table.Length, definition.Tabs.SelectMany(t => t.Groups).Count(g => g.Launcher is not null));
        foreach (var (letter, label, id) in Table)
        {
            var launcher = GroupOf(definition, letter, label).Launcher;
            Assert.NotNull(launcher);
            Assert.Equal(id, launcher.Id);
            Assert.Same(CommandOf(definition, id), launcher);
        }

        // On screen each arrow says the command's name and is enabled exactly when the command is (with a document all three are).
        var states = new HashSet<bool>();
        var tab = await fixture.OpenAsync("text-rich.pdf");
        var withArrows = definition.Tabs.Where(t => t.Groups.Any(g => g.Launcher is not null)).ToList();
        foreach (var ribbonTab in withArrows)
        {
            window.Ribbon.ActiveTab = ribbonTab;
            PdfRibbonLayoutTests.Layout(window);
            Assert.False(window.Ribbon.IsEffectivelyCompact, ribbonTab.Name);
            AssertArrowsFollowTheCommands(window, ribbonTab, states);
        }

        // Without a document the commands are disabled, and so are their arrows (the band keeps them while it is off screen).
        Assert.True(await window.Workspace.CloseAsync(tab));
        ViewFixture.Pump();
        AssertArrowsFollowTheCommands(window, withArrows[^1], states);
        Assert.Equal([false, true], states.Order().ToArray());
    }

    private static void AssertArrowsFollowTheCommands(PdfWindow window, RibbonTabDefinition tab, HashSet<bool> states)
    {
        var arrows = window.Ribbon.Band.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("ribbon-launcher")).ToList();
        var launchers = tab.Groups.Where(g => g.Launcher is not null).Select(g => g.Launcher!).ToList();
        Assert.Equal(launchers.Count, arrows.Count);
        for (var i = 0; i < arrows.Count; i++)
        {
            Assert.Equal(launchers[i].Name, AutomationProperties.GetName(arrows[i]));
            Assert.Equal(launchers[i].IsEnabled, arrows[i].IsEnabled);
            states.Add(arrows[i].IsEnabled);
        }
    }
}
