using Avalonia.Media;

namespace Raffica.Shell.Theming;

/// <summary>
/// The colour mixes of the B1 spec (Docs/superpowers/specs/2026-12-09-shell-redesign-b1-design.md, section 4.1): CSS
/// <c>color-mix</c> in sRGB, each channel rounded half away from zero, as the design canvas computed them. <see cref="ShellTheme"/>
/// makes the tints and the primary button's hover and edge with it, and the contrast tests check the same colours.
/// </summary>
public static class InkMix
{
    /// <summary><paramref name="share"/> of <paramref name="a"/> and the rest of <paramref name="b"/>, per channel; alpha is opaque.</summary>
    public static Color Mix(Color a, double share, Color b) => Color.FromRgb(
        Channel(a.R, share, b.R), Channel(a.G, share, b.G), Channel(a.B, share, b.B));

    /// <summary>The tint of a selected row and of a tile that is on: 9 % accent in light, 12 % in dark, mixed into the sheet.</summary>
    public static Color Tint(Color accent, Color sheet, bool dark) => Mix(accent, dark ? 0.12 : 0.09, sheet);

    /// <summary>Tint 2, of a text selection and a pressed control: 16 % accent in light, 22 % in dark.</summary>
    public static Color TintStrong(Color accent, Color sheet, bool dark) => Mix(accent, dark ? 0.22 : 0.16, sheet);

    /// <summary>The 1 px edge of the primary button in dark: 62 % of the dark accent mixed into the brand ink.</summary>
    public static Color PrimaryEdge(Color darkAccent, Color brand) => Mix(darkAccent, 0.62, brand);

    /// <summary>The primary button under the pointer: 85 % brand ink with black.</summary>
    public static Color PrimaryHover(Color brand) => Mix(brand, 0.85, Colors.Black);

    private static byte Channel(byte a, double share, byte b) =>
        (byte)Math.Round((a * share) + (b * (1 - share)), MidpointRounding.AwayFromZero);
}
