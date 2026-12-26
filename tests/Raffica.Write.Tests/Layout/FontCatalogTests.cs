using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Raffica.Write.Layout;
using SkiaSharp;
using Xunit;

namespace Raffica.Write.Tests.Layout;

public sealed class FontCatalogTests
{
    private static readonly string[] s_allowedLayoutReferences = ["Raffica.Fonts", "Raffica.Write.Model"];

    private sealed class NoSystemFonts : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => null;
    }

    private sealed class FakeSystemFonts(FontFace face) : ISystemFonts
    {
        public List<string> Asked { get; } = [];

        public FontFace? Match(string family, bool bold, bool italic)
        {
            Asked.Add(family);
            return string.Equals(family, "Segoe UI", StringComparison.OrdinalIgnoreCase) ? face : null;
        }
    }

    private sealed class FakeFallbackFonts(Func<int, FontFace?> match) : ISystemFonts
    {
        public List<(int Codepoint, bool Bold, bool Italic)> Asked { get; } = [];

        public FontFace? Match(string family, bool bold, bool italic) => null;

        public FontFace? MatchCharacter(int codepoint, bool bold, bool italic)
        {
            Asked.Add((codepoint, bold, italic));
            return match(codepoint);
        }
    }

    private static FontCatalog Catalog(ISystemFonts? system = null) => FontCatalog.CreateShipped(system ?? new NoSystemFonts());

    // The bullets of the blank document are private-use code points of Symbol and Wingdings (U+F0B7 and U+F0A7), which the layout draws as U+2022 in the paragraph's own font (the Wingdings square, U+25AA, is
    // not in Caladea and would be an empty box there, so it is drawn as the round bullet too), and a plain "o" in Courier New (a font that falls back to a shipped face). A glyph a shipped face lacks is drawn
    // from some other font on one system and as an empty box on another.
    [Fact]
    public void EveryBulletGlyphTheLayoutDrawsExistsInEveryShippedFace()
    {
        var catalog = Catalog();
        foreach (var family in new[] { "Carlito", "Caladea" })
        {
            foreach (var bold in new[] { false, true })
            {
                foreach (var italic in new[] { false, true })
                {
                    var face = catalog.Resolve(family, bold, italic);
                    foreach (var glyph in new[] { '\u2022', 'o' })
                    {
                        Assert.True(face.Typeface.ContainsGlyph(glyph), $"{family} bold {bold} italic {italic} lacks U+{(int)glyph:X4}");
                    }
                }
            }
        }
    }

    [Fact]
    public void ShippedFacesLoad()
    {
        var catalog = Catalog();
        foreach (var family in new[] { "Carlito", "Caladea" })
        {
            foreach (var bold in new[] { false, true })
            {
                foreach (var italic in new[] { false, true })
                {
                    var face = catalog.Resolve(family, bold, italic);
                    Assert.Equal(family, face.Family);
                    Assert.Equal(bold, face.Bold);
                    Assert.Equal(italic, face.Italic);
                    Assert.NotEqual(0, face.Typeface.GetGlyph('A'));
                    Assert.NotEqual(0, face.Typeface.GetGlyph('ä'));
                    Assert.True(face.Ascent > 0);
                    Assert.True(face.Descent > 0);
                    Assert.True(face.LineGap >= 0);
                    Assert.NotNull(face.Shaper);
                }
            }
        }

        Assert.Equal(8, catalog.LoadedFaces);
    }

    [Theory]
    [InlineData("Calibri", "Carlito")]
    [InlineData("calibri", "Carlito")]
    [InlineData("CALIBRI LIGHT", "Carlito")]
    [InlineData("Calibri Light", "Carlito")]
    [InlineData("Cambria", "Caladea")]
    [InlineData("cambria", "Caladea")]
    public void MetricAliasesResolve(string requested, string shipped)
    {
        Assert.Equal(shipped, Catalog().Resolve(requested, false, false).Family);
    }

    [Fact]
    public void ServesInstalledFontsBeforeTheDefault()
    {
        var shipped = Catalog().Resolve("Carlito", false, false);
        var fake = new FakeSystemFonts(shipped);
        var catalog = Catalog(fake);

        Assert.Same(shipped, catalog.Resolve("Segoe UI", false, false));
        Assert.Contains("Segoe UI", fake.Asked);

        _ = catalog.Resolve("Calibri", false, false);
        _ = catalog.Resolve("Cambria", true, false);
        Assert.DoesNotContain("Calibri", fake.Asked);
        Assert.DoesNotContain("Cambria", fake.Asked);
        Assert.DoesNotContain("Carlito", fake.Asked);

        Assert.Equal("Carlito", Catalog().Resolve("Segoe UI", false, false).Family);
    }

    [Theory]
    [InlineData("Times New Roman", "Caladea")]
    [InlineData("Georgia", "Caladea")]
    [InlineData("Garamond", "Caladea")]
    [InlineData("Arial", "Carlito")]
    [InlineData("Comic Sans MS", "Carlito")]
    [InlineData("", "Carlito")]
    [InlineData("  ", "Carlito")]
    public void UnknownFontNeverThrows(string requested, string expected)
    {
        var face = Catalog().Resolve(requested, true, true);
        Assert.Equal(expected, face.Family);
        Assert.True(face.Bold);
        Assert.True(face.Italic);
    }

    [Fact]
    public void FacesLoadOnFirstUse()
    {
        var catalog = Catalog();
        Assert.Equal(0, catalog.LoadedFaces);
        _ = catalog.Resolve("Calibri", false, false);
        Assert.Equal(1, catalog.LoadedFaces);
        _ = catalog.Resolve("Calibri Light", false, false);
        Assert.Equal(1, catalog.LoadedFaces);
        Assert.Same(catalog.Resolve("Carlito", false, false), catalog.Resolve("calibri", false, false));
    }

    [Fact]
    public void ConcurrentResolveLoadsAFaceOnce()
    {
        var catalog = Catalog();
        var faces = new FontFace[16];
        Parallel.For(0, faces.Length, i => faces[i] = catalog.Resolve("Cambria", false, true));
        Assert.All(faces, f => Assert.Same(faces[0], f));
        Assert.Equal(1, catalog.LoadedFaces);
    }

    [Fact]
    public void AFallbackFaceComesFromTheSystemAndIsCached()
    {
        var face = Catalog().Resolve("Carlito", false, false);
        var fake = new FakeFallbackFonts(_ => face);
        var catalog = Catalog(fake);

        var first = catalog.ResolveFallback(0x1F600, false, false);
        var second = catalog.ResolveFallback(0x1F600, false, false);

        Assert.Same(face, first);
        Assert.Same(first, second);
        Assert.Equal([(0x1F600, false, false)], fake.Asked);

        _ = catalog.ResolveFallback(0x1F600, true, false);
        Assert.Equal(2, fake.Asked.Count);

        var failing = new FakeFallbackFonts(_ => throw new InvalidOperationException("no font manager"));
        var other = Catalog(failing);
        Assert.Null(other.ResolveFallback(0x1F600, false, false));
        Assert.Null(other.ResolveFallback(0x1F600, false, false));
        Assert.Single(failing.Asked);

        Assert.Null(Catalog().ResolveFallback(0x1F600, false, false));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0xD800)]
    [InlineData(0xDFFF)]
    [InlineData(0x110000)]
    public void AFallbackForNoCharacterAsksNothing(int codepoint)
    {
        var fake = new FakeFallbackFonts(_ => null);

        Assert.Null(Catalog(fake).ResolveFallback(codepoint, false, false));
        Assert.Empty(fake.Asked);
    }

    [Fact]
    public void TheSystemAnswersOnlyFacesThatHaveTheCharacterAndReadsEachOnce()
    {
        // Which fonts a machine has differs, so only what holds on every one of them is asserted.
        var catalog = FontCatalog.CreateShipped();
        var a = catalog.ResolveFallback('A', false, false);
        var b = catalog.ResolveFallback('B', false, false);

        Assert.True(a is null || a.Typeface.ContainsGlyph('A'));
        Assert.True(b is null || b.Typeface.ContainsGlyph('B'));
        if (a is not null && b is not null && a.Family == b.Family)
        {
            Assert.Same(a, b);
        }
    }

    [Fact]
    public void AnInstalledFontWhoseBytesSkiaRefusesIsDrawnFromTheInstalledFont()
    {
        // PingFang on macOS 15: the system draws it, but no typeface can be made of its bytes.
        var installed = Catalog().Resolve("Carlito", false, false).Typeface;

        var face = FontFace.FromBytesOf(installed, "PingFang SC", false, false, (_, _) => null);

        Assert.NotNull(face);
        Assert.Same(installed, face.Typeface);
        Assert.Equal("PingFang SC", face.Family);
        Assert.True(face.Ascent > 0);
        Assert.True(face.Shaper.TryGetGlyph('A', out var glyph));
        Assert.Equal(installed.GetGlyph('A'), glyph);
    }

    [Fact]
    public void AnInstalledFontIsNotReadIntoMemory()
    {
        // The emoji font of macOS has 188 MB, and the first frame of a file with an emoji waits for it.
        var installed = Catalog().Resolve("Carlito", false, false).Typeface;

        var before = GC.GetAllocatedBytesForCurrentThread();
        using var face = FontFace.FromTypeface(installed, "Installed", false, false);
        Assert.NotNull(face);
        var shaped = Shape(face, "Raffica 123");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Same(installed, face.Typeface);
        Assert.InRange(allocated, 0, 64 * 1024);
        Assert.Equal(Shape(Catalog().Resolve("Carlito", false, false), "Raffica 123"), shaped);
    }

    [Theory]
    [InlineData("sbix")]
    [InlineData("CBDT")]
    public void ThePicturesOfAnEmojiFontAreNotCopiedForTheShaping(string pictures)
    {
        // The copies for HarfBuzz are native memory, which the tests of the allocated bytes do not see.
        const int length = 100_000;
        using var data = SKData.CreateCopy(WithTable(pictures, length));
        using var typeface = SKTypeface.FromData(data);
        Assert.NotNull(typeface);
        Assert.Equal(length, typeface.GetTableSize(TagOf(pictures)));

        using var copied = FontFace.TableOf(typeface, TagOf(pictures));
        using var head = FontFace.TableOf(typeface, TagOf("head"));

        Assert.Equal(0, copied.Length);
        Assert.Equal(typeface.GetTableSize(TagOf("head")), head.Length);
    }

    [Fact]
    public void AFaceThatIsDisposedLeavesTheInstalledTypeface()
    {
        // Skia hands out one object for one installed font, so another face may draw with it.
        var installed = Catalog().Resolve("Carlito", true, false).Typeface;

        FontFace.FromTypeface(installed, "Installed", true, false)!.Dispose();

        Assert.NotEqual(IntPtr.Zero, installed.Handle);
        Assert.True(installed.ContainsGlyph('A'));
    }

    [Fact]
    public void TheTablesOfAnInstalledFontOutliveACollection()
    {
        // HarfBuzz keeps the tables it asked for and asks for others later.
        using var face = FontFace.FromTypeface(Catalog().Resolve("Caladea", false, false).Typeface, "Installed", false, false);
        Assert.NotNull(face);
        var first = Shape(face, "AVAT office");
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.Equal(first, Shape(face, "AVAT office"));
        Assert.Equal(Shape(Catalog().Resolve("Caladea", false, false), "\u00C4\u00D6 To"), Shape(face, "\u00C4\u00D6 To"));
    }

    [Theory]
    [InlineData(400, SKFontStyleSlant.Upright, 400, 0x40, 0, true)]
    [InlineData(700, SKFontStyleSlant.Upright, 700, 0x20, 1, true)]
    [InlineData(400, SKFontStyleSlant.Italic, 400, 0x01, 2, true)]
    [InlineData(400, SKFontStyleSlant.Oblique, 400, 0x200, 0, true)]
    [InlineData(400, SKFontStyleSlant.Upright, 500, 0x40, 0, true)]
    [InlineData(700, SKFontStyleSlant.Upright, 400, 0x40, 0, false)]
    [InlineData(400, SKFontStyleSlant.Oblique, 400, 0x40, 0, false)]
    [InlineData(700, SKFontStyleSlant.Oblique, 700, 0x20, 1, false)]
    public void ABoldOrItalicTheSystemMakesItselfIsNotInTheFile(int weight, SKFontStyleSlant slant, int fileWeight, int selection, int macStyle, bool inTheFile) =>
        Assert.Equal(inTheFile, FontFace.HasStyleInFile(weight, slant, fileWeight, selection, macStyle));

    // Drawing with the installed typeface must not change what is seen: not the style the system adds to a font that has none,
    // and not the larger pictures the system draws for small emoji on macOS, which overlap the next character.
    [Theory]
    [InlineData("\u65E5\u672C\u8A9E")]
    [InlineData("\uD55C\uAD6D\uC5B4")]
    [InlineData("\u05E2\u05D1\u05E8")]
    [InlineData("\u0E20\u0E32\u0E29\u0E32")]
    [InlineData("\u0928\u092E\u0938\u094D\u0924\u0947")]
    [InlineData("\u2713\u279C")]
    [InlineData("\U0001F4BE\U0001F600")]
    public void AFallbackFaceDrawsAsItsFontFileDoes(string text)
    {
        var codepoint = char.ConvertToUtf32(text, 0);
        foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true) })
        {
            var face = FontCatalog.CreateShipped().ResolveFallback(codepoint, bold, italic);
            Assert.SkipWhen(face is null, "This system has no font for the text.");
            var style = new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            using var ofFile = FontFace.FromBytesOf(SKFontManager.Default.MatchCharacter(null, style, null, codepoint), face.Family, bold, italic);
            Assert.NotNull(ofFile);

            Assert.Equal((ofFile.Ascent, ofFile.Descent, ofFile.LineGap), (face.Ascent, face.Descent, face.LineGap));
            var glyphs = Shape(ofFile, text);
            Assert.Equal(glyphs, Shape(face, text));
            foreach (var size in new[] { 11f, 14.667f, 22f, 64f })
            {
                Assert.True(Pixels(ofFile, glyphs, size).AsSpan().SequenceEqual(Pixels(face, glyphs, size)), $"{face.Family} bold={bold} italic={italic} size={size}");
            }
        }
    }

    // The way of a font a document names, drawn with the coloured edges that Write and Sheets ask for.
    [Fact]
    public void AnInstalledFamilyDrawsAsItsFontFileDoes()
    {
        const string text = "Raffica AVAT office \u00E4\u00F6\u00FC 123";
        var fonts = new SkiaSystemFonts();
        var compared = 0;
        foreach (var family in new[] { "Arial", "Times New Roman", "Courier New", "Georgia", "Impact", "Segoe UI", "Helvetica", "Menlo", "DejaVu Sans", "Liberation Serif" })
        {
            foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                if (fonts.Match(family, bold, italic) is not { } face)
                {
                    continue;
                }

                var style = new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
                using var ofFile = FontFace.FromBytesOf(SKFontManager.Default.MatchFamily(family, style), family, bold, italic);
                Assert.NotNull(ofFile);

                Assert.Equal((ofFile.Ascent, ofFile.Descent, ofFile.LineGap), (face.Ascent, face.Descent, face.LineGap));
                var glyphs = Shape(ofFile, text);
                Assert.Equal(glyphs, Shape(face, text));
                foreach (var size in new[] { 11f, 14.667f, 22f })
                {
                    AssertDrawnAlike(ofFile, face, glyphs, size, $"{family} bold={bold} italic={italic} size={size}");
                }

                compared++;
            }
        }

        Assert.SkipWhen(compared == 0, "This system has none of the families.");
    }

    [Fact]
    public void TheEmojiFontOfMacOsIsNotReadIntoMemory()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "The font is part of macOS.");

        var before = GC.GetAllocatedBytesForCurrentThread();
        var face = FontCatalog.CreateShipped().ResolveFallback(0x1F4BE, false, false);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal("Apple Color Emoji", face?.Family);
        Assert.InRange(allocated, 0, 1024 * 1024);
    }

    private static (uint Glyph, int Advance, int Offset)[] Shape(FontFace face, string text)
    {
        using var buffer = new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        face.Shaper.Shape(buffer);
        var infos = buffer.GetGlyphInfoSpan();
        var positions = buffer.GetGlyphPositionSpan();
        var glyphs = new (uint, int, int)[infos.Length];
        for (var i = 0; i < glyphs.Length; i++)
        {
            glyphs[i] = (infos[i].Codepoint, positions[i].XAdvance, positions[i].XOffset);
        }

        return glyphs;
    }

    // Windows does not draw an installed font alike in every process: a point of an outline can stand 0.0001 pixels off, which changed up
    // to 9 pixels of a line in Georgia. A style the system adds changes most of them. Elsewhere every pixel is equal.
    private static void AssertDrawnAlike(FontFace expected, FontFace actual, (uint Glyph, int Advance, int Offset)[] glyphs, float size, string what)
    {
        var a = MemoryMarshal.Cast<byte, uint>(Pixels(expected, glyphs, size, SKFontEdging.SubpixelAntialias));
        var b = MemoryMarshal.Cast<byte, uint>(Pixels(actual, glyphs, size, SKFontEdging.SubpixelAntialias));
        var inked = 0;
        var different = 0;
        for (var i = 0; i < a.Length; i++)
        {
            inked += a[i] != 0xFFFFFFFF ? 1 : 0;
            different += a[i] != b[i] ? 1 : 0;
        }

        Assert.True(inked > 100, $"{what}: nothing is drawn");
        Assert.True(different <= (OperatingSystem.IsWindows() ? inked / 50 : 0), $"{what}: {different} of {inked} pixels differ");
    }

    private static uint TagOf(string name) => BinaryPrimitives.ReadUInt32BigEndian(Encoding.ASCII.GetBytes(name));

    // Carlito with one more table: a font with pictures that needs no font of the system.
    private static byte[] WithTable(string name, int length)
    {
        using var stream = Catalog().Resolve("Carlito", false, false).Typeface.OpenStream();
        var font = new byte[stream.Length];
        Assert.Equal(font.Length, stream.Read(font, font.Length));

        const int header = 12;
        const int record = 16;
        var tables = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        var records = new List<byte[]>();
        for (var i = 0; i < tables; i++)
        {
            var entry = font.AsSpan(header + (i * record), record).ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(8), BinaryPrimitives.ReadUInt32BigEndian(entry.AsSpan(8)) + record);
            records.Add(entry);
        }

        var padded = (font.Length + 3) & ~3;
        var added = new byte[record];
        BinaryPrimitives.WriteUInt32BigEndian(added, TagOf(name));
        BinaryPrimitives.WriteUInt32BigEndian(added.AsSpan(8), (uint)(padded + record));
        BinaryPrimitives.WriteUInt32BigEndian(added.AsSpan(12), (uint)length);
        records.Add(added);

        var result = new byte[padded + record + length];
        font.AsSpan(0, header).CopyTo(result);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(4), (ushort)records.Count);
        var at = header;
        foreach (var entry in records.OrderBy(e => BinaryPrimitives.ReadUInt32BigEndian(e)))
        {
            entry.CopyTo(result, at);
            at += record;
        }

        font.AsSpan(header + (tables * record)).CopyTo(result.AsSpan(at));
        return result;
    }

    private static byte[] Pixels(FontFace face, (uint Glyph, int Advance, int Offset)[] glyphs, float size, SKFontEdging edging = SKFontEdging.Antialias)
    {
        using var bitmap = new SKBitmap(400, 120, SKColorType.Bgra8888, SKAlphaType.Premul);

        // Without an order of the subpixels Skia draws grey edges, whatever the font asks for.
        using var properties = new SKSurfaceProperties(edging == SKFontEdging.SubpixelAntialias ? SKPixelGeometry.RgbHorizontal : SKPixelGeometry.Unknown);
        using var surface = SKSurface.Create(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, properties);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        using var font = new SKFont(face.Typeface, size) { Subpixel = true, Hinting = SKFontHinting.None, Edging = edging };
        using var paint = new SKPaint();
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocateHorizontalRun(font, glyphs.Length, 0);
        face.Shaper.GetScale(out var scale, out _);
        var x = 4f;
        for (var i = 0; i < glyphs.Length; i++)
        {
            run.Glyphs[i] = (ushort)glyphs[i].Glyph;
            run.Positions[i] = x;
            x += glyphs[i].Advance * size / scale;
        }

        using var blob = builder.Build();
        canvas.DrawText(blob, 0, 80, paint);
        canvas.Flush();
        return bitmap.GetPixelSpan().ToArray();
    }

    [Theory]
    [InlineData(0x65E5)]
    [InlineData(0xD55C)]
    [InlineData(0x5D0)]
    [InlineData(0xE01)]
    [InlineData(0x1F600)]
    public void ACharacterTheSystemHasAFontForHasAFace(int codepoint)
    {
        using var typeface = SKFontManager.Default.MatchCharacter(null, SKFontStyle.Normal, null, codepoint);
        var face = FontCatalog.CreateShipped().ResolveFallback(codepoint, false, false);

        // Which fonts a machine has differs: a hosted Linux has none for some of these.
        Assert.Equal(typeface is not null && typeface.ContainsGlyph(codepoint), face is not null);
        Assert.True(face is null || face.Typeface.ContainsGlyph(codepoint));
    }

    [Fact]
    public void LayoutGuard()
    {
        var assembly = typeof(DocumentLayout).Assembly;
        var refs = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();
        var raffica = refs.Where(n => n.StartsWith("Raffica.", StringComparison.Ordinal)).ToArray();
        // The compiler drops a reference the code does not use, so Model may be absent until the layout reads the model.
        Assert.All(raffica, n => Assert.Contains(n, s_allowedLayoutReferences));
        Assert.DoesNotContain(refs, n => n is "Raffica.Core" or "Raffica.Write.Docx" or "Raffica.Shell" or "Raffica.Pdf");
        Assert.DoesNotContain(refs, n => n.StartsWith("Avalonia", StringComparison.Ordinal));
        Assert.Contains(assembly.GetCustomAttributes<AssemblyMetadataAttribute>(), a => a.Key == "IsTrimmable" && a.Value == "True");
    }
}
