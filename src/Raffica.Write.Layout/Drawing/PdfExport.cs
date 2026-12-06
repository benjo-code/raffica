using SkiaSharp;

namespace Raffica.Write.Layout;

/// <summary>What the PDF says about itself: its title and author (the metadata of the document information).</summary>
public sealed record PdfExportInfo(string Title, string Author);

/// <summary>
/// Writes laid-out pages as a PDF: one PDF page per <see cref="LaidOutPage"/> at the page's own size, drawn with <see cref="DrawTarget.Document"/>, so the text is
/// real text (a ligature as its letters) in embedded font subsets and every rule keeps its width. Only the items of the pages are drawn: nothing of an overlay
/// (selection, spelling marks, comment fill) can reach the file. The pages must have been laid out with the markup off (print and export never show ghost text).
/// </summary>
public static class PdfExport
{
    /// <summary>The <c>Creator</c> and <c>Producer</c> of every PDF this writes.</summary>
    public const string Producer = "Raffica Write";

    /// <summary>
    /// Writes <paramref name="pages"/> to <paramref name="output"/>. Pictures come from <paramref name="imageBytes"/> by image id, each read and decoded once per
    /// export (see <see cref="PdfImages"/>); a picture that cannot be drawn is the marked box. Runs on the calling thread.
    /// </summary>
    /// <param name="output">The stream the PDF is written to; it is neither closed nor rewound. On a failure or a cancellation it holds a partial file.</param>
    /// <param name="pages">The pages, in order; nothing in them is changed.</param>
    /// <param name="imageBytes">The bytes of a picture by image id; it may throw for a missing part.</param>
    /// <param name="info">Title and author of the document.</param>
    /// <param name="progress">Told the number of pages written after each page; called on this thread.</param>
    /// <param name="token">Checked before each page.</param>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled; the export stopped between two pages.</exception>
    public static void Write(
        Stream output, IReadOnlyList<LaidOutPage> pages, Func<string, ReadOnlyMemory<byte>> imageBytes, PdfExportInfo info, IProgress<int>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(imageBytes);
        ArgumentNullException.ThrowIfNull(info);
        token.ThrowIfCancellationRequested();

        var now = DateTime.Now;
        var metadata = SKDocumentPdfMetadata.Default;
        metadata.Title = info.Title;
        metadata.Author = info.Author;
        metadata.Creator = Producer;
        metadata.Producer = Producer;
        metadata.Creation = now;
        metadata.Modified = now;
        metadata.PdfA = false;

        using var images = new PdfImages(imageBytes);
        using var document = SKDocument.CreatePdf(output, metadata) ?? throw new InvalidOperationException("Skia did not create a PDF document.");
        var closed = false;
        try
        {
            for (var i = 0; i < pages.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var page = pages[i] ?? throw new ArgumentException("A page of the list is null.", nameof(pages));
                var canvas = document.BeginPage(PageSide(page.Width), PageSide(page.Height));
                PageRenderer.Draw(canvas, page, 1f, images.Get, DrawTarget.Document);
                document.EndPage();
                progress?.Report(i + 1);
            }

            document.Close();
            closed = true;
        }
        finally
        {
            if (!closed)
            {
                document.Abort();
            }
        }
    }

    // A PDF page needs a positive, finite size; a page with none (never made by the layout) becomes a point square rather than a failure.
    private static float PageSide(float points) => float.IsFinite(points) && points > 0f && points < 1_000_000f ? points : 1f;
}
