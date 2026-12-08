using Raffica.Core.Printing;
using Raffica.Hosting.Printing.Cups;
using Raffica.Write.Layout;

namespace Raffica.Write.Printing;

/// <summary>
/// Prints the pages of a print snapshot through CUPS (Linux and macOS): the chosen pages are written as a PDF in memory with Write's own PDF writer and streamed to the
/// queue; copies and collation go to CUPS as job options. Platform-neutral: only the native CUPS calls (<see cref="NativeCupsJobApi"/>) need Linux or macOS.
/// </summary>
internal static class CupsPagePrinter
{
    /// <summary>
    /// Prints <paramref name="pages"/> with <paramref name="ticket"/>. The job title is the document name (never document text). Progress is 0 of N before the submit and N
    /// of N after it, N being the pages of one copy.
    /// </summary>
    /// <param name="ticket">What the user confirmed.</param>
    /// <param name="pages">The print snapshot.</param>
    /// <param name="progress">Told the progress.</param>
    /// <param name="token">Cancels the job; a job that was created is cancelled at the server.</param>
    /// <param name="api">The CUPS calls; <see langword="null"/> takes libcups.</param>
    /// <exception cref="PrintException">The queue refused the job.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static async Task PrintAsync(PrintTicket ticket, PrintPages pages, IProgress<PrintProgress> progress, CancellationToken token, ICupsJobApi? api = null)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(progress);
        token.ThrowIfCancellationRequested();

        var settings = ticket.Settings;
        var plan = PrintPlan.Create(pages.Pages.Count, pages.CurrentPage, settings);
        var options = CupsOptions.Build(settings, plan, rangesInDocument: true);
        var printer = settings.Printer.Length > 0 ? settings.Printer : await DefaultPrinterAsync(token).ConfigureAwait(false);
        if (!CupsOptions.IsValidPrinterName(printer))
        {
            throw new PrintException(Shell.Localization.ShellStrings.PrintErrorStart);
        }

        var title = CupsOptions.SanitizeTitle(pages.DocumentName);
        var total = plan.Pages.Count;
        progress.Report(new PrintProgress(0, total, []));

        using var document = new MemoryStream();
        var chosen = plan.Pages.Select(index => pages.Pages[index]).ToArray();
        await Task.Run(() => PdfExport.Write(document, chosen, pages.ImageBytes, new PdfExportInfo(title, string.Empty), null, token), CancellationToken.None).ConfigureAwait(false);

        document.Position = 0;
        await CupsSubmission.SubmitAsync(printer, title, options, document, token, api).ConfigureAwait(false);
        progress.Report(new PrintProgress(total, total, []));
    }

    private static Task<string> DefaultPrinterAsync(CancellationToken token)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            return CupsPrintService.DefaultPrinterAsync(token);
        }

        throw new PrintException(Shell.Localization.ShellStrings.PrintNoService);
    }
}
