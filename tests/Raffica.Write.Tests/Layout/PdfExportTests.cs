using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Raffica.Core.Pdf;
using Raffica.TestSupport;
using Raffica.Write.Docx;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using SkiaSharp;
using WriteLayoutBench;
using Xunit;
using static Raffica.Write.Tests.Layout.PageTestKit;

namespace Raffica.Write.Tests.Layout;

/// <summary>The PDF writer (<see cref="PdfExport"/>): real text, embedded font subsets, pictures and the rules of a document drawing.</summary>
public sealed partial class PdfExportTests
{
    private static readonly PdfExportInfo Info = new("Title of the test", "Author of the test");

    private static readonly Lazy<(List<LaidOutPage> Pages, List<string> Texts)> s_thesis = new(ExportThesis);

    private static readonly Func<string, ReadOnlyMemory<byte>> NoImages = _ => ReadOnlyMemory<byte>.Empty;

    private static (List<LaidOutPage> Pages, List<string> Texts) ExportThesis()
    {
        var bytes = File.ReadAllBytes(Path.Combine(TestData.Root, "testdata", "write-corpus", "thesis", "thesis.docx"));
        using var file = DocxFile.Open(bytes);
        var images = new PackageImages(bytes);
        var layout = Finish(DocumentLayout.Create(file.Model, ShippedFonts, new LayoutOptions(LayoutMode.Pages, ImageBytes: images.Read, Markup: false)));
        Assert.True(layout.IsComplete);
        var pages = Pages(layout);
        var pdf = Export(pages, images.Read);
        return (pages, TextsOf(pdf));
    }

    private static byte[] Export(IReadOnlyList<LaidOutPage> pages, Func<string, ReadOnlyMemory<byte>>? images = null)
    {
        using var stream = new MemoryStream();
        PdfExport.Write(stream, pages, images ?? NoImages, Info, null, CancellationToken.None);
        return stream.ToArray();
    }

    private static List<string> TextsOf(byte[] pdf)
    {
        var path = Path.Combine(Path.GetTempPath(), "raffica-pdf-export-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            return Task.Run(async () =>
            {
                await using var document = await new PdfEngine().OpenAsync(path);
                var texts = new List<string>(document.PageCount);
                for (var i = 0; i < document.PageCount; i++)
                {
                    texts.Add(await document.GetTextAsync(i));
                }

                return texts;
            }).GetAwaiter().GetResult();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string LettersAndDigits(string text)
    {
        var letters = text.Where(char.IsLetterOrDigit).ToArray();
        Array.Sort(letters);
        return new string(letters);
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);

    [GeneratedRegex(@"/BaseFont\s*/[A-Z]{6}\+")]
    private static partial Regex SubsetName();

    [Fact]
    public void EveryPageOfTheExportedThesisHasText()
    {
        var (pages, texts) = s_thesis.Value;
        Assert.True(pages.Count > 300, $"the thesis has only {pages.Count} pages");
        Assert.Equal(pages.Count, texts.Count);
        for (var i = 0; i < texts.Count; i++)
        {
            Assert.False(string.IsNullOrWhiteSpace(texts[i]), $"page {i + 1} of the PDF has no text");
        }
    }

    [Fact]
    public void TheTextOfEachPageIsTheTextOfTheLaidOutPage()
    {
        var (pages, texts) = s_thesis.Value;
        Assert.Equal(pages.Count, texts.Count);
        for (var i = 0; i < pages.Count; i++)
        {
            var expected = LettersAndDigits(pages[i].Text);
            var actual = LettersAndDigits(texts[i]);
            Assert.True(expected == actual, $"page {i + 1}: the PDF has {actual.Length} letters and digits, the layout {expected.Length}");
        }
    }

    [Fact]
    public void TheExportEmbedsFontSubsets()
    {
        var pdf = Latin1(Export(Pages(Complete(P("Embedded fonts are subsets") + Sect()))));
        Assert.Contains("/FontFile2", pdf, StringComparison.Ordinal);
        Assert.Matches(SubsetName(), pdf);
    }

    [Fact]
    public void ALigatureExportsAsItsLetters()
    {
        // Calibri is drawn with the shipped Carlito, which has the ff, ffi, ffl and ti ligatures (the unstyled default, Caladea, has none). PDFium finds the
        // letters of an ff or ffi glyph by its glyph name even without the run's text; those of "ti" it finds only in the text Skia writes for the run (an
        // ActualText span), and only in order when the span covers the whole word (see GlyphDrawing.JoinLigatureWords).
        static string Calibri(string text) => $"<w:p><w:r><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\"/></w:rPr><w:t>{text}</w:t></w:r></w:p>";
        var pages = Pages(Complete(Calibri("office affluent") + Calibri("action") + Calibri("an action list of notifications") + Sect()));
        var runs = Runs(pages[0]);
        Assert.Equal(3, runs.Select(r => r.Baseline).Distinct().Count());
        Assert.All(runs.GroupBy(r => r.Baseline), line => Assert.True(line.Sum(r => r.Glyphs.Length) < line.Sum(r => r.Text.Length), "a line has no ligature"));

        var text = Assert.Single(TextsOf(Export(pages)));
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["office affluent", "action", "an action list of notifications"], lines);
    }

    /// <summary>Installed fonts that all have the same answer.</summary>
    private sealed class OneFont(FontFace face) : ISystemFonts
    {
        public FontFace? Match(string family, bool bold, bool italic) => face;
    }

    private static string TextOfExportIn(FontFace face, string text)
    {
        var style = (face.Bold ? "<w:b/>" : string.Empty) + (face.Italic ? "<w:i/>" : string.Empty);
        var body = $"<w:p><w:r><w:rPr><w:rFonts w:ascii=\"Installed\" w:hAnsi=\"Installed\" w:eastAsia=\"Installed\" w:cs=\"Installed\"/>{style}</w:rPr><w:t>{text}</w:t></w:r></w:p>";
        var pages = Pages(Finish(DocumentLayout.Create(LayoutModel.Document(body + Sect()), FontCatalog.CreateShipped(new OneFont(face)), new LayoutOptions())));
        Assert.All(Runs(pages[0]), run => Assert.Same(face, run.Face));
        return Assert.Single(TextsOf(Export(pages))).Trim();
    }

    // Skia refuses the bytes of some installed fonts, and such a face draws with the typeface of the system itself.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TextOfAFaceThatDrawsWithTheInstalledTypefaceIsTextInThePdf(bool bold, bool italic)
    {
        var style = new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        var installed = SKFontManager.Default.MatchCharacter(null, style, null, 'R');
        Assert.SkipWhen(installed is null, "This system has no installed font.");
        var face = FontFace.FromTypeface(installed, "Installed", bold, italic, (_, _) => null);
        Assert.NotNull(face);
        Assert.Same(installed, face.Typeface);

        Assert.Equal("Readable 123", TextOfExportIn(face, "Readable 123"));
    }

    // The faces as they come from the system: on macOS 15 the one for Japanese is of the kind above.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TextOfAFallbackFaceOfTheSystemIsTextInThePdf(bool bold, bool italic)
    {
        const string Text = "\u65E5\u672C\u8A9E";
        var catalog = FontCatalog.CreateShipped();
        var face = catalog.ResolveFallback(Text[0], bold, italic);
        Assert.SkipWhen(face is null, "This system has no font with Japanese characters.");
        Assert.Equal((bold, italic), (face.Bold, face.Italic));
        Assert.All(Text, c => Assert.Same(face, catalog.ResolveFallback(c, bold, italic)));

        Assert.Equal(Text, TextOfExportIn(face, Text));
    }

    [Fact]
    public void OnlyAWordWithALigatureBecomesOneCluster()
    {
        // "an action list": glyphs a n _ a c (ti) o n _ l i s t; the ti glyph covers two characters.
        const string Text = "an action list";
        int[] clusters = [0, 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 13];
        var offsets = new int[Text.Length];
        GlyphDrawing.Utf8Offsets(Text, offsets);
        Assert.True(GlyphDrawing.JoinLigatureWords(Text, clusters, offsets));
        Assert.Equal([0, 1, 2, 3, 3, 3, 3, 3, 3, 9, 10, 11, 12, 13], offsets);

        // No ligature: nothing changes; a surrogate pair drawn as one glyph is no ligature.
        var plain = new int[4];
        GlyphDrawing.Utf8Offsets("ab\uD83D\uDE00", plain);
        Assert.False(GlyphDrawing.JoinLigatureWords("ab\uD83D\uDE00", [0, 1, 2], plain));
        Assert.Equal([0, 1, 2, 2], plain);
    }

    [Fact]
    public void ANoBreakSpaceIsNoReplacementCharacter()
    {
        // A heading whose own text holds a no-break space after its number, as a hand-numbered heading often does.
        const char NoBreakSpace = '\u00A0';
        var styles = LayoutModel.StylesPart(
            "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>" +
            "<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:pPr><w:outlineLvl w:val=\"0\"/></w:pPr></w:style>");
        var body = $"<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t xml:space=\"preserve\">1{NoBreakSpace}Introduction</w:t></w:r></w:p>" +
            P("Body text") + Sect();
        var layout = Finish(DocumentLayout.Create(LayoutModel.Document(body, styles), ShippedFonts, new LayoutOptions(Markup: false)));
        var page = layout.Page(0);
        Assert.Contains(NoBreakSpace, page.Text);

        var text = Assert.Single(TextsOf(Export([page])));
        Assert.DoesNotContain('\uFFFD', text);
        var at = text.IndexOf("Introduction", StringComparison.Ordinal);
        Assert.True(at >= 2, "the PDF has no \"Introduction\" after the number");
        Assert.True(text[at - 1] is ' ' or NoBreakSpace, $"U+{(int)text[at - 1]:X4} stands between the number and the title");
        Assert.Equal('1', text[at - 2]);
    }

    [Fact]
    public void ADocumentRuleKeepsItsWidth()
    {
        var rule = new RuleItem(72f, 100f, 200f, 0.5f, 0xFF000000);
        var document = PageRenderer.RuleRect(rule, 1f, DrawTarget.Document);
        Assert.Equal((72f, 100f, 200f, 0.5f), document);
        var screen = PageRenderer.RuleRect(rule, 1f, DrawTarget.Screen);
        Assert.Equal(1f, screen.Height);
        Assert.Equal(200f, screen.Width);
    }

    private static byte[] NoiseJpeg(int size)
    {
        using var bitmap = new SKBitmap(size, size);
        var random = new Random(4242);
        var pixels = new byte[size * size * 4];
        random.NextBytes(pixels);
        for (var i = 3; i < pixels.Length; i += 4)
        {
            pixels[i] = 0xFF;
        }

        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    [Fact]
    public void AJpegIsEmbeddedAsJpeg()
    {
        var jpeg = NoiseJpeg(1500);
        var body = $"<w:p>{FloatLayoutTests.InlinePicture(300f, 300f)}</w:p>" + Sect();
        var layout = Finish(DocumentLayout.Create(LayoutModel.Document(body), ShippedFonts, new LayoutOptions(ImageBytes: _ => jpeg)));
        var page = layout.Page(0);
        Assert.Single(page.Items.OfType<ImageItem>());

        var pdf = Export([page], _ => jpeg);
        Assert.Contains("/DCTDecode", Latin1(pdf), StringComparison.Ordinal);
        Assert.True(pdf.Length < jpeg.Length + (200 * 1024), $"the PDF has {pdf.Length} bytes for a JPEG of {jpeg.Length}");
    }

    [Fact]
    public void APngPictureIsExportedAsAnImage()
    {
        using var bitmap = new SKBitmap(40, 20);
        bitmap.Erase(SKColors.Red);
        using var source = SKImage.FromBitmap(bitmap);
        using var encoded = source.Encode(SKEncodedImageFormat.Png, 100);
        var png = encoded.ToArray();
        var body = $"<w:p>{FloatLayoutTests.InlinePicture(80f, 40f)}</w:p>" + Sect();
        var layout = Finish(DocumentLayout.Create(LayoutModel.Document(body), ShippedFonts, new LayoutOptions(ImageBytes: _ => png)));
        var page = layout.Page(0);
        Assert.Single(page.Items.OfType<ImageItem>());

        using (var images = new PdfImages(_ => png))
        {
            var image = images.Get(new ImageRef("document#rId1"));
            Assert.NotNull(image);
            Assert.True(image.IsLazyGenerated, "the export keeps the encoded picture, not a decoded raster");
            Assert.Same(image, images.Get(new ImageRef("document#rId1")));
        }

        var pdf = Latin1(Export([page], _ => png));
        Assert.Matches(ImageXObject(), pdf);
        Assert.DoesNotContain("/DCTDecode", pdf, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"/Subtype\s*/Image")]
    private static partial Regex ImageXObject();

    private static byte[] HugePngHeader()
    {
        var bytes = new byte[64];
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), 20_000);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), 20_000);
        bytes[24] = 8;
        bytes[25] = 6;
        return bytes;
    }

    [Fact]
    public void AnOversizedOrBrokenPictureIsAPlaceholder()
    {
        var huge = HugePngHeader();
        var garbage = Enumerable.Range(0, 500).Select(i => (byte)(i * 7)).ToArray();
        var bytes = new Dictionary<string, byte[]> { ["document#rIdHuge"] = huge, ["document#rIdJunk"] = garbage };
        var body = $"<w:p>{FloatLayoutTests.InlinePicture(100f, 100f, "rIdHuge")}</w:p><w:p>{FloatLayoutTests.InlinePicture(80f, 80f, "rIdJunk")}</w:p>" + P("after") +
            "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>" + P("second page") + Sect();

        // Laid out without picture bytes, so both pictures are image items and the writer has to judge them itself.
        var pages = Pages(Complete(body));
        Assert.Equal(2, pages.SelectMany(p => p.Items.OfType<ImageItem>()).Count());

        using (var images = new PdfImages(id => bytes[id]))
        {
            Assert.Null(images.Get(new ImageRef("document#rIdHuge")));
            Assert.Null(images.Get(new ImageRef("document#rIdJunk")));
        }

        var pdf = Export(pages, id => bytes[id]);
        var texts = TextsOf(pdf);
        Assert.Equal(pages.Count, texts.Count);
        Assert.Contains("after", texts[0], StringComparison.Ordinal);
    }

    private sealed class CancelAfter(CancellationTokenSource source, int pages) : IProgress<int>
    {
        public List<int> Reported { get; } = [];

        public void Report(int value)
        {
            Reported.Add(value);
            if (value >= pages)
            {
                source.Cancel();
            }
        }
    }

    [Fact]
    public void CancellingStopsBetweenPages()
    {
        var body = string.Concat(Enumerable.Range(0, 4).Select(i => P("page " + i) + "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>")) + P("last") + Sect();
        var pages = Pages(Complete(body));
        Assert.True(pages.Count >= 4);

        using var source = new CancellationTokenSource();
        var progress = new CancelAfter(source, 2);
        using var stream = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() => PdfExport.Write(stream, pages, NoImages, Info, progress, source.Token));
        Assert.Equal([1, 2], progress.Reported);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using var nothing = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() => PdfExport.Write(nothing, pages, NoImages, Info, null, cancelled.Token));
        Assert.Equal(0, nothing.Length);
    }

    [Fact]
    public void ClustersAreUtf8ByteOffsetsAndALowSurrogateTakesThePairsStart()
    {
        var text = "a\u00E9\u20AC\uD83D\uDE00b\uD800c";
        var offsets = new int[text.Length];
        var bytes = GlyphDrawing.Utf8Offsets(text, offsets);
        Assert.Equal(Encoding.UTF8.GetByteCount(text), bytes);
        Assert.Equal([0, 1, 3, 6, 6, 10, 11, 14], offsets);
    }

    [Fact]
    public void TheMetadataNamesRafficaWrite()
    {
        var pdf = Latin1(Export(Pages(Complete(P("metadata") + Sect()))));
        Assert.Contains("Raffica Write", pdf, StringComparison.Ordinal);
        Assert.Contains("Title of the test", pdf, StringComparison.Ordinal);
        Assert.Contains("Author of the test", pdf, StringComparison.Ordinal);
    }
}
