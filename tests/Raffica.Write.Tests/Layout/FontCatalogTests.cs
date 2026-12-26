using System.Reflection;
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

        var face = FontFace.FromTypeface(installed, "PingFang SC", false, false, (_, _) => null);

        Assert.NotNull(face);
        Assert.Same(installed, face.Typeface);
        Assert.Equal("PingFang SC", face.Family);
        Assert.True(face.Ascent > 0);
        Assert.True(face.Shaper.TryGetGlyph('A', out var glyph));
        Assert.Equal(installed.GetGlyph('A'), glyph);
    }

    [Fact]
    public void AnInstalledFontIsReadIntoMemoryOnce()
    {
        // The emoji font of Windows has 13 MB, and the first cell that needs it is waited for, so it is not copied a second time.
        var installed = Catalog().Resolve("Carlito", false, false).Typeface;
        int length;
        using (var stream = installed.OpenStream(out _))
        {
            length = stream.Length;
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        using var face = FontFace.FromTypeface(installed, "Installed", false, false);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.NotNull(face);
        Assert.InRange(allocated, length, length * 3L / 2);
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
