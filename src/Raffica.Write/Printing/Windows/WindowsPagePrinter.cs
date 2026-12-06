using System.Runtime.Versioning;
using Raffica.Core.Pdf;
using Raffica.Core.Printing;
using Raffica.Hosting.Printing.Windows;
using Raffica.Write.Layout;

namespace Raffica.Write.Printing.Windows;

/// <summary>
/// Prints the pages of a print snapshot on Windows: one GDI document on the ticket's device context, each page drawn by <see cref="GdiPageDrawer"/> (glyph output in
/// Write's own fonts). The page range, copies and collating come from <see cref="PrintPlan"/>; each page is placed by <see cref="PrintPlacement"/>, turned onto the paper
/// when its orientation differs (no paper change per section).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsPagePrinter
{
    /// <summary>
    /// Prints <paramref name="pages"/> with <paramref name="ticket"/>. One background thread ("Raffica.Print") owns the device context for the whole job. A page that fails
    /// to draw is ended (the spooler never gets half a page) and reported in <see cref="PrintProgress.FailedPages"/>; a failure of the spooler ends the job with a
    /// <see cref="PrintException"/> and a cancellation between two pages with an <see cref="OperationCanceledException"/>; either aborts the document.
    /// </summary>
    public static Task PrintAsync(WindowsPrintTicket ticket, PrintPages pages, IProgress<PrintProgress> progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(progress);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Run(ticket, pages, progress, token);
                completion.SetResult();
            }
            catch (OperationCanceledException)
            {
                completion.SetCanceled(token);
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Raffica.Print",
        };
        thread.Start();
        return completion.Task;
    }

    private static void Run(WindowsPrintTicket ticket, PrintPages pages, IProgress<PrintProgress> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var context = ticket.DeviceContext;
        ObjectDisposedException.ThrowIf(context == 0, ticket);
        var settings = ticket.Settings;
        var plan = PrintPlan.Create(pages.Pages.Count, pages.CurrentPage, settings);
        using var images = new ImageCache(pages.ImageBytes, ImageCacheLimits.Default, decodeOnGet: true);
        using var document = GdiPrintDocument.Start(context, pages.DocumentName, ticket.OutputFile);
        using var fonts = new GdiFonts(context);
        var drawer = new GdiPageDrawer(context, images, fonts);
        var area = document.Area;
        var failed = new List<int>();
        for (var done = 0; done < plan.Sequence.Count; done++)
        {
            token.ThrowIfCancellationRequested();
            var index = plan.Sequence[done];
            document.StartPage();
            var drawn = Draw(drawer, pages.Pages[index], area, settings.Scaling);

            // A page that was started is always ended, so the spooler never gets half a page.
            document.EndPage();
            images.ReleaseRetired();
            if (!drawn && !failed.Contains(index))
            {
                failed.Add(index);
            }

            progress.Report(new PrintProgress(done + 1, plan.Sequence.Count, failed.ToArray()));
        }

        document.Finish();
    }

    private static bool Draw(GdiPageDrawer drawer, LaidOutPage page, GdiPageArea area, PrintScaling scaling)
    {
        try
        {
            var placement = PrintPlacement.Plan(new PdfPageSize(page.Width, page.Height), area.Points, scaling).ToDevice(area.DpiX, area.DpiY);

            // A page the drawer could not place is a failed page, not a blank one on paper.
            return drawer.Draw(page, placement);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}
