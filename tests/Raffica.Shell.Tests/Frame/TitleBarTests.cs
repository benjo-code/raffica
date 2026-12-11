using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Gallery;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class TitleBarTests
{
    private static (Window Window, TitleBar Bar) Show(Action<TitleBar>? configure = null, ThemeMode mode = ThemeMode.Light)
    {
        var bar = new TitleBar { VerticalAlignment = VerticalAlignment.Top };
        configure?.Invoke(bar);
        var window = ControlHarness.Show(bar, mode);
        window.Width = 1200;
        ControlHarness.Settle(window);
        return (window, bar);
    }

    private static Button Caption(TitleBar bar, string name) => ControlHarness.Part<Button>(bar, "PART_Caption" + name);

    [AvaloniaFact]
    public void TitleBarIs36High()
    {
        var (_, bar) = Show();

        Assert.Equal(36, bar.Bounds.Height, 0.01);
    }

    [AvaloniaFact]
    public void CaptionButtonsAre46By36()
    {
        // macOS has the system's window buttons instead (ShowCaptionButtons is false there by default).
        var (window, bar) = Show(b => b.ShowCaptionButtons = true);

        foreach (var name in new[] { "Minimize", "Maximize", "Close" })
        {
            var button = Caption(bar, name);
            Assert.Equal(46, button.Bounds.Width, 0.01);
            Assert.Equal(36, button.Bounds.Height, 0.01);
            Assert.Equal(new Avalonia.CornerRadius(0), button.CornerRadius);
        }

        Assert.Equal(ShellStrings.Minimize, Avalonia.Automation.AutomationProperties.GetName(Caption(bar, "Minimize")));
        Assert.Equal(ShellStrings.Maximize, Avalonia.Automation.AutomationProperties.GetName(Caption(bar, "Maximize")));

        // The window decorations are the borderless-with-resize mode and the buttons carry their roles.
        // (macOS keeps the system's decorations: PrepareWindow leaves them alone there.)
        Assert.Equal(OperatingSystem.IsMacOS() ? WindowDecorations.Full : WindowDecorations.BorderOnly, window.WindowDecorations);
        Assert.Equal(WindowDecorationsElementRole.CloseButton, WindowDecorationProperties.GetElementRole(Caption(bar, "Close")));
        Assert.Equal(WindowDecorationsElementRole.MinimizeButton, WindowDecorationProperties.GetElementRole(Caption(bar, "Minimize")));
        Assert.Equal(WindowDecorationsElementRole.MaximizeButton, WindowDecorationProperties.GetElementRole(Caption(bar, "Maximize")));
        Assert.Equal(WindowDecorationsElementRole.TitleBar, WindowDecorationProperties.GetElementRole(ControlHarness.Part<Border>(bar, "PART_Host")));
        Assert.Equal(WindowDecorationsElementRole.User, WindowDecorationProperties.GetElementRole(bar.Search));
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void CloseButtonHoverIsNotRed(ThemeMode mode)
    {
        var (window, bar) = Show(b => b.ShowCaptionButtons = true, mode);
        var close = Caption(bar, "Close");
        var normal = ControlHarness.Presenter(close);
        Assert.Equal(Avalonia.Media.Colors.Transparent, ControlHarness.ColorOf(normal.Background));

        StateMatrix.Force(close, ":pointerover");
        ControlHarness.Settle(window);

        var hover = ControlHarness.Strict(ControlHarness.Presenter(close).Background);
        Assert.Equal(ControlHarness.Token("Raffica.Brush.State.Hover"), hover);
        Assert.NotEqual(ControlHarness.Token("Raffica.Brush.Danger"), hover);
        Assert.True(Math.Max(hover.R, Math.Max(hover.G, hover.B)) - Math.Min(hover.R, Math.Min(hover.G, hover.B)) <= 16, "a neutral hover is a grey, never red");
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, false)]
    [InlineData(ThemeMode.Dark, false)]
    [InlineData(ThemeMode.Light, true)]
    public void TheRuleAfterQuickAccessIsTheSheetEdgeSoItReadsOnTheBoard(ThemeMode mode, bool highContrast)
    {
        // The rule stands on the board, not inside a sheet: Rule (#DDD9D0 on the board #E5E2DC, about 1.1:1) vanished in light; the board's
        // own mix (text 22 %, about #B9B6B1) is closest to the sheet edge, which also draws the current chip on the same board.
        var (window, bar) = Show(b => TitleBarPlaces.Fill(b, ["Annual report.docx"]), mode);
        if (highContrast)
        {
            ShellTheme.Apply(Application.Current!, mode, AppInk.Write, forceHighContrast: true);
        }

        try
        {
            ControlHarness.Settle(window);
            var rule = ControlHarness.Part<Border>(bar, "PART_Rule");
            Assert.True(rule.IsEffectivelyVisible);
            ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", rule.Background, "rule after quick access");
            if (!highContrast)
            {
                Assert.NotEqual(ControlHarness.Token("Raffica.Brush.Rule"), ControlHarness.Strict(rule.Background));
            }
        }
        finally
        {
            ShellTheme.Apply(Application.Current!, mode, AppInk.Write, forceHighContrast: false);
        }
    }

    [AvaloniaFact]
    public void ButtonsAreHiddenWhenShowCaptionButtonsIsFalse()
    {
        var (_, bar) = Show(b => b.ShowCaptionButtons = false);

        foreach (var name in new[] { "Minimize", "Maximize", "Close" })
        {
            Assert.False(Caption(bar, name).IsEffectivelyVisible);
            Assert.Equal(0, Caption(bar, name).Bounds.Width);
        }

        // The search field then reaches the right edge region (nothing reserved for the buttons).
        var right = bar.Search.TranslatePoint(new Avalonia.Point(bar.Search.Bounds.Width, 0), bar)!.Value.X;
        Assert.True(right > 1200 - 46 * 3);
    }

    [AvaloniaFact]
    public void TheDefaultsFollowThePlatform()
    {
        // 80 px on macOS (system buttons), none elsewhere; the caption buttons only where the system draws none.
        Assert.Equal(OperatingSystem.IsMacOS() ? 80 : 0, new TitleBar().LeadingInset);
        Assert.Equal(!OperatingSystem.IsMacOS(), new TitleBar().ShowCaptionButtons);
        Assert.True(new TitleBar().ShowQuickAccess);
        Assert.NotNull(new TitleBar().Spine);
        Assert.NotNull(new TitleBar().QuickAccess);
    }

    [AvaloniaFact]
    public void PartsStandAtTheirFixedPlaces()
    {
        var original = ShellStrings.Culture;
        try
        {
            foreach (var culture in new[] { "en", "de" })
            {
                ShellStrings.Culture = CultureInfo.GetCultureInfo(culture);
                foreach (var count in new[] { 1, 3, 20 })
                {
                    var titles = Enumerable.Range(0, count).Select(i => culture == "en" ? $"Annual report {i}.docx" : $"Jahresbericht des Vereins {i}.docx");
                    var (window, bar) = Show(b =>
                    {
                        b.LeadingInset = 0;
                        TitleBarPlaces.Fill(b, titles);
                    });

                    TitleBarPlaces.AssertAt(bar, 0, quickAccess: true);
                    window.Close();
                }
            }
        }
        finally
        {
            ShellStrings.Culture = original;
        }
    }

    [AvaloniaFact]
    public void HidingQuickAccessKeepsTheSpine()
    {
        var (window, bar) = Show(b =>
        {
            b.LeadingInset = 0;
            TitleBarPlaces.Fill(b, ["Annual report.docx", "Minutes.docx"]);
            b.ShowQuickAccess = false;
        });

        TitleBarPlaces.AssertAt(bar, 0, quickAccess: false);
        Assert.False(bar.QuickAccess.IsEffectivelyVisible);
        Assert.False(ControlHarness.Part<Border>(bar, "PART_Rule").IsEffectivelyVisible);
        Assert.Equal(96, TitleBarPlaces.X(bar, TitleBarPlaces.FirstChip(bar)), 0.01);

        bar.ShowQuickAccess = true;
        ControlHarness.Settle(window);
        TitleBarPlaces.AssertAt(bar, 0, quickAccess: true);
    }

    [AvaloniaFact]
    public void EveryInteractivePartIsAUserElement()
    {
        var (_, bar) = Show(b => TitleBarPlaces.Fill(b, Enumerable.Range(0, 30).Select(i => $"Very long document name number {i}.docx")));

        var parts = new List<Control> { bar.Spine, bar.Search, ControlHarness.Part<Button>(bar.Tabs, "PART_New"), ControlHarness.Part<Button>(bar.Tabs, "PART_AllTabs") };
        parts.AddRange(bar.QuickAccess.Children.OfType<Button>());
        var chips = ControlHarness.Descendants(bar.Tabs).OfType<DocumentTabItem>().ToList();
        parts.AddRange(chips);
        parts.AddRange(chips.Select(c => ControlHarness.Part<Button>(c, "PART_Close")));
        Assert.Equal(3, bar.QuickAccess.Children.OfType<Button>().Count());
        Assert.Equal(30, parts.OfType<DocumentTabItem>().Count());
        Assert.Equal(30, parts.Count(p => p.Name == "PART_Close"));
        foreach (var part in parts)
        {
            Assert.Equal(WindowDecorationsElementRole.User, WindowDecorationProperties.GetElementRole(part));
        }

        // The bar itself and the rule are the drag area, not input.
        Assert.Equal(WindowDecorationsElementRole.TitleBar, WindowDecorationProperties.GetElementRole(ControlHarness.Part<Border>(bar, "PART_Host")));
        Assert.NotEqual(WindowDecorationsElementRole.User, WindowDecorationProperties.GetElementRole(ControlHarness.Part<Border>(bar, "PART_Rule")));
    }

    [AvaloniaFact]
    public void TheSearchFieldGivesWayFirst()
    {
        // The chips keep room for one chip of the minimum width (120) with the "+" and the list button (28 each); the search field
        // stays 280 until they would have less, then gives way down to 180.
        const double ChipsRoom = 120 + 28 + 28;
        var (window, bar) = Show(b =>
        {
            b.ShowCaptionButtons = true;
            TitleBarPlaces.Fill(b, ["Annual report.docx"]);
        });
        var seen = new HashSet<string>();
        for (var width = 1400; width >= 560; width -= 10)
        {
            window.Width = width;
            ControlHarness.Settle(window);
            var search = bar.Search.Bounds.Width;
            var chips = bar.Tabs.Bounds.Width;
            Assert.InRange(search, TitleBarMetrics.SearchMin - 0.01, TitleBarMetrics.SearchMax + 0.01);
            if (search > TitleBarMetrics.SearchMax - 0.01)
            {
                seen.Add("max");
                Assert.True(chips >= ChipsRoom - 0.01, $"at {width} the chips have {chips} with the search field at its full width");
            }
            else if (search < TitleBarMetrics.SearchMin + 0.01)
            {
                seen.Add("min");
                Assert.True(chips <= ChipsRoom + 0.01, $"at {width} the search field is at its minimum while the chips have {chips}");
            }
            else
            {
                seen.Add("between");
                Assert.True(Math.Abs(ChipsRoom - chips) < 0.01, $"at {width} the search field has {search} while the chips have {chips}");
            }
        }

        Assert.Equal(["between", "max", "min"], seen.Order());
    }
}
