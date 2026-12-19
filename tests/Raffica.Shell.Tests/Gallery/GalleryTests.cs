using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Gallery;
using Raffica.Gallery.Sections;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Raffica.Shell.Tests.Tokens;
using Xunit;

namespace Raffica.Shell.Tests.Gallery;

public sealed class GalleryTests
{
    private static GalleryWindow Open(params string[] args)
    {
        var window = new GalleryWindow(GalleryOptions.Parse(args));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return window;
    }

    private static UserControl SectionOf(GalleryWindow window) =>
        window.GetVisualDescendants().OfType<UserControl>().Single(u => u.GetType().Namespace == "Raffica.Gallery.Sections");

    [AvaloniaFact]
    public void EverySectionBuildsInEveryThemeAndInkAndLanguage()
    {
        var previous = (GalleryStrings.Culture, ShellStrings.Culture);
        try
        {
            foreach (var lang in new[] { "en", "de" })
            {
                GalleryStrings.Culture = ShellStrings.Culture = Languages.Resolve(lang, CultureInfo.InvariantCulture);
                foreach (var ink in Enum.GetValues<AppInk>())
                {
                    // The three theme modes, then Windows high contrast forced on.
                    foreach (var (mode, highContrast) in new[] { (ThemeMode.Light, false), (ThemeMode.Dark, false), (ThemeMode.System, false), (ThemeMode.Dark, true) })
                    {
                        ShellTheme.Apply(Avalonia.Application.Current!, mode, ink, highContrast);
                        foreach (var section in GallerySections.Names)
                        {
                            var where = $"{section}/{lang}/{ink}/{mode}/{highContrast}";
                            var window = Open("--lang", lang, "--section", section);
                            Assert.True(window.Bounds.Width > 0 && window.Bounds.Height > 0, $"{where}: empty window");
                            var content = SectionOf(window);
                            Assert.True(content.Bounds.Width > 0 && content.Bounds.Height > 0, $"{where}: empty section");
                            window.Close();
                        }
                    }
                }
            }
        }
        finally
        {
            (GalleryStrings.Culture, ShellStrings.Culture) = previous;
        }
    }

    [AvaloniaFact]
    public void TheGalleryShowsEveryControlTheMilestoneNames()
    {
        ShellTheme.Apply(Avalonia.Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var seen = new HashSet<string>();
        foreach (var section in GallerySections.Names)
        {
            var window = Open("--lang", "en", "--section", section, "--open-dialog");
            foreach (var visual in ControlHarness.Descendants(window))
            {
                switch (visual)
                {
                    case CheckBox:
                        seen.Add("checkbox");
                        break;
                    case RadioButton:
                        seen.Add("radio");
                        break;
                    case ToggleButton:
                        seen.Add("toggle");
                        break;
                    case Button:
                        seen.Add("button");
                        break;
                    case TextBox:
                        seen.Add("input");
                        break;
                    case ComboBox:
                        seen.Add("select");
                        break;
                    case SegmentedControl:
                        seen.Add("segmented");
                        break;
                    case Menu:
                    case MenuItem:
                        seen.Add("menu");
                        break;
                    case NotificationBar:
                        seen.Add("notification");
                        break;
                    case Dialog:
                        seen.Add("dialog");
                        break;
                }

                if (visual is Control c)
                {
                    if (c.ContextMenu is not null || c.ContextFlyout is not null)
                    {
                        seen.Add("context menu");
                    }

                    if (ToolTip.GetTip(c) is not null)
                    {
                        seen.Add("tooltip");
                    }
                }
            }

            window.Close();
        }

        string[] expected = ["button", "toggle", "input", "select", "checkbox", "radio", "segmented", "menu", "context menu", "tooltip", "dialog", "notification"];
        Assert.Empty(expected.Except(seen));
    }

    [AvaloniaFact]
    public void TheToolbarSwitchesThemeInkAndHighContrastLive()
    {
        ShellTheme.Apply(Avalonia.Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var window = Open("--lang", "en", "--theme", "light");
        var app = Avalonia.Application.Current!;

        window.SelectTheme(ThemeMode.Dark);
        Assert.Equal(ThemeVariant.Dark, app.ActualThemeVariant);

        window.SelectInk(AppInk.Pdf);
        Assert.Equal(ControlHarness.Token("Raffica.Brush.Ink.Pdf"), ControlHarness.Token("Raffica.Brush.Focus.Ring"));

        window.SetHighContrast(true);
        Assert.Equal(ShellTheme.HighContrastVariant, app.ActualThemeVariant);
        window.SetHighContrast(false);
        Assert.Equal(ThemeVariant.Dark, app.ActualThemeVariant);
        window.Close();
    }

    [AvaloniaFact]
    public void TheNavigationListsEverySectionAndSwitchesThem()
    {
        ShellTheme.Apply(Avalonia.Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var window = Open("--lang", "en");

        Assert.Equal(GallerySections.Names.Count, window.NavigationCount);
        Assert.Equal(GallerySections.Names[0], window.CurrentSection);
        foreach (var name in GallerySections.Names)
        {
            window.ShowSection(name);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(name, window.CurrentSection);
            Assert.NotNull(SectionOf(window));
        }

        window.Close();
    }

    [AvaloniaFact]
    public void TheFoundationsListTheFourSpineWords()
    {
        ShellTheme.Apply(Avalonia.Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var window = Open("--lang", "en", "--section", "foundations");

        var labels = window.GetVisualDescendants().OfType<Raffica.Shell.Frame.SpineLabel>().ToList();
        Assert.Equal(
            [Raffica.Shell.Frame.SuiteWord.Write, Raffica.Shell.Frame.SuiteWord.Sheets, Raffica.Shell.Frame.SuiteWord.Pdf, Raffica.Shell.Frame.SuiteWord.Slides],
            labels.Select(l => l.Word));
        Assert.Equal(["Raffica Write", "Raffica Sheets", "Raffica PDF", "Raffica Slides"], labels.Select(l => l.AppName));
        Assert.All(labels, l =>
        {
            Assert.True(l.IsEffectivelyVisible);
            Assert.Equal(92, l.Bounds.Width, 0.01);
            Assert.False(string.IsNullOrWhiteSpace(l.AppName));
        });
        window.Close();
    }

    private static bool Is(Visual control, string pseudoOrClass) => control is StyledElement e && e.Classes.Contains(pseudoOrClass);

    [AvaloniaTheory]
    [InlineData("en", "Frame parts")]
    [InlineData("de", "Rahmenteile")]
    public void TheFrameSectionShowsEveryB1Part(string lang, string title)
    {
        var previous = (GalleryStrings.Culture, ShellStrings.Culture);
        try
        {
            GalleryStrings.Culture = ShellStrings.Culture = Languages.Resolve(lang, CultureInfo.InvariantCulture);
            ShellTheme.Apply(Avalonia.Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
            Assert.Contains("frame", GallerySections.Names);
            var window = Open("--lang", lang, "--section", "frame");

            // The Files part of Start is made one dispatcher turn after the view is shown and the section forces the states of its rows from a short timer,
            // so the test pumps the dispatcher until a row shows the pointer, or gives up after 10 seconds.
            var waited = Stopwatch.StartNew();
            while (waited.Elapsed < TimeSpan.FromSeconds(10)
                   && !SectionOf(window).GetVisualDescendants().OfType<Border>().Any(b => Is(b, "start-file") && Is(b, ":pointerover")))
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Thread.Sleep(20);
            }

            Assert.Equal("frame", window.CurrentSection);
            Assert.Equal(title, GallerySections.Title("frame"));
            var section = SectionOf(window);
            Assert.Equal("FrameSection", section.GetType().Name);
            var all = section.GetVisualDescendants().ToList();

            // The four spine words.
            Assert.Equal(
                [SuiteWord.Write, SuiteWord.Sheets, SuiteWord.Pdf, SuiteWord.Slides],
                all.OfType<SpineLabel>().Select(l => l.Word));

            // Quick access: Save, Undo and Redo.
            Assert.Equal(["PART_Quick0", "PART_Quick1", "PART_Quick2"], all.OfType<QuickAccessBar>().Single().GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("PART_Quick", StringComparison.Ordinal) == true).Select(b => b.Name));

            // Chips at rest, hover, current, unsaved and focused.
            var chips = all.OfType<DocumentTabItem>().ToList();
            Assert.True(chips.Count >= 5);
            Assert.Contains(chips, c => !c.IsSelected && !c.Model.IsDirty && !Is(c, ":pointerover") && !Is(c, ":keyboard-focus"));
            Assert.Contains(chips, c => Is(c, ":pointerover"));
            Assert.Contains(chips, c => c.IsSelected);
            Assert.Contains(chips, c => c.Model.IsDirty);
            Assert.Contains(chips, c => Is(c, ":keyboard-focus"));

            // The command tabs at rest, hover and current, and File.
            var tabs = all.OfType<Button>().Where(b => b.GetType().Name == "RibbonTabButton").ToList();
            Assert.Single(tabs, t => Is(t, "file"));
            var commandTabs = tabs.Where(t => Is(t, "ribbon-tab")).ToList();
            Assert.Contains(commandTabs, t => Is(t, "active") && Is(t, "current"));
            Assert.Contains(commandTabs, t => !Is(t, "active") && Is(t, ":pointerover"));
            Assert.Contains(commandTabs, t => !Is(t, "active") && !Is(t, ":pointerover"));

            // A corner arrow.
            Assert.Contains(all.OfType<Button>(), b => Is(b, "ribbon-launcher") && b.IsEffectivelyVisible);

            // Side tabs at the left and at the right: rest, hover, current and disabled.
            foreach (var side in new[] { PaneSide.Left, PaneSide.Right })
            {
                var sideTabs = all.OfType<SideIndex>().Single(i => i.Side == side).GetVisualDescendants().OfType<SideTab>().ToList();
                Assert.Equal(4, sideTabs.Count);
                Assert.Single(sideTabs, t => t.IsCurrent);
                Assert.Single(sideTabs, t => !t.IsEnabled);
                Assert.Single(sideTabs, t => Is(t, ":pointerover"));
                Assert.Single(sideTabs, t => t.IsEnabled && !t.IsCurrent && !Is(t, ":pointerover"));
            }

            // A pane with the count and the close button in its header and a footer; its rows at rest, hover and selected.
            var panes = all.OfType<Pane>().ToList();
            Assert.Equal(2, panes.Count);
            Assert.All(panes, pane =>
            {
                Assert.NotNull(pane.Count);
                Assert.NotNull(pane.CloseCommand);
                Assert.NotNull(pane.Footer);
                Assert.Contains(ControlHarness.Descendants(pane).OfType<Button>(), b => b.Name == "PART_Close" && b.IsEffectivelyVisible);
            });
            var paneRows = all.OfType<ListBoxItem>().Where(i => i.GetVisualAncestors().OfType<ListBox>().Any(l => Is(l, "pane-rows"))).ToList();
            Assert.True(paneRows.Count >= 3);
            Assert.Contains(paneRows, r => r.IsSelected);
            Assert.Contains(paneRows, r => Is(r, ":pointerover"));
            Assert.Contains(paneRows, r => !r.IsSelected && !Is(r, ":pointerover"));

            // The quiet button, with its states.
            Assert.True(all.OfType<Button>().Count(b => Is(b, "quiet") && b.IsEffectivelyVisible && !Is(b, "start-act")) >= 2);

            // Status items at rest, hover, on and disabled, with a switch, and the page field.
            var items = all.OfType<StatusItem>().Where(i => i.Command is not null || i.Text is not null).ToList();
            Assert.Contains(items, i => i.IsEnabled && !Is(i, ":pointerover") && !Is(i, "checked"));
            Assert.Contains(items, i => Is(i, ":pointerover"));
            Assert.Contains(items, i => Is(i, "switch") && Is(i, "checked"));
            Assert.Contains(items, i => !i.IsEnabled);
            Assert.Single(all.OfType<StatusPageField>());

            // The search field with its keycap.
            var search = all.OfType<SearchField>().Single();
            var keycap = ControlHarness.Descendants(search).OfType<Border>().Single(b => b.Name == "PART_Keycap");
            Assert.True(keycap.IsEffectivelyVisible);
            Assert.False(string.IsNullOrWhiteSpace(ControlHarness.Descendants(keycap).OfType<TextBlock>().Single().Text));

            // A Start tile and file rows at rest, hover, with the keyboard and pinned.
            Assert.Contains(all.OfType<Button>(), b => Is(b, "start-tile"));
            var rows = all.OfType<Button>().Where(b => Is(b, "start-row")).ToList();
            Assert.True(rows.Count >= 4);
            var rowBoxes = rows.Select(r => r.GetVisualAncestors().OfType<Border>().First(b => Is(b, "start-file"))).ToList();
            Assert.Contains(rowBoxes, b => Is(b, ":pointerover"));
            Assert.Contains(rows, r => Is(r, ":focus-visible"));
            Assert.Contains(rowBoxes, b => !Is(b, ":pointerover") && !Is(b, ":focus-within"));
            Assert.Contains(all.OfType<Button>(), b => Is(b, "start-act") && Is(b, "pinned"));

            window.Close();
        }
        finally
        {
            (GalleryStrings.Culture, ShellStrings.Culture) = previous;
        }
    }

    [AvaloniaFact]
    public void TheFoundationsShowEveryColourTokenAndTheIconsAtBothSizes()
    {
        ShellTheme.Apply(Avalonia.Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var window = Open("--lang", "en", "--section", "foundations");

        var swatches = window.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "Swatch").ToList();
        Assert.Equal(TokenFile.LoadBrushes("Light").Count, swatches.Count);
        Assert.Equal(TokenFile.LoadBrushes("Light").Keys.Order(), FoundationsSection.Tokens.Order());
        Assert.All(swatches, s => Assert.IsAssignableFrom<ISolidColorBrush>(s.Background));

        var icons = window.GetVisualDescendants().OfType<StrokeIcon>().ToList();
        Assert.Contains(icons, i => i.Size == 16);
        Assert.Contains(icons, i => i.Size == 20);
        Assert.All(icons, i => Assert.NotNull(i.Data));
        window.Close();
    }
}
