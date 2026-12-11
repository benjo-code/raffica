using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests.Commands;

/// <summary>The corner arrows of Write's band (call 9 of milestone 1.3.2): nine groups, each running a command of the catalog that opens the pane or card holding the rest of the group.</summary>
public sealed class WriteLauncherTests
{
    /// <summary>The table of call 9: tab letter, group label key, the command its arrow runs.</summary>
    private static readonly (string Letter, string Label, string Id)[] Table =
    [
        (WriteRibbon.HomeLetter, "GroupFont", WriteCommandIds.FormattingPane),
        (WriteRibbon.HomeLetter, "GroupParagraph", WriteCommandIds.FormattingPane),
        (WriteRibbon.HomeLetter, "GroupOutline", WriteCommandIds.Outline),
        (WriteRibbon.LayoutLetter, "GroupPageSetup", WriteCommandIds.PageSetup),
        (WriteRibbon.LayoutLetter, "GroupSections", WriteCommandIds.SectionsPane),
        (WriteRibbon.InsertLetter, "GroupPicture", WriteCommandIds.PictureProperties),
        (WriteRibbon.TableLetter, "GroupTableWhole", WriteCommandIds.TableProperties),
        (WriteRibbon.ReviewLetter, "GroupChanges", WriteCommandIds.RevisionsPane),
        (WriteRibbon.ReviewLetter, "GroupComments", WriteCommandIds.CommentPane),
    ];

    private static RibbonGroupDefinition GroupOf(RibbonDefinition definition, string letter, string labelKey)
    {
        var catalog = WriteCommandCatalog.Tabs.Single(t => t.Letter == letter);
        var index = catalog.Groups.ToList().FindIndex(g => g.LabelKey == labelKey);
        Assert.True(index >= 0, labelKey);
        return definition.Tabs.Single(t => t.Letter == letter).Groups[index];
    }

    private static CommandDefinition CommandOf(RibbonDefinition definition, string id) =>
        definition.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    [AvaloniaFact]
    public async Task EveryLauncherOfTheTableExists()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.Width = 5000;
        _ = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Poi)).Tab;
        window.Ribbon.ReleaseBand();
        var definition = window.Ribbon.Definition!;

        // The table and nothing else: nine groups have an arrow.
        var rows = Table;
        Assert.Equal(9, rows.Length);
        Assert.Equal(rows.Length, definition.Tabs.SelectMany(t => t.Groups).Count(g => g.Launcher is not null));
        foreach (var (letter, label, id) in rows)
        {
            // Each arrow runs the very command of the ribbon (one definition, so one state and one reason).
            var launcher = GroupOf(definition, letter, label).Launcher;
            Assert.NotNull(launcher);
            Assert.Equal(id, launcher.Id);
            Assert.Same(CommandOf(definition, id), launcher);
        }

        // On screen each arrow says the command's name and is enabled exactly when the command is (some are, some are not in a plain paragraph).
        var states = new HashSet<bool>();
        foreach (var tab in definition.Tabs.Where(t => t.Groups.Any(g => g.Launcher is not null)))
        {
            window.Ribbon.ActiveTab = tab;
            WindowFixture.Pump();
            window.UpdateLayout();
            WindowFixture.Pump();
            Assert.False(window.Ribbon.IsEffectivelyCompact, tab.Name);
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

        Assert.Equal([false, true], states.Order().ToArray());
    }
}
