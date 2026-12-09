using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

public sealed class FontResourcesTests
{
    [AvaloniaTheory]
    [InlineData("avares://Raffica.Shell/Assets/Fonts#Source Sans 3", "Source Sans 3")]
    [InlineData("avares://Raffica.Shell/Assets/Fonts/Barlow/Unhinted#Barlow Semi Condensed", "Barlow Semi Condensed")]
    [InlineData("avares://Raffica.Shell/Assets/Fonts/Barlow/Hinted#Barlow Semi Condensed", "Barlow Semi Condensed")]
    [InlineData("avares://Raffica.Shell/Assets/Fonts#Carlito", "Carlito")]
    public void EveryFamilyResolvesFromTheShellAssembly(string uri, string family)
    {
        var typeface = new Typeface(new FontFamily(uri));

        Assert.True(FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs));
        Assert.StartsWith(family, glyphs.FamilyName);
    }

    [AvaloniaTheory]
    [InlineData("Raffica.Font.Ui", "Source Sans 3")]
    [InlineData("Raffica.Font.Index", "Barlow Semi Condensed")]
    [InlineData("Raffica.Font.FieldCode", "Barlow Semi Condensed")]
    [InlineData("Raffica.Font.Document", "Carlito")]
    public void TheFontResourcesPointToTheEmbeddedFamilies(string key, string family)
    {
        Assert.True(Application.Current!.TryGetResource(key, Application.Current!.ActualThemeVariant, out var value));

        var font = Assert.IsType<FontFamily>(value);
        Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(font), out var glyphs));
        Assert.StartsWith(family, glyphs.FamilyName);
    }

    [AvaloniaTheory]
    [InlineData("Raffica.Font.Index")]
    [InlineData("Raffica.Font.FieldCode")]
    public void TheIndexFaceIsTheHintedFileOnLinuxOnly(string key)
    {
        // Windows and macOS take Barlow without its hinting program (the start of the PDF app); on Linux FreeType would hint the
        // unhinted face itself and merge the dot of the i with its stem, so Linux keeps the upstream file (Assets/Fonts/SOURCES.md).
        Assert.True(Application.Current!.TryGetResource(key, Application.Current!.ActualThemeVariant, out var value));

        var font = Assert.IsType<FontFamily>(value);
        var expected = OperatingSystem.IsLinux() ? "/Assets/Fonts/Barlow/Hinted" : "/Assets/Fonts/Barlow/Unhinted";
        Assert.Contains(expected, font.Key!.Source.ToString(), StringComparison.Ordinal);
    }
}
