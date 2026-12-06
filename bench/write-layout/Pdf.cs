using System.Diagnostics;
using System.Globalization;
using Raffica.Write.Docx;
using Raffica.Write.Layout;

namespace WriteLayoutBench;

/// <summary>
/// <c>pdf --file &lt;docx&gt; --out &lt;pdf&gt; [--runs 10] [--warmup 2]</c>: lays the whole document out (pages, markup off, as print and export do) and writes it as a
/// PDF with <see cref="PdfExport"/>, in this process, warm-up runs first; prints each run and the medians of the layout and the write. The last run's PDF is kept at
/// <c>--out</c>. Only a Native AOT publish is timed. The output never contains document text.
/// </summary>
internal static class PdfCommand
{
    public static int Run(Options options, TextWriter output, TextWriter error)
    {
        if (ChildProcess.RefuseJit(error))
        {
            return 2;
        }

        var file = options.RequireFile();
        var target = options.Value("--out") ?? throw new UsageException("--out <pdf> is required");
        if (!File.Exists(file))
        {
            return Program.Fail(error, "the file does not exist");
        }

        var runs = Math.Max(1, options.Int("--runs", 10));
        var warmup = options.Int("--warmup", 2);
        var bytes = File.ReadAllBytes(file);
        var fonts = FontCatalog.CreateShipped();
        var layouts = new List<double>();
        var writes = new List<double>();
        byte[]? pdf = null;
        var pageCount = 0;
        for (var i = 0; i < warmup + runs; i++)
        {
            using var docx = DocxFile.Open(bytes);
            var images = new PackageImages(bytes);
            var clock = Stopwatch.StartNew();
            var layout = DocumentLayout.Create(docx.Model, fonts, new LayoutOptions(LayoutMode.Pages, ImageBytes: images.Read, Markup: false));
            layout.LayOutRestAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            if (!layout.IsComplete)
            {
                throw new InvalidOperationException("the layout did not complete");
            }

            var pages = new List<LaidOutPage>(layout.LaidOutPages);
            for (var p = 0; p < layout.LaidOutPages; p++)
            {
                pages.Add(layout.Page(p));
            }

            var layoutMs = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            using var stream = new MemoryStream();
            PdfExport.Write(stream, pages, images.Read, new PdfExportInfo("write-layout-bench", string.Empty), null, CancellationToken.None);
            var writeMs = clock.Elapsed.TotalMilliseconds;

            var counted = i >= warmup;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{(counted ? "run" : "warmup")} {(counted ? i - warmup + 1 : i + 1)}: layout {layoutMs:0.0} ms, write {writeMs:0.0} ms, {pages.Count} pages, {stream.Length} bytes"));
            if (counted)
            {
                layouts.Add(layoutMs);
                writes.Add(writeMs);
            }

            pdf = stream.ToArray();
            pageCount = pages.Count;
        }

        File.WriteAllBytes(target, pdf!);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"median layout: {Phases.Median(layouts):0.0} ms, median write: {Phases.Median(writes):0.0} ms over {layouts.Count} runs ({pageCount} pages)"));
        return 0;
    }
}
