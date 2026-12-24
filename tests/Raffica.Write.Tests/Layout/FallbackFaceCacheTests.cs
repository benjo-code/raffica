using Raffica.Fonts;
using Xunit;

namespace Raffica.Write.Tests.Layout;

public sealed class FallbackFaceCacheTests
{
    // Carlito has U+25AA, Caladea does not.
    private const int Square = 0x25AA;

    private static readonly (string, int, int, SkiaSharp.SKFontStyleSlant, bool, bool) s_key = ("Family", 400, 5, SkiaSharp.SKFontStyleSlant.Upright, false, false);

    private static FontFace Face(string family) => FontCatalog.CreateShipped().Resolve(family, false, false);

    [Fact]
    public void AFaceWithoutTheCharacterIsNotAnswered()
    {
        var cache = new FallbackFaceCache();
        var reads = 0;

        FontFace? Read()
        {
            reads++;
            return Face("Cambria");
        }

        for (var i = 0; i < 100; i++)
        {
            Assert.Null(cache.Find(s_key, Square, Read));
        }

        // The face of a typeface and one replacement for it (two faces of a collection); no more copies of the file.
        Assert.Equal(2, reads);
    }

    [Fact]
    public void TheReplacementFaceIsKept()
    {
        var cache = new FallbackFaceCache();
        var serif = Face("Cambria");
        var sans = Face("Calibri");
        var reads = 0;
        _ = cache.Find(s_key, 'a', () => serif);

        FontFace? Read()
        {
            reads++;
            return sans;
        }

        Assert.Same(sans, cache.Find(s_key, Square, Read));
        Assert.Same(sans, cache.Find(s_key, Square, Read));
        Assert.Same(serif, cache.Find(s_key, 'a', Read));
        Assert.Equal(1, reads);
    }
}
