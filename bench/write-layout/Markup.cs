using System.Diagnostics;
using System.Globalization;
using Raffica.Write.Docx;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace WriteLayoutBench;

/// <summary>
/// <c>markup</c>: the full layout of the thesis with 200 tracked changes added by this tool (measurement only, never saved), once with the markup on and once with it off, interleaved,
/// the median of each. The stop condition of milestone 4.6a: the markup may cost at most 10 percent of the full layout. Exit 1 when it costs more.
/// </summary>
internal static class MarkupCommand
{
    private const double Limit = 1.10;

    // Bytes allocated by each full layout (the whole process, precise), to see that the markup-off path allocates no more than it did before the markup existed.
    private static readonly List<long> s_allocatedOff = [];
    private static readonly List<long> s_allocatedOn = [];

    public static int Run(Options options, TextWriter output, TextWriter error)
    {
        var file = options.FileOrThesis();
        if (!File.Exists(file))
        {
            return Program.Fail(error, "the file does not exist");
        }

        var count = Math.Max(0, options.Int("--revisions", 200));
        var runs = Math.Max(1, options.Int("--runs", 7));
        var bytes = File.ReadAllBytes(file);
        using var docx = DocxFile.Open(bytes);
        var added = AddRevisions(docx.Model, count);
        var fonts = FontCatalog.CreateShipped();
        var images = new PackageImages(bytes);

        // Two rounds that count for nothing (the first lays out the fonts and warms the code).
        LayOut(docx, fonts, images, markup: false, out _);
        LayOut(docx, fonts, images, markup: true, out _);
        var off = new List<double>();
        var on = new List<double>();
        var pagesOff = 0;
        var pagesOn = 0;
        for (var i = 0; i < runs; i++)
        {
            pagesOff = LayOut(docx, fonts, images, markup: false, out var ms);
            off.Add(ms);
            pagesOn = LayOut(docx, fonts, images, markup: true, out ms);
            on.Add(ms);
        }

        var medianOff = Phases.Median([.. off]);
        var medianOn = Phases.Median([.. on]);
        var ratio = medianOn / Math.Max(0.001, medianOff);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"revisions={added} pages off={pagesOff} on={pagesOn}"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"full layout median markup off={medianOff:0.0} ms on={medianOn:0.0} ms ratio={ratio:0.000} over {runs} runs"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"allocated per full layout (median) markup off={Median(s_allocatedOff) / 1048576.0:0.00} MiB on={Median(s_allocatedOn) / 1048576.0:0.00} MiB"));
        if (ratio > Limit)
        {
            error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"write-layout-bench: the markup makes the full layout {(ratio - 1) * 100:0.0} percent slower, more than 10 percent"));
            return 1;
        }

        return 0;
    }

    private static long Median(List<long> values) => values.Order().ElementAt(values.Count / 2);

    private static int LayOut(DocxFile docx, FontCatalog fonts, PackageImages images, bool markup, out double milliseconds)
    {
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var clock = Stopwatch.StartNew();
        var layout = DocumentLayout.Create(docx.Model, fonts, new LayoutOptions(LayoutMode.Pages, ImageBytes: images.Read, Markup: markup));
        layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
        if (!layout.IsComplete)
        {
            throw new InvalidOperationException("the layout did not complete");
        }

        milliseconds = clock.Elapsed.TotalMilliseconds;
        (markup ? s_allocatedOn : s_allocatedOff).Add(GC.GetTotalAllocatedBytes(precise: true) - before);
        return layout.LaidOutPages;
    }

    // Every 7th body paragraph with runs gets a change, alternating an insertion (the first run wrapped) and a deletion (a new run of deleted words), until there are enough. The dates and the
    // authors are made up and the same on every call; the model is changed in memory only.
    private static int AddRevisions(WordDocument model, int count)
    {
        string[] authors = ["Ada Reviewer", "Ben Editor", "Cleo Author"];
        var added = 0;
        var candidate = 0;
        for (var pass = 0; added < count && pass < 8; pass++)
        {
            foreach (var block in model.Body.Blocks)
            {
                if (added >= count)
                {
                    break;
                }

                if (block is not Paragraph paragraph || paragraph.Inlines.Count == 0 || paragraph.Inlines[0] is not Run first || candidate++ % 7 != pass % 7)
                {
                    continue;
                }

                var info = new RevisionInfo(1000 + added, authors[added % authors.Length], "2026-03-02T09:00:00Z");
                if (added % 2 == 0)
                {
                    var change = new TrackedChange(TrackedChangeKind.Insert, info);
                    paragraph.Inlines[0] = change;
                    change.Inlines.Add(first);
                }
                else
                {
                    var change = new TrackedChange(TrackedChangeKind.Delete, info);
                    var run = new Run();
                    run.Content.Add(new DeletedText("these words were deleted by a reviewer "));
                    change.Inlines.Add(run);
                    paragraph.Inlines.Insert(1, change);
                }

                added++;
            }
        }

        return added;
    }
}
