using System.Buffers.Binary;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Xunit;

namespace Raffica.Shell.Tests.Typography;

/// <summary>
/// The chrome faces carry no TrueType hinting program. DirectWrite and FreeType run it for every new glyph, size and weight, and
/// with the hinted files the start of Raffica PDF went over its limit in milestone 1.3.1 (Assets/Fonts/SOURCES.md). Source Sans 3
/// is a CFF file, Barlow Semi Condensed the google/fonts file made by tools/font-dehint.cs. Two files keep their hinting on purpose:
/// the Barlow files Linux takes (FreeType hints an unhinted face itself and merges the dot of the i) and Carlito (document content).
/// </summary>
public sealed class ChromeFontHintingTests
{
    public static TheoryData<string> ChromeFiles() =>
    [
        "SourceSans3-Regular.otf",
        "SourceSans3-SemiBold.otf",
        "Barlow/Unhinted/BarlowSemiCondensed-Medium.ttf",
        "Barlow/Unhinted/BarlowSemiCondensed-SemiBold.ttf",
    ];

    [AvaloniaTheory]
    [MemberData(nameof(ChromeFiles))]
    public void TheChromeFaceHasNoTrueTypeHintingProgram(string file)
    {
        var font = Read(file);
        var tables = Tables(font);

        Assert.DoesNotContain("fpgm", tables.Keys);
        Assert.DoesNotContain("prep", tables.Keys);
        Assert.DoesNotContain("cvt ", tables.Keys);
        if (!tables.TryGetValue("glyf", out var glyf))
        {
            Assert.Contains("CFF ", tables.Keys);
            return;
        }

        var head = tables["head"];
        var isLong = BinaryPrimitives.ReadInt16BigEndian(head.AsSpan(50)) == 1;
        var glyphs = BinaryPrimitives.ReadUInt16BigEndian(tables["maxp"].AsSpan(4));
        var loca = tables["loca"];
        int At(int i) => isLong ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca.AsSpan(i * 4)) : BinaryPrimitives.ReadUInt16BigEndian(loca.AsSpan(i * 2)) * 2;
        var simple = 0;
        for (var g = 0; g < glyphs; g++)
        {
            var start = At(g);
            if (At(g + 1) <= start)
            {
                continue;
            }

            var contours = BinaryPrimitives.ReadInt16BigEndian(glyf.AsSpan(start));
            if (contours >= 0)
            {
                Assert.True(BinaryPrimitives.ReadUInt16BigEndian(glyf.AsSpan(start + 10 + (contours * 2))) == 0, $"glyph {g} of {file} has instructions");
                simple++;
            }
        }

        Assert.True(simple > 100, $"{file}: only {simple} simple glyphs were read");
    }

    [AvaloniaTheory]
    [InlineData("Carlito-Regular.ttf")]
    [InlineData("Barlow/Hinted/BarlowSemiCondensed-Medium.ttf")]
    [InlineData("Barlow/Hinted/BarlowSemiCondensed-SemiBold.ttf")]
    public void TheDocumentFaceAndTheLinuxIndexFaceKeepTheirHinting(string file)
    {
        // Also the negative control: the check above finds a hinting program where there is one.
        Assert.Contains("fpgm", Tables(Read(file)).Keys);
    }

    private static byte[] Read(string file)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://Raffica.Shell/Assets/Fonts/{file}"));
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static Dictionary<string, byte[]> Tables(byte[] font)
    {
        var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var record = 12 + (i * 16);
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12));
            tables[Encoding.ASCII.GetString(font, record, 4)] = font.AsSpan(offset, length).ToArray();
        }

        return tables;
    }
}
