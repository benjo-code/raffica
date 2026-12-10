using Avalonia;
using Avalonia.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>Fills a <see cref="TitleBar"/> as an app does and reads where its fixed parts stand against <see cref="TitleBarMetrics"/>.</summary>
internal static class TitleBarPlaces
{
    public static IReadOnlyList<CommandDefinition> QuickCommands() =>
    [
        new("file.save", "Save", "Raffica.Icon.Save", "1", Shortcut: "Ctrl+S"),
        new("edit.undo", "Undo", "Raffica.Icon.Undo", "2", Shortcut: "Ctrl+Z"),
        new("edit.redo", "Redo", "Raffica.Icon.Redo", "3", Shortcut: "Ctrl+Y"),
    ];

    /// <summary>Gives the bar the three quick-access commands and a chip per title, the first one selected.</summary>
    public static void Fill(TitleBar bar, IEnumerable<string> titles)
    {
        bar.QuickAccess.Commands = QuickCommands();
        foreach (var title in titles)
        {
            bar.Tabs.Items.Add(new DocumentTab(title));
        }

        bar.Tabs.Selected = bar.Tabs.Items.FirstOrDefault();
    }

    public static double X(TitleBar bar, Control part) => part.TranslatePoint(default, bar)!.Value.X;

    /// <summary>
    /// The first chip; while today's strip scrolls behind its left arrow (until task 4 replaces the scrolling with the list) the start of
    /// the chips, which is where the first chip stands once nothing comes before it.
    /// </summary>
    public static Control FirstChip(TitleBar bar)
    {
        var left = ControlHarness.Part<Button>(bar.Tabs, "PART_ScrollLeft");
        return left.IsVisible ? bar.Tabs : ControlHarness.Descendants(bar.Tabs).OfType<DocumentTabItem>().First();
    }

    /// <summary>Asserts every fixed part at its <see cref="TitleBarMetrics"/> x plus <paramref name="inset"/>.</summary>
    public static void AssertAt(TitleBar bar, double inset, bool quickAccess)
    {
        Assert.Equal(inset, X(bar, bar.Spine), 0.01);
        Assert.Equal(92, bar.Spine.Bounds.Width, 0.01);
        Assert.Equal(36, bar.Spine.Bounds.Height, 0.01);
        Assert.True(bar.Spine.IsEffectivelyVisible);
        var firstChip = quickAccess ? TitleBarMetrics.FirstChipX : 96;
        if (quickAccess)
        {
            var buttons = bar.QuickAccess.Children.OfType<Button>().ToList();
            Assert.Equal(3, buttons.Count);
            double[] places = [TitleBarMetrics.SaveX, TitleBarMetrics.UndoX, TitleBarMetrics.RedoX];
            for (var i = 0; i < 3; i++)
            {
                Assert.Equal(places[i] + inset, X(bar, buttons[i]), 0.01);
                Assert.Equal(28, buttons[i].Bounds.Width, 0.01);
                Assert.Equal(28, buttons[i].Bounds.Height, 0.01);
            }

            var rule = ControlHarness.Part<Border>(bar, "PART_Rule");
            Assert.Equal(TitleBarMetrics.RuleX + inset, X(bar, rule), 0.01);
            Assert.Equal(1, rule.Bounds.Width, 0.01);
            Assert.Equal(18, rule.Bounds.Height, 0.01);
        }

        Assert.Equal(firstChip + inset, X(bar, bar.Tabs), 0.01);
        Assert.Equal(firstChip + inset, X(bar, FirstChip(bar)), 0.01);
    }
}
