using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Text;
using Raffica.Core.Pdf;
using Raffica.Core.Printing;
using Raffica.Hosting.Printing.Windows;
using Raffica.Write.Documents;
using Raffica.Write.Docx;
using Raffica.Write.Layout;
using Raffica.Write.Printing;
using Raffica.Write.Printing.Windows;
using Xunit;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>The thesis laid out once for the print tests: every page with the markup off, and its pictures.</summary>
public sealed class PrintedThesis : IDisposable
{
    private readonly PackageImageSource _images;

    public PrintedThesis()
    {
        Fonts = FontCatalog.CreateShipped();
        var path = RepoPaths.Corpus("thesis");
        _images = new PackageImageSource(File.ReadAllBytes(path));
        using var docx = DocxFile.Open(path);
        var layout = DocumentLayout.Create(docx.Model, Fonts, new LayoutOptions(LayoutMode.Pages, ImageBytes: _images.Read, Markup: false));
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        Pages = [.. Enumerable.Range(0, layout.LaidOutPages).Select(layout.Page)];
    }

    internal FontCatalog Fonts { get; }

    internal IReadOnlyList<LaidOutPage> Pages { get; }

    internal PrintPages Print => new(Pages, 0, "thesis.docx", _images.Read);

    public void Dispose() => _images.Dispose();
}

/// <summary>
/// Write prints on Windows with GDI glyph output (milestone 4.7, task 7): each page goes into the device context of "Microsoft Print to PDF" and the printed file is read
/// back with PDFium. Skipped where that printer is absent.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPagePrinterTests : IClassFixture<PrintedThesis>, IDisposable
{
    private const string PdfPrinter = "Microsoft Print to PDF";

    private readonly PrintedThesis _thesis;
    private readonly string _work = Directory.CreateTempSubdirectory("raffica-gdiprint-").FullName;

    public WindowsPagePrinterTests(PrintedThesis thesis) => _thesis = thesis;

    public void Dispose()
    {
        GdiFonts.ForceMismatch = null;
        Directory.Delete(_work, recursive: true);
    }

    private sealed class Reports : IProgress<PrintProgress>
    {
        public List<PrintProgress> All { get; } = [];

        public void Report(PrintProgress value)
        {
            lock (All)
            {
                All.Add(value);
            }
        }
    }

    private static string Letters(string text) => new([.. text.Where(char.IsLetterOrDigit)]);

    private static WindowsPrintTicket Ticket(PrintSettings settings, string output)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Printing needs Windows.");
        try
        {
            return WindowsPrintService.CreateTicket(PdfPrinter, settings, output);
        }
        catch (PrintException)
        {
            Assert.Skip($"The printer \"{PdfPrinter}\" is not installed.");
            throw;
        }
    }

    // Prints and returns the file and the progress; the job runs to its end.
    private async Task<(string Path, Reports Reports, TimeSpan Time)> PrintAsync(PrintPages pages, PrintSettings settings, string name = "printed.pdf")
    {
        var output = Path.Combine(_work, name);
        var reports = new Reports();
        using var ticket = Ticket(settings with { Scaling = PrintScaling.ActualSize }, output);
        var watch = Stopwatch.StartNew();
        await WindowsPagePrinter.PrintAsync(ticket, pages, reports, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken);
        watch.Stop();
        Assert.True(File.Exists(output));
        return (output, reports, watch.Elapsed);
    }

    private static async Task<List<string>> TextsAsync(string path)
    {
        await using var printed = await new PdfEngine().OpenAsync(path, cancellationToken: TestContext.Current.CancellationToken);
        var texts = new List<string>();
        for (var i = 0; i < printed.PageCount; i++)
        {
            texts.Add(await printed.GetTextAsync(i, TestContext.Current.CancellationToken));
        }

        return texts;
    }

    private static PrintSettings Range(string range) => new() { Pages = PrintPageChoice.Range, Range = range };

    private void AssertPrintedTextIs(List<string> printed, IEnumerable<int> pageNumbers)
    {
        var expected = pageNumbers.Select(n => Letters(_thesis.Pages[n - 1].Text)).ToList();
        Assert.Equal(expected.Count, printed.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.False(string.IsNullOrEmpty(expected[i]), "the laid-out page has text");
            Assert.Equal(expected[i], Letters(printed[i]));
        }
    }

    [Fact]
    public void APageThatCannotBePlacedIsAFailureNotABlankPage()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "GDI needs Windows.");

        // An empty placement makes no world transform: the drawer says so, and the printer then counts the page among the failed ones (it would print blank).
        using var images = new ImageCache(_thesis.Print.ImageBytes, ImageCacheLimits.Default, decodeOnGet: true);
        using var fonts = new GdiFonts(0);
        var drawer = new GdiPageDrawer(0, images, fonts);

        Assert.False(drawer.Draw(_thesis.Pages[0], new DevicePlacement(0, 0, 0, 0, 0)));
    }

    [Fact]
    public async Task PrintedPagesCarryTheTextOfTheLaidOutPages()
    {
        var (path, reports, time) = await PrintAsync(_thesis.Print, Range("1-6"));

        TestContext.Current.SendDiagnosticMessage($"thesis 1-6: {time.TotalMilliseconds:F0} ms");
        AssertPrintedTextIs(await TextsAsync(path), Enumerable.Range(1, 6));
        Assert.Equal(6, reports.All[^1].Done);
        Assert.Equal(6, reports.All[^1].Total);
        Assert.Empty(reports.All[^1].FailedPages);
    }

    [Fact]
    public async Task TheLastEightPagesPrintTheAppendixPages()
    {
        var last = _thesis.Pages.Count;
        var first = last - 7;

        var (path, _, _) = await PrintAsync(_thesis.Print, Range($"{first}-{last}"));

        AssertPrintedTextIs(await TextsAsync(path), Enumerable.Range(first, 8));
    }

    [Fact]
    public async Task UncollatedCopiesPrintEachPageTwiceInARow()
    {
        var (path, _, _) = await PrintAsync(_thesis.Print, Range("2-3") with { Copies = 2, Collate = false });

        AssertPrintedTextIs(await TextsAsync(path), [2, 2, 3, 3]);
    }

    // The modern Windows 11 print dialog offers no copies for "Microsoft Print to PDF", so the check of the app could not ask for them:
    // this is the collated half of the copies, through the same GDI job.
    [Fact]
    public async Task CollatedCopiesPrintTheWholeRangeTwiceInOrder()
    {
        var (path, _, _) = await PrintAsync(_thesis.Print, Range("2-3") with { Copies = 2, Collate = true });

        AssertPrintedTextIs(await TextsAsync(path), [2, 3, 2, 3]);
    }

    [Fact]
    public async Task ANoBreakSpaceComesBackAsASpace()
    {
        var (pages, images) = LayOut(MiniDocx.Paragraphs("<w:p><w:r><w:rPr><w:rFonts w:ascii=\"Cambria\" w:hAnsi=\"Cambria\"/><w:b/><w:sz w:val=\"32\"/></w:rPr><w:t>1\u00A0Introduction</w:t></w:r></w:p>"));
        using (images)
        {
            Assert.Contains(pages[0].Items.OfType<GlyphRunItem>(), r => r.Text.Span.Contains('\u00A0'));

            var (path, _, _) = await PrintAsync(new PrintPages(pages, 0, "nbsp.docx", images.Read), new PrintSettings());

            var text = (await TextsAsync(path)).Single();
            Assert.DoesNotContain('\uFFFD', text);
            Assert.Contains("1 Introduction", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ALandscapeSectionIsTurnedOntoThePaper()
    {
        var (pages, images) = LayOut(MiniDocx.Paragraphs(
            "<w:p><w:r><w:t>Portrait page</w:t></w:r></w:p>"
            + "<w:p><w:pPr><w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:pPr></w:p>"
            + "<w:p><w:r><w:t>Landscape page</w:t></w:r></w:p>",
            "<w:pgSz w:w=\"15840\" w:h=\"12240\" w:orient=\"landscape\"/>"));
        using (images)
        {
            Assert.Contains(pages, p => p.Width > p.Height);
            Assert.Contains(pages, p => p.Height > p.Width);

            var (path, reports, _) = await PrintAsync(new PrintPages(pages, 0, "landscape.docx", images.Read), new PrintSettings());

            Assert.Empty(reports.All[^1].FailedPages);
            await using var printed = await new PdfEngine().OpenAsync(path, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(pages.Count, printed.PageCount);
            var paper = await printed.GetPageSizeAsync(0, TestContext.Current.CancellationToken);
            for (var i = 0; i < printed.PageCount; i++)
            {
                Assert.Equal(paper, await printed.GetPageSizeAsync(i, TestContext.Current.CancellationToken));
                Assert.Equal(Letters(pages[i].Text), Letters(await printed.GetTextAsync(i, TestContext.Current.CancellationToken)));
                Assert.NotEmpty(Letters(pages[i].Text));
            }
        }
    }

    [Fact]
    public async Task AFontWhoseInstalledVersionDiffersIsDrawnAsOutlines()
    {
        var (pages, images) = LayOut(MiniDocx.Paragraphs("<w:p><w:r><w:rPr><w:sz w:val=\"96\"/></w:rPr><w:t>Outline</w:t></w:r></w:p>"));
        using (images)
        {
            GdiFonts.ForceMismatch = _ => true;
            var (path, reports, _) = await PrintAsync(new PrintPages(pages, 0, "outline.docx", images.Read), new PrintSettings());

            Assert.Empty(reports.All[^1].FailedPages);
            var run = pages[0].Items.OfType<GlyphRunItem>().First(r => r.Text.Length > 0);
            var xs = run.Xs.ToArray();
            await using var printed = await new PdfEngine().OpenAsync(path, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Empty(Letters(await printed.GetTextAsync(0, TestContext.Current.CancellationToken)));
            var dark = await DarkPixelsAsync(printed, pages[0], run.X, run.Baseline - run.Size, run.X + xs[^1] + run.Size, run.Baseline);
            Assert.True(dark > 200, $"the outlines of the run are drawn ({dark} dark pixels)");
        }
    }

    [Fact]
    public async Task ABrokenPictureIsAPlaceholderOnPaper()
    {
        var (pages, images) = LayOut(MiniDocx.WithPicture(Encoding.ASCII.GetBytes("this is not a picture")));
        using (images)
        {
            var (path, reports, _) = await PrintAsync(new PrintPages(pages, 0, "broken.docx", images.Read), new PrintSettings());

            Assert.Empty(reports.All[^1].FailedPages);
            var (x, y, width, height) = pages[0].Items switch
            {
                var items when items.OfType<ImageItem>().FirstOrDefault() is { } picture => (picture.X, picture.Y, picture.Width, picture.Height),
                var items => items.OfType<PlaceholderItem>().Select(p => (p.X, p.Y, p.Width, p.Height)).First(),
            };
            await using var printed = await new PdfEngine().OpenAsync(path, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Contains("Before", await printed.GetTextAsync(0, TestContext.Current.CancellationToken), StringComparison.Ordinal);

            // The diagonals of the marked box cross the middle of the picture's box.
            var middle = await DarkPixelsAsync(printed, pages[0], x + (width * 0.4f), y + (height * 0.4f), x + (width * 0.6f), y + (height * 0.6f), threshold: 200);
            Assert.True(middle > 0, "the marked box is drawn where the picture is");
        }
    }

    // The number of pixels darker than the threshold in a box of the laid-out page (points), on the printed page rendered at one pixel per point. The page sits in the middle
    // of the paper (actual size, Microsoft Print to PDF has no unprintable margin).
    private static async Task<int> DarkPixelsAsync(PdfDocument printed, LaidOutPage page, float left, float top, float right, float bottom, int threshold = 128)
    {
        var paper = await printed.GetPageSizeAsync(0, TestContext.Current.CancellationToken);
        var offsetX = (paper.Width - page.Width) / 2;
        var offsetY = (paper.Height - page.Height) / 2;
        var image = await printed.RenderPageAsync(0, 1.0, cancellationToken: TestContext.Current.CancellationToken);
        var pixels = image.Pixels.Span;
        var count = 0;
        for (var y = Math.Max(0, (int)(top + offsetY)); y < Math.Min(image.Height, (int)(bottom + offsetY)); y++)
        {
            for (var x = Math.Max(0, (int)(left + offsetX)); x < Math.Min(image.Width, (int)(right + offsetX)); x++)
            {
                var at = (y * image.Stride) + (x * 4);
                if (pixels[at] < threshold || pixels[at + 1] < threshold || pixels[at + 2] < threshold)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private (IReadOnlyList<LaidOutPage> Pages, PackageImageSource Images) LayOut(byte[] docx)
    {
        var images = new PackageImageSource(docx);
        using var file = DocxFile.Open(docx);
        var layout = DocumentLayout.Create(file.Model, _thesis.Fonts, new LayoutOptions(LayoutMode.Pages, ImageBytes: images.Read, Markup: false));
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        return ([.. Enumerable.Range(0, layout.LaidOutPages).Select(layout.Page)], images);
    }

    /// <summary>Small DOCX files for the print tests.</summary>
    private static class MiniDocx
    {
        private const string Letter = "<w:pgSz w:w=\"12240\" w:h=\"15840\"/>";

        public static byte[] Paragraphs(string body, string pageSize = Letter) => Package(body, pageSize, picture: null);

        public static byte[] WithPicture(byte[] picture) => Package(
            "<w:p><w:r><w:t>Before the picture</w:t></w:r></w:p>"
            + "<w:p><w:r><w:drawing><wp:inline><wp:extent cx=\"1828800\" cy=\"1828800\"/><wp:docPr id=\"1\" name=\"P1\"/>"
            + "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic><pic:blipFill><a:blip r:embed=\"rIdPic1\"/></pic:blipFill></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>"
            + "<w:p><w:r><w:t>After the picture</w:t></w:r></w:p>",
            Letter,
            picture);

        private static byte[] Package(string body, string pageSize, byte[]? picture)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                var pictureRelationship = picture is null
                    ? string.Empty
                    : "<Relationship Id=\"rIdPic1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/p1.png\"/>";
                if (picture is not null)
                {
                    Add(zip, "word/media/p1.png", picture);
                }

                Add(zip, "[Content_Types].xml", Utf8("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>"));
                Add(zip, "_rels/.rels", Utf8("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>"));
                Add(zip, "word/_rels/document.xml.rels", Utf8("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + pictureRelationship + "</Relationships>"));
                Add(zip, "word/document.xml", Utf8("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><w:body>"
                    + body + "<w:sectPr>" + pageSize + "<w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>"));
            }

            return stream.ToArray();
        }

        private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

        private static void Add(ZipArchive zip, string name, byte[] bytes)
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(bytes);
        }
    }
}
