using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Raffica.Shell.Theming;

namespace Raffica.Shell;

/// <summary>
/// Applies the theme of the shell to an application: light, dark or the system theme, the Windows high-contrast set,
/// and the ink (accent colour) of the app.
/// </summary>
/// <remarks>
/// The high-contrast tokens are an ordinary theme dictionary under the variant <see cref="HighContrastVariant"/>
/// (inheriting Dark), registered on the first request, so every <c>DynamicResource</c> follows a switch at runtime.
/// The keys of <see cref="RunTimeKeys"/> are plain application resources, set from the ink of the app and the actual variant,
/// and set again whenever the actual variant changes: the accent (<c>Raffica.Color.Ink</c>, <c>Raffica.Brush.Ink</c>), the focus
/// ring, the brand ink of the app (<c>Raffica.Color.Brand</c>, <c>Raffica.Brush.Brand</c>), the primary button's hover and edge
/// (<c>Raffica.Brush.Brand.Hover</c>, <c>Raffica.Brush.Brand.Edge</c>, transparent in light), the streaks of the spine label
/// (<c>Raffica.Brush.Brand.Streak</c>, the app's dark-theme ink in both themes, as in the app icon) and the two tints
/// (<c>Raffica.Brush.Tint</c> for selected rows and on states, <c>Raffica.Brush.Tint.Strong</c> for text selections and pressed
/// controls), mixed by <see cref="InkMix"/> from the accent and the sheet. In high contrast the brand is the set's Highlight,
/// the streaks are its HighlightText (<c>Text.OnBrand</c> there) and the tints are dark yellows the set's white text reads on.
/// UI thread only.
/// </remarks>
public static class ShellTheme
{
    /// <summary>The theme variant of Windows high contrast. It inherits Dark, so a resource that is not a token comes from the dark theme.</summary>
    public static readonly ThemeVariant HighContrastVariant = new("HighContrast", ThemeVariant.Dark);

    /// <summary>The colour keys this class sets at run time; they are not in the token dictionaries.</summary>
    public static readonly IReadOnlyList<string> RunTimeKeys =
    [
        "Raffica.Color.Ink",
        "Raffica.Brush.Ink",
        "Raffica.Brush.Focus.Ring",
        "Raffica.Color.Brand",
        "Raffica.Brush.Brand",
        "Raffica.Brush.Brand.Hover",
        "Raffica.Brush.Brand.Edge",
        "Raffica.Brush.Brand.Streak",
        "Raffica.Brush.Tint",
        "Raffica.Brush.Tint.Strong",
    ];

    // High contrast: the brand and the primary edge are the Highlight of the set (Brand.<App> there); the hover is white, as the
    // set's primary button had before B1, so the pointer still shows; the tints are dark yellows white text reads 14.5 and 8.8 : 1 on.
    private static readonly Color HighContrastTint = Color.FromRgb(0x2B, 0x2B, 0x00);
    private static readonly Color HighContrastTintStrong = Color.FromRgb(0x4D, 0x4D, 0x00);
    private static readonly Color HighContrastBrandHover = Colors.White;

    private static Application? s_app;
    private static ThemeMode s_mode;
    private static AppInk s_ink;
    private static bool? s_forceHighContrast;
    private static IPlatformSettings? s_settings;

    /// <summary>
    /// Sets the theme variant and the ink of <paramref name="app"/>. High contrast is used when
    /// <paramref name="forceHighContrast"/> is <see langword="true"/>, or when it is <see langword="null"/> and Windows
    /// asks for it; other platforms report no request.
    /// </summary>
    public static void Apply(Application app, ThemeMode mode, AppInk ink, bool? forceHighContrast = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        Detach();

        s_app = app;
        s_mode = mode;
        s_ink = ink;
        s_forceHighContrast = forceHighContrast;

        if (forceHighContrast ?? SystemRequestsHighContrast(app))
        {
            EnsureHighContrastTokens(app);
            app.RequestedThemeVariant = HighContrastVariant;
        }
        else
        {
            app.RequestedThemeVariant = mode switch
            {
                ThemeMode.Light => ThemeVariant.Light,
                ThemeMode.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }

        ResolveInk(app, ink);
        app.ActualThemeVariantChanged += OnActualThemeVariantChanged;
        if (forceHighContrast is null && OperatingSystem.IsWindows() && app.PlatformSettings is { } settings)
        {
            s_settings = settings;
            settings.ColorValuesChanged += OnColorValuesChanged;
        }
    }

    private static void Detach()
    {
        if (s_app is not null)
        {
            s_app.ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        }

        if (s_settings is not null)
        {
            s_settings.ColorValuesChanged -= OnColorValuesChanged;
            s_settings = null;
        }
    }

    private static bool SystemRequestsHighContrast(Application app) =>
        OperatingSystem.IsWindows() && app.PlatformSettings?.GetColorValues().ContrastPreference == ColorContrastPreference.High;

    private static void EnsureHighContrastTokens(Application app)
    {
        var themes = app.Resources.ThemeDictionaries;
        if (!themes.ContainsKey(HighContrastVariant))
        {
            themes[HighContrastVariant] = new TokensHighContrast();
        }
    }

    private static void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        if (s_app is not null)
        {
            ResolveInk(s_app, s_ink);
        }
    }

    private static void OnColorValuesChanged(object? sender, PlatformColorValues e)
    {
        if (s_app is not null)
        {
            Apply(s_app, s_mode, s_ink, s_forceHighContrast);
        }
    }

    private static void ResolveInk(Application app, AppInk ink)
    {
        var key = "Raffica.Color.Ink." + ink;
        if (!app.TryGetResource(key, app.ActualThemeVariant, out var value) || value is not Color color)
        {
            throw new InvalidOperationException($"The ink token {key} is missing. Add RafficaStyles to the application styles first.");
        }

        var brush = new SolidColorBrush(color);
        app.Resources["Raffica.Color.Ink"] = color;
        app.Resources["Raffica.Brush.Ink"] = brush;
        app.Resources["Raffica.Brush.Focus.Ring"] = brush;

        var variant = app.ActualThemeVariant;
        var brand = Token(app, "Raffica.Color.Brand." + ink);
        app.Resources["Raffica.Color.Brand"] = brand;
        app.Resources["Raffica.Brush.Brand"] = new SolidColorBrush(brand);

        if (variant == HighContrastVariant)
        {
            app.Resources["Raffica.Brush.Brand.Streak"] = new SolidColorBrush(Token(app, "Raffica.Color.Text.OnBrand"));
            app.Resources["Raffica.Brush.Brand.Hover"] = new SolidColorBrush(HighContrastBrandHover);
            app.Resources["Raffica.Brush.Brand.Edge"] = new SolidColorBrush(brand);
            app.Resources["Raffica.Brush.Tint"] = new SolidColorBrush(HighContrastTint);
            app.Resources["Raffica.Brush.Tint.Strong"] = new SolidColorBrush(HighContrastTintStrong);
            return;
        }

        app.Resources["Raffica.Brush.Brand.Streak"] = new SolidColorBrush(Token(app, "Raffica.Color.Ink." + ink, ThemeVariant.Dark));

        var dark = variant == ThemeVariant.Dark;
        var sheet = Token(app, "Raffica.Color.Surface.Band");
        app.Resources["Raffica.Brush.Brand.Hover"] = new SolidColorBrush(InkMix.PrimaryHover(brand));
        app.Resources["Raffica.Brush.Brand.Edge"] = new SolidColorBrush(dark ? InkMix.PrimaryEdge(color, brand) : Colors.Transparent);
        app.Resources["Raffica.Brush.Tint"] = new SolidColorBrush(InkMix.Tint(color, sheet, dark));
        app.Resources["Raffica.Brush.Tint.Strong"] = new SolidColorBrush(InkMix.TintStrong(color, sheet, dark));
    }

    private static Color Token(Application app, string key, ThemeVariant? variant = null) =>
        app.TryGetResource(key, variant ?? app.ActualThemeVariant, out var value) && value is Color color
            ? color
            : throw new InvalidOperationException($"The token {key} is missing. Add RafficaStyles to the application styles first.");
}
