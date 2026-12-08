using Raffica.Write.Layout;
using Raffica.Write.Printing;
using SkiaSharp;
using Xunit;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>The pure helpers of the GDI print path (milestone 4.7, task 7): they run on every system.</summary>
public sealed class GdiHelpersTests
{
    private static readonly FontFace Carlito = FontCatalog.CreateShipped().Resolve("Calibri", bold: false, italic: false);

    private static readonly ushort[] BaseAndMark = [5, 6];

    private static readonly int[] BothAtZero = [0, 0];

    // "1", a no-break space and "A": three glyphs, one per character.
    private static GlyphRunItem Run(string text, ushort[] glyphs) =>
        new(Carlito, 11f, 0xFF000000, glyphs, new float[glyphs.Length], 0f, 0f, text.AsMemory(), Enumerable.Range(0, glyphs.Length).ToArray());

    [Fact]
    public void ANoBreakSpaceGlyphBecomesTheSpaceGlyph()
    {
        var run = Run("1\u00A0A", [20, 900, 30]);

        var printed = GdiGlyphs.ForPrint(run, spaceGlyph: 3);

        Assert.Equal(new ushort[] { 20, 3, 30 }, printed);
    }

    [Fact]
    public void ZeroKeepsTheGlyph()
    {
        var run = Run("1\u00A0A", [20, 900, 30]);

        var printed = GdiGlyphs.ForPrint(run, spaceGlyph: 0);

        Assert.Equal(new ushort[] { 20, 900, 30 }, printed);
    }

    [Fact]
    public void ARunWithoutTextKeepsItsGlyphs()
    {
        // The hyphen of automatic hyphenation has no text and no clusters.
        var run = new GlyphRunItem(Carlito, 11f, 0xFF000000, new ushort[] { 17 }, new float[1], 0f, 0f);

        Assert.Equal(new ushort[] { 17 }, GdiGlyphs.ForPrint(run, spaceGlyph: 3));
    }

    [Fact]
    public void ALigatureIsPrintedAsTheGlyphsOfItsLetters()
    {
        // "ation" shaped as a, ti (one glyph for two letters), o, n.
        const string text = "ation";
        int[] clusters = [0, 1, 3, 4];
        ushort[] glyphs = [10, 99, 30, 40];
        float[] xs = [0f, 5f, 11f, 16f];
        var map = new Dictionary<char, ushort> { ['a'] = 10, ['t'] = 21, ['i'] = 22, ['o'] = 30, ['n'] = 40 };

        Assert.True(GdiGlyphs.HasLigature(new GlyphRunItem(Carlito, 11f, 0xFF000000, glyphs, xs, 0f, 0f, text.AsMemory(), clusters)));
        var (printed, positions) = GdiGlyphs.SplitLigatures(text, clusters, glyphs, xs, c => map.GetValueOrDefault(c), g => g == 21 ? 2f : 4f);

        Assert.Equal(new ushort[] { 10, 21, 22, 30, 40 }, printed);
        Assert.Equal(0f, positions[0]);
        Assert.Equal(5f, positions[1]);

        // t and i take the room of the ligature (6 pt) in the ratio of their own advances (2 : 4).
        Assert.Equal(7f, positions[2], 3);
        Assert.Equal(11f, positions[3]);
        Assert.Equal(16f, positions[4]);
    }

    [Fact]
    public void ALigatureWhoseLettersAreNotInTheFontStays()
    {
        const string text = "fi";
        int[] clusters = [0];
        ushort[] glyphs = [77];
        float[] xs = [0f];

        var (printed, positions) = GdiGlyphs.SplitLigatures(text, clusters, glyphs, xs, c => c == 'f' ? (ushort)5 : (ushort)0, _ => 3f);

        Assert.Equal(new ushort[] { 77 }, printed);
        Assert.Equal(0f, Assert.Single(positions));
    }

    [Theory]
    [InlineData("لا")] // Arabic lam and alef: the lam-alef ligature
    [InlineData("가")] // Hangul jamo ga: one syllable glyph
    [InlineData("क्ष")] // Devanagari ksha: a conjunct (a virama between)
    public void ALigatureOutsideLatinGreekAndCyrillicIsNotSplit(string text)
    {
        // The letters of another script are not placed one after the other without their shaping: the shaped glyph stays (the right shape on paper).
        int[] clusters = [0];
        ushort[] glyphs = [77];
        float[] xs = [0f];
        var run = new GlyphRunItem(Carlito, 11f, 0xFF000000, glyphs, xs, 0f, 0f, text.AsMemory(), clusters);

        Assert.False(GdiGlyphs.HasLigature(run));
        var (printed, positions) = GdiGlyphs.SplitLigatures(text, clusters, glyphs, xs, _ => 5, _ => 3f);
        Assert.Equal(new ushort[] { 77 }, printed);
        Assert.Equal(0f, Assert.Single(positions));
    }

    [Theory]
    [InlineData("fi")]
    [InlineData("φι")] // Greek phi iota
    [InlineData("ти")] // Cyrillic te i
    [InlineData("æœ")] // Latin-1 and Latin Extended-A letters
    public void ALigatureOfLatinGreekOrCyrillicLettersIsSplit(string text)
    {
        int[] clusters = [0];
        ushort[] glyphs = [77];
        float[] xs = [0f];
        var run = new GlyphRunItem(Carlito, 11f, 0xFF000000, glyphs, xs, 0f, 0f, text.AsMemory(), clusters);

        Assert.True(GdiGlyphs.HasLigature(run));
        var (printed, _) = GdiGlyphs.SplitLigatures(text, clusters, glyphs, xs, _ => 5, _ => 3f);
        Assert.Equal(new ushort[] { 5, 5 }, printed);
    }

    [Fact]
    public void ACharacterDrawnWithTwoGlyphsIsNoLigature()
    {
        // One character, two glyphs (a base and a mark): nothing is split.
        var run = new GlyphRunItem(Carlito, 11f, 0xFF000000, BaseAndMark, new float[2], 0f, 0f, "\u00E9".AsMemory(), BothAtZero);

        Assert.False(GdiGlyphs.HasLigature(run));
    }

    [Fact]
    public void HalfTransparentGreyIsLightGreyOnWhite()
    {
        var color = GdiColor.OnWhite(0x80000000);

        foreach (var shift in new[] { 0, 8, 16 })
        {
            var channel = (int)((color >> shift) & 0xFF);
            Assert.InRange(channel, 0x80 - 1, 0x80 + 1);
        }

        Assert.Equal(0u, color >> 24);
    }

    [Fact]
    public void AnOpaqueColourIsTurnedIntoAColorref()
    {
        // 0xAARRGGBB in, 0x00BBGGRR out.
        Assert.Equal(0x00332211u, GdiColor.OnWhite(0xFF112233));
    }

    [Fact]
    public void ATransparentPixelPrintsWhite()
    {
        using var source = new SKBitmap(new SKImageInfo(2, 1, SKColorType.Rgba8888, SKAlphaType.Premul));
        source.SetPixel(0, 0, SKColors.Transparent);
        source.SetPixel(1, 0, new SKColor(10, 20, 30, 255));
        using var image = SKImage.FromBitmap(source);

        using var printed = GdiBitmaps.OnWhite(image);

        Assert.Equal(SKColorType.Bgra8888, printed.ColorType);
        Assert.Equal(2, printed.Width);
        Assert.Equal(1, printed.Height);
        Assert.Equal(SKColors.White, printed.GetPixel(0, 0));
        Assert.Equal(new SKColor(10, 20, 30, 255), printed.GetPixel(1, 0));
    }

    [Fact]
    public void ALargePictureIsScaledDownToTheSizeAsked()
    {
        using var source = new SKBitmap(new SKImageInfo(40, 20, SKColorType.Rgba8888, SKAlphaType.Premul));
        source.Erase(SKColors.Red);
        using var image = SKImage.FromBitmap(source);

        using var printed = GdiBitmaps.OnWhite(image, 10, 5);

        Assert.Equal(10, printed.Width);
        Assert.Equal(5, printed.Height);
        Assert.Equal(SKColors.Red, printed.GetPixel(5, 2));
    }
}
