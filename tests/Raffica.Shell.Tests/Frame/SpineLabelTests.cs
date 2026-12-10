using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Gallery;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Tests.Controls;
using Xunit;
using Path = Avalonia.Controls.Shapes.Path;

namespace Raffica.Shell.Tests.Frame;

public sealed partial class SpineLabelTests
{
    private const string WriteName = "Raffica Write: start page";

    private static readonly SuiteWord[] Words = [SuiteWord.Write, SuiteWord.Sheets, SuiteWord.Pdf, SuiteWord.Slides];

    private static (Window Window, SpineLabel Label) Show(SuiteWord word, ThemeMode mode = ThemeMode.Light)
    {
        // The title bar is 36 high; the label stretches to the height of its row.
        var label = new SpineLabel { Word = word, AppName = WriteName };
        var host = new Border { Height = 36, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Child = label };
        var window = ControlHarness.Show(host, mode);
        ControlHarness.Settle(window);
        return (window, label);
    }

    [AvaloniaFact]
    public void EveryWordFitsTheFixedWidth()
    {
        foreach (var word in Words)
        {
            var (window, label) = Show(word);

            Assert.Equal(92, label.Bounds.Width, 0.01);
            Assert.Equal(36, label.Bounds.Height, 0.01);

            var path = ControlHarness.Part<Path>(label, "PART_Word");
            var geometry = Assert.IsType<StreamGeometry>(Application.Current!.FindResource("Raffica.Geometry.Spine." + word));
            Assert.Same(geometry, path.Data);

            // The word is set at x 29 (padding 9 + streaks 16 + gap 4); 1 px is allowed left of it for the italic overhang and
            // 6 px stay free on the right of the 92 px label.
            var origin = path.TranslatePoint(default, label)!.Value;
            Assert.Equal(29, origin.X, 0.01);
            Assert.InRange(origin.X + geometry.Bounds.Left, 28, 86);
            Assert.InRange(origin.X + geometry.Bounds.Right, 28, 86);
            window.Close();
        }
    }

    [Fact]
    public void SheetsIsTheWidestWord()
    {
        var advances = Advances();

        Assert.Equal(["Write", "Sheets", "Pdf", "Slides"], advances.Keys.ToArray());
        Assert.InRange(advances["Sheets"], 48, 50);
        Assert.All(advances, a => Assert.True(a.Value <= advances["Sheets"], $"{a.Key} ({a.Value}) is wider than Sheets"));
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheFocusRingLiesInsideTheLabel(ThemeMode mode)
    {
        // The label stands at x 0, y 0 of the window (no inset on Windows and Linux), so the shared ring, 4 px outside the control,
        // would be cut by the window edge: the label draws its ring inside its bounds, in the ring's brush and thickness.
        var (window, label) = Show(SuiteWord.Write, mode);

        ControlHarness.KeyboardFocus(window, label);

        var layer = AdornerLayer.GetAdornerLayer(label)!;
        var ring = Assert.IsType<Border>(Assert.Single(layer.Children));
        Assert.Equal(new Thickness(2), ring.BorderThickness);
        ControlHarness.AssertToken("Raffica.Brush.Focus.Ring", ring.BorderBrush, "ring");
        // The focus-ring brush is the ink, the brand fill itself in light: a ring in the word's colour inside it is what shows.
        var inner = Assert.IsType<Border>(ring.Child);
        Assert.Equal(new Thickness(2), inner.BorderThickness);
        ControlHarness.AssertToken("Raffica.Brush.Text.OnBrand", inner.BorderBrush, "inner ring");
        var origin = ring.TranslatePoint(default, label)!.Value;
        Assert.True(origin.X >= 0 && origin.Y >= 0, $"the ring starts at {origin}, outside the label");
        Assert.True(origin.X + ring.Bounds.Width <= label.Bounds.Width + 0.01, "the ring ends right of the label");
        Assert.True(origin.Y + ring.Bounds.Height <= label.Bounds.Height + 0.01, "the ring ends below the label");
        Assert.True(ring.Bounds.Width > 80 && ring.Bounds.Height > 28, "the ring goes round the label, not a part of it");
    }

    [AvaloniaFact]
    public void TheLabelIsAButtonNamedForItsApp()
    {
        var (window, label) = Show(SuiteWord.Write);
        var clicks = 0;
        label.Click += (_, _) => clicks++;

        Assert.IsAssignableFrom<Button>(label);
        Assert.Equal(WriteName, AutomationProperties.GetName(label));
        Assert.Equal(AutomationControlType.Button, ControlAutomationPeer.CreatePeerForElement(label).GetAutomationControlType());
        Assert.Equal(WriteName, Assert.IsType<TooltipContent>(ToolTip.GetTip(label)).Title);
        Assert.Equal(WindowDecorationsElementRole.User, WindowDecorationProperties.GetElementRole(label));

        ControlHarness.KeyboardFocus(window, label);
        Assert.True(label.IsKeyboardFocusWithin);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        ControlHarness.Settle(window);
        Assert.Equal(1, clicks);

        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        ControlHarness.Settle(window);
        Assert.Equal(2, clicks);

        // The name follows the app's string.
        label.AppName = "Raffica PDF: Startseite";
        Assert.Equal("Raffica PDF: Startseite", AutomationProperties.GetName(label));
        Assert.Equal("Raffica PDF: Startseite", Assert.IsType<TooltipContent>(ToolTip.GetTip(label)).Title);

        // No empty tooltip: a label without its app's string has none, from the start or when the string is cleared.
        Assert.Null(ToolTip.GetTip(new SpineLabel()));
        label.AppName = string.Empty;
        Assert.Null(ToolTip.GetTip(label));
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheLabelUsesTheBrandAndStreakBrushes(ThemeMode mode)
    {
        var (window, label) = Show(SuiteWord.Sheets, mode);

        var fill = ControlHarness.Part<Border>(label, "PART_Fill");
        ControlHarness.AssertToken("Raffica.Brush.Brand", fill.Background, "fill");
        Assert.Equal(default, fill.CornerRadius);
        Assert.Equal(label.Bounds.Size, fill.Bounds.Size);

        var streaks = ControlHarness.Part<Path>(label, "PART_Streaks");
        ControlHarness.AssertToken("Raffica.Brush.Brand.Streak", streaks.Stroke, "streaks");
        Assert.Equal(2.2, streaks.StrokeThickness, 0.001);
        Assert.Equal(PenLineCap.Round, streaks.StrokeLineCap);
        Assert.Null(streaks.Fill);
        Assert.Equal(new Size(16, 12), streaks.Bounds.Size);
        var at = streaks.TranslatePoint(default, label)!.Value;
        Assert.Equal(9, at.X, 0.01);
        Assert.Equal(12, at.Y, 0.01); // centred in the 36 px bar

        var word = ControlHarness.Part<Path>(label, "PART_Word");
        ControlHarness.AssertToken("Raffica.Brush.Text.OnBrand", word.Fill, "word");
        Assert.Null(word.Stroke);

        StateMatrix.Force(label, ":pointerover");
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.Brand.Hover", ControlHarness.Part<Border>(label, "PART_Fill").Background, "hover fill");
    }

    [AvaloniaFact]
    public void HighContrastDrawsTheWordAndStreaksInHighlightText()
    {
        var (window, label) = Show(SuiteWord.Write);
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: true);
        try
        {
            ControlHarness.Settle(window);
            var highlightText = TokenFileColor("Text.OnBrand");
            Assert.Equal(TokenFileColor("Brand.Write"), ControlHarness.Strict(ControlHarness.Part<Border>(label, "PART_Fill").Background));
            Assert.Equal(highlightText, ControlHarness.Strict(ControlHarness.Part<Path>(label, "PART_Streaks").Stroke));
            Assert.Equal(highlightText, ControlHarness.Strict(ControlHarness.Part<Path>(label, "PART_Word").Fill));
        }
        finally
        {
            ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        }

        static Color TokenFileColor(string name) => Tokens.TokenFile.Load("HighContrast")[name];
    }

    /// <summary>The advance of each word in px, from the comments the tool writes into the generated file.</summary>
    private static Dictionary<string, double> Advances()
    {
        var text = File.ReadAllText(RepoPaths.Combine("src", "Raffica.Shell", "Styles", "SpineWords.axaml"));
        return AdvanceComment().Matches(text).ToDictionary(
            m => m.Groups["word"].Value,
            m => double.Parse(m.Groups["advance"].Value, CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"<!-- Raffica\.Geometry\.Spine\.(?<word>[A-Za-z]+): advance (?<advance>[0-9]+(?:\.[0-9]+)?) px")]
    private static partial Regex AdvanceComment();
}
