using System.Diagnostics;
using System.Text;
using Raffica.Fonts;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Tests.Support;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

[Collection(WallClockGroup.Name)]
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
    public void ATextOfZeroWidthCharactersIsLookedAtOnlySoFar()
    {
        var shaper = Shaper();

        var narrow = shaper.Shape(new string('\u200B', 5000) + "x", Font(), Size, 100);
        var wide = shaper.Shape(new string('\u200B', 5000) + "x", Font(), Size, float.PositiveInfinity);

        Assert.True(narrow.IsCut);
        Assert.InRange(narrow.Width, 0, 1);
        Assert.False(wide.IsCut);
        Assert.InRange(wide.Width, 1, 20);
        Assert.True(shaper.Shape(new string('a', 32_767), Font(), Size, float.PositiveInfinity).IsCut);
    }

    [Fact]
    public void AStringIsKeptAndNotCopied()
    {
        const int Length = 4_000;
        var text = string.Concat(Enumerable.Repeat("ab ", Length))[..Length];
        _ = Shaper().Shape(text, Font(), Size, float.PositiveInfinity);

        long Allocated(Func<TextShaper, ShapedText> shape)
        {
            var shaper = Shaper();
            _ = shaper.Shape("warm up", Font(), Size, float.PositiveInfinity);
            var before = GC.GetAllocatedBytesForCurrentThread();
            _ = shape(shaper);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        var ofString = Allocated(shaper => shaper.Shape(text, Font(), Size, float.PositiveInfinity));
        var ofCharacters = Allocated(shaper => shaper.Shape(text.AsSpan(), Font(), Size, float.PositiveInfinity));
        Assert.InRange(ofCharacters - ofString, 2 * Length, 3 * Length);
    }

    [Fact]
    public void AStringAndItsCharactersAreOneText()
    {
        var shaper = Shaper();
        var shaped = shaper.Shape("Total", Font(), Size, 500);

        Assert.Same(shaped, shaper.Shape("Total".AsSpan(), Font(), Size, 500));
        Assert.Same(shaped, shaper.Shape("Subtotal Total".AsSpan(9), Font(), Size, 500));

        // Of a long string only the characters that were looked at count, as before.
        var start = new string('a', 2_000);
        Assert.Same(shaper.Shape(start + "b", Font(), Size, 100), shaper.Shape(start + "c", Font(), Size, 100));
    }

    [Theory]
    [InlineData('\u200B')]
    [InlineData('\u0301')]
    public void ASecondPassOverManyLongCellsComesFromTheCache(char filler)
    {
        var shaper = Shaper();
        var texts = Enumerable.Range(0, 600).Select(i => i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture) + new string(filler, 32_764)).ToArray();
        var first = texts.Select(text => shaper.Shape(text, Font(), Size, 100)).ToArray();

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < texts.Length; i++)
        {
            Assert.Same(first[i], shaper.Shape(texts[i], Font(), Size, 100));
            Assert.True(first[i].IsCut);
        }

        Assert.InRange(watch.ElapsedMilliseconds, 0, 500);
    }

    [Theory]
    [InlineData("\u05E9\u05DC\u05D5\u05DD ", "123")]
    [InlineData("", "2024-12-31 \u05E9\u05DC\u05D5\u05DD")]
    public void DigitsBesideARightToLeftScriptKeepTheirOrder(string before, string after)
    {
        // No fallback face: the whole text is one run of Carlito, which has the digits and shows the Hebrew letters as missing (glyph 0).
        var shaper = Shaper();

        var shaped = shaper.Shape(before + after, Font(), Size, 500);

        var expected = (before + after).Select(c => c is >= '\u0590' and <= '\u05FF' ? (ushort)0 : shaper.Shape([c], Font(), Size, 500).Glyphs[0]);
        Assert.Equal(expected, shaped.Glyphs);
    }

    [Fact]
    public void AMarkAfterAZeroWidthSpaceAsksForItsOwnFont()
    {
        var fonts = new FakeFonts();

        _ = Shaper(fonts).Shape("a\u200B\u1AB0", Font(), Size, 500);

        Assert.Equal([0x1AB0], fonts.Asked);
    }

    [Fact]
    public void AResultShortOfFallbackQuestionsIsNotKept()
    {
        var fonts = new FakeFonts();
        var shaper = Shaper(fonts);
        var text = PrivateUse(0, 40);

        var first = shaper.Shape(text, Font(), Size, float.PositiveInfinity);
        var second = shaper.Shape(text, Font(), Size, float.PositiveInfinity);
        var third = shaper.Shape(text, Font(), Size, float.PositiveInfinity);

        Assert.NotSame(first, second);
        Assert.Equal(40, fonts.Asked.Count);
        Assert.Same(third, shaper.Shape(text, Font(), Size, float.PositiveInfinity));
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

        // The space between two characters of the fallback face stays in their run.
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
