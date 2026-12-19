using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Raffica.Shell.Theming;
using Xunit;

namespace Raffica.Shell.Tests.Tokens;

public sealed class ShellThemeTests
{
    [AvaloniaFact]
    public void InkFollowsTheChosenAppAndTheActualVariant()
    {
        var app = Application.Current!;

        ShellTheme.Apply(app, ThemeMode.Dark, AppInk.Sheets, forceHighContrast: false);
        Assert.Equal(Color.Parse("#7CCBA2"), Brush(app, "Raffica.Brush.Ink").Color);
        Assert.Equal(Color.Parse("#7CCBA2"), Brush(app, "Raffica.Brush.Focus.Ring").Color);

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Sheets, forceHighContrast: false);
        Assert.Equal(Color.Parse("#1E6B47"), Brush(app, "Raffica.Brush.Ink").Color);
        Assert.Equal(Color.Parse("#1E6B47"), (Color)Resource(app, "Raffica.Color.Ink"));
    }

    [AvaloniaFact]
    public void InkIsResolvedAgainWhenTheVariantChanges()
    {
        var app = Application.Current!;
        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Pdf, forceHighContrast: false);
        Assert.Equal(Color.Parse("#5E1A3E"), Brush(app, "Raffica.Brush.Ink").Color);

        app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        Assert.Equal(Color.Parse("#E5A4C5"), Brush(app, "Raffica.Brush.Ink").Color);
    }

    [AvaloniaTheory]
    [InlineData(AppInk.Write, ThemeMode.Light)]
    [InlineData(AppInk.Write, ThemeMode.Dark)]
    [InlineData(AppInk.Pdf, ThemeMode.Light)]
    [InlineData(AppInk.Pdf, ThemeMode.Dark)]
    public void BrandAndTintsFollowTheInkAndTheVariant(AppInk ink, ThemeMode mode)
    {
        var app = Application.Current!;

        ShellTheme.Apply(app, mode, ink, forceHighContrast: false);

        AssertRunTimeBrushes(app, ink, dark: mode == ThemeMode.Dark);
    }

    [AvaloniaFact]
    public void BrandAndTintsAreResolvedAgainWhenTheVariantChanges()
    {
        var app = Application.Current!;
        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        Assert.Equal(Color.Parse("#E8ECF0"), Brush(app, "Raffica.Brush.Tint").Color);
        Assert.Equal(Colors.Transparent, Brush(app, "Raffica.Brush.Brand.Edge").Color);

        app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        Assert.Equal(Color.Parse("#33363A"), Brush(app, "Raffica.Brush.Tint").Color);
        Assert.Equal(Color.Parse("#3D444E"), Brush(app, "Raffica.Brush.Tint.Strong").Color);
        Assert.Equal(Color.Parse("#628ECB"), Brush(app, "Raffica.Brush.Brand.Edge").Color);
        Assert.Equal(Color.Parse("#1D4F91"), Brush(app, "Raffica.Brush.Brand").Color);
        AssertRunTimeBrushes(app, AppInk.Write, dark: true);
    }

    [AvaloniaFact]
    public void HighContrastTakesTheBrandAndTintsOfTheSet()
    {
        var app = Application.Current!;

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: true);

        Assert.Equal(Color.Parse("#FFFF00"), Brush(app, "Raffica.Brush.Brand").Color);
        Assert.Equal(Color.Parse("#FFFFFF"), Brush(app, "Raffica.Brush.Brand.Hover").Color);
        Assert.Equal(Color.Parse("#FFFF00"), Brush(app, "Raffica.Brush.Brand.Edge").Color);
        Assert.Equal(Color.Parse("#2B2B00"), Brush(app, "Raffica.Brush.Tint").Color);
        Assert.Equal(Color.Parse("#4D4D00"), Brush(app, "Raffica.Brush.Tint.Strong").Color);

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
    }

    /// <summary>The streaks of the spine label are the app's dark-theme ink in both themes, as in the app icon (B1 spec 4.1 and 5).</summary>
    [AvaloniaTheory]
    [InlineData(AppInk.Write, ThemeMode.Light)]
    [InlineData(AppInk.Write, ThemeMode.Dark)]
    [InlineData(AppInk.Sheets, ThemeMode.Light)]
    [InlineData(AppInk.Sheets, ThemeMode.Dark)]
    [InlineData(AppInk.Pdf, ThemeMode.Light)]
    [InlineData(AppInk.Pdf, ThemeMode.Dark)]
    [InlineData(AppInk.Slides, ThemeMode.Light)]
    [InlineData(AppInk.Slides, ThemeMode.Dark)]
    public void TheStreakIsTheDarkInkOfTheApp(AppInk ink, ThemeMode mode)
    {
        var app = Application.Current!;

        ShellTheme.Apply(app, mode, ink, forceHighContrast: false);

        Assert.Equal(TokenFile.Load("Dark")["Ink." + ink], Brush(app, "Raffica.Brush.Brand.Streak").Color);
        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
    }

    [AvaloniaFact]
    public void InHighContrastTheStreakIsHighlightText()
    {
        var app = Application.Current!;

        ShellTheme.Apply(app, ThemeMode.Dark, AppInk.Pdf, forceHighContrast: true);

        Assert.Equal(TokenFile.Load("HighContrast")["Text.OnBrand"], Brush(app, "Raffica.Brush.Brand.Streak").Color);
        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
    }

    [AvaloniaFact]
    public void ForcedHighContrastTakesTheTokensFromTheHighContrastSet()
    {
        var app = Application.Current!;

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        Assert.Equal(Color.Parse("#FFFFFF"), Brush(app, "Raffica.Brush.Surface.Field").Color);

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write, forceHighContrast: true);
        Assert.Equal(Color.Parse("#000000"), Brush(app, "Raffica.Brush.Surface.Field").Color);

        // The paper of a Start preview is the system's window colour of the set, not white (it carries no document there).
        Assert.Equal(Color.Parse("#000000"), Brush(app, "Raffica.Brush.Surface.Paper").Color);
        Assert.Equal(Color.Parse("#FFFF00"), Brush(app, "Raffica.Brush.Ink").Color);

        ShellTheme.Apply(app, ThemeMode.Dark, AppInk.Write, forceHighContrast: false);
        Assert.Equal(Color.Parse("#1B1A17"), Brush(app, "Raffica.Brush.Surface.Field").Color);
    }

    [AvaloniaFact]
    public void WithoutAPlatformRequestHighContrastStaysOff()
    {
        var app = Application.Current!;

        ShellTheme.Apply(app, ThemeMode.Light, AppInk.Write);

        Assert.Equal(Color.Parse("#FFFFFF"), Brush(app, "Raffica.Brush.Surface.Field").Color);
    }

    private static void AssertRunTimeBrushes(Application app, AppInk ink, bool dark)
    {
        var tokens = TokenFile.Load(dark ? "Dark" : "Light");
        var accent = tokens["Ink." + ink];
        var brand = tokens["Brand." + ink];
        var sheet = tokens["Surface.Band"];

        Assert.Equal(brand, Brush(app, "Raffica.Brush.Brand").Color);
        Assert.Equal(brand, (Color)Resource(app, "Raffica.Color.Brand"));
        Assert.Equal(InkMix.PrimaryHover(brand), Brush(app, "Raffica.Brush.Brand.Hover").Color);
        Assert.Equal(dark ? InkMix.PrimaryEdge(accent, brand) : Colors.Transparent, Brush(app, "Raffica.Brush.Brand.Edge").Color);
        Assert.Equal(InkMix.Tint(accent, sheet, dark), Brush(app, "Raffica.Brush.Tint").Color);
        Assert.Equal(InkMix.TintStrong(accent, sheet, dark), Brush(app, "Raffica.Brush.Tint.Strong").Color);
    }

    private static SolidColorBrush Brush(Application app, string key) =>
        Assert.IsType<SolidColorBrush>(Resource(app, key));

    private static object Resource(Application app, string key)
    {
        Assert.True(app.TryGetResource(key, app.ActualThemeVariant, out var value), key + " is not defined.");
        return value!;
    }
}
