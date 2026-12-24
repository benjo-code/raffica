using System.Diagnostics;
using System.Text;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class TextShaperTests
{
    private const float Size = 14.667f;

    // Caladea has no glyph for U+25AA and U+25AB is in neither shipped face; Carlito has U+25AA.
    private const string Square = "\u25AA";

    private sealed class FakeFonts(Func<int, FontFace?>? match = null) : ISystemFonts
    {
        public List<int> Asked { get; } = [];

        public FontFace? Match(string family, bool bold, bool italic) => null;

        public FontFace? MatchCharacter(int codepoint, bool bold, bool italic)
        {
            Asked.Add(codepoint);
            return match?.Invoke(codepoint);
        }
    }

    private static readonly FontFace s_carlito = FontCatalog.CreateShipped(new FakeFonts()).Resolve("Calibri", false, false);

    private static FontSpec Font(string family = "Calibri") => new(family, 11, false, false, false, false, 0xFF000000);

    private static TextShaper Shaper(FakeFonts? fonts = null) => new(FontCatalog.CreateShipped(fonts ?? new FakeFonts()));

    [Fact]
    public void TheMaxDigitWidthOfCalibri11Is7() => Assert.Equal(7f, Shaper().MaxDigitWidth(Font(), Size));

    [Fact]
    public void ATextThatFitsIsShapedWhole()
    {
        var shaper = Shaper();

        var shaped = shaper.Shape("Total", Font(), Size, 500);

        Assert.False(shaped.IsCut);
        Assert.Single(shaped.Runs);
        Assert.InRange(shaped.Width, 20, 45);
        Assert.True(shaped.Ascent > 0 && shaped.Descent > 0);
        Assert.Same(shaped, shaper.Shape("Total", Font(), Size, 500));
        Assert.NotSame(shaped, shaper.Shape("Total", Font(), Size * 2, 500));
    }

    [Fact]
    public void AnEmptyTextHasNoRuns()
    {
        var shaped = Shaper().Shape("", Font(), Size, 100);

        Assert.Empty(shaped.Runs);
        Assert.Equal(0, shaped.Width);
        Assert.False(shaped.IsCut);
    }

    [Fact]
    public void ALongTextIsShapedOnlyAsFarAsItShows()
    {
        var shaper = Shaper();
        var texts = Enumerable.Range(0, 100).Select(i => i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture) + new string('a', 32_764)).ToArray();
        _ = shaper.Shape("warm up", Font(), Size, 100);

        var watch = Stopwatch.StartNew();
        foreach (var text in texts)
        {
            var shaped = shaper.Shape(text, Font(), Size, 100);
            Assert.True(shaped.IsCut);
            Assert.InRange(shaped.Width, 100, 130);
        }

        Assert.InRange(watch.ElapsedMilliseconds, 0, 500);
    }

    [Fact]
    public void ATextOfZeroWidthCharactersIsShapedToItsEnd()
    {
        var shaped = Shaper().Shape(new string('\u200B', 5000) + "x", Font(), Size, 100);

        Assert.False(shaped.IsCut);
        Assert.InRange(shaped.Width, 1, 20);
    }

    [Fact]
    public void AMissingGlyphUsesTheFallbackFace()
    {
        var fonts = new FakeFonts(_ => s_carlito);
        var shaper = Shaper(fonts);

        var shaped = shaper.Shape("a" + Square, Font("Cambria"), Size, 500);

        Assert.Equal([0x25AA], fonts.Asked);
        Assert.Equal(2, shaped.Runs.Count);
        var expected = shaper.Shape("a", Font("Cambria"), Size, 500).Width + shaper.Shape(Square, Font(), Size, 500).Width;
        Assert.Equal(expected, shaped.Width, 0.01f);
    }

    [Fact]
    public void AFallbackFaceFoundOnceServesTheOtherCharactersItHas()
    {
        var fonts = new FakeFonts(_ => s_carlito);
        var shaper = Shaper(fonts);

        _ = shaper.Shape(Square, Font("Cambria"), Size, 500);
        var shaped = shaper.Shape(Square + " " + Square, Font("Cambria"), Size, 500);

        Assert.Single(fonts.Asked);

        // The space between two characters of the fallback face stays in their run, so a right-to-left script keeps its word order.
        Assert.Single(shaped.Runs);
    }

    [Fact]
    public void AnEmojiWithVariationSelectorIsOneCluster()
    {
        var fonts = new FakeFonts();

        var shaped = Shaper(fonts).Shape("\U0001F600\uFE0F", Font(), Size, 500);

        Assert.Equal([0x1F600], fonts.Asked);
        Assert.Single(shaped.Runs);
    }

    [Fact]
    public void ControlCharactersShowNothingAndAskForNoFont()
    {
        var fonts = new FakeFonts();
        var shaper = Shaper(fonts);

        var shaped = shaper.Shape("a\r\n\tb\u0001", Font(), Size, 500);

        Assert.Empty(fonts.Asked);
        Assert.Equal(shaper.Shape("ab", Font(), Size, 500).Width, shaped.Width, 0.5f);
    }

    [Fact]
    public void HebrewDoesNotThrow()
    {
        var shaped = Shaper().Shape("\u05E9\u05DC\u05D5\u05DD \u05E2\u05D5\u05DC\u05DD abc", Font(), Size, 500);

        Assert.True(shaped.Width > 0);
    }

    [Fact]
    public void HostileValuesDoNotThrow()
    {
        var shaper = Shaper();

        Assert.True(shaper.Shape("a\uD800b\uDC00", Font(), Size, 500).Width > 0);
        Assert.Empty(shaper.Shape("abc", Font(), float.NaN, 500).Runs);
        Assert.Empty(shaper.Shape("abc", Font(), -1, 500).Runs);
        Assert.True(shaper.Shape("abc", Font(), Size, float.NaN).IsCut);
        Assert.False(shaper.Shape("abc", Font(), Size, float.PositiveInfinity).IsCut);
        Assert.True(shaper.Shape("e" + new string('\u0301', 32_000), Font(), Size, 100).Width > 0);
    }

    [Fact]
    public void TheQuestionsForFallbackFontsAreBounded()
    {
        var fonts = new FakeFonts();
        var shaper = Shaper(fonts);

        _ = shaper.Shape(PrivateUse(0, 3000), Font(), Size, float.PositiveInfinity);
        Assert.Equal(16, fonts.Asked.Count);

        for (var i = 0; i < 100; i++)
        {
            _ = shaper.Shape(PrivateUse(3000 + (i * 30), 30), Font(), Size, float.PositiveInfinity);
        }

        Assert.Equal(256, fonts.Asked.Count);
    }

    private static string PrivateUse(int first, int count)
    {
        var text = new StringBuilder(count);
        for (var i = 0; i < count; i++)
        {
            text.Append((char)(0xE100 + ((first + i) % 6000)));
        }

        return text.ToString();
    }
}
