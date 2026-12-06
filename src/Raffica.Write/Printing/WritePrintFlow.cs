using System.Globalization;
using Avalonia.Threading;
using Raffica.Core.Printing;
using Raffica.Hosting.Printing;
using Raffica.Hosting.Printing.Windows;
using Raffica.Shell.Localization;
using Raffica.Write.Documents;
using Raffica.Write.Printing.Windows;
using Raffica.Write.Settings;

namespace Raffica.Write.Printing;

/// <summary>
/// The Print command of Write: takes the print snapshot (<see cref="PrintSnapshot.TakeAsync"/>: the whole document, the fields settled, the markup off), asks for the choices (the dialog of the system where there is
/// one, the shell's <see cref="PrintCard"/> elsewhere) and runs the job on the platform printer (<see cref="WindowsPagePrinter"/> for the ticket of the Windows dialog, <see cref="CupsPagePrinter"/> otherwise) with a
/// <see cref="PrintJobCard"/> (progress, Cancel). Failed pages and errors are told in a <see cref="PrintMessageCard"/> worded by <see cref="PrintErrors.Text"/> (never an exception message); a cancelled job ends quietly.
/// Closing the tab cancels the job (the tab's token is linked in), so does <see cref="Cancel"/> (the window closing). The ticket is disposed on every path and nothing keeps the snapshot after the run. One job at a time.
/// </summary>
/// <remarks><b>Threading.</b> Made, called and continued on the UI thread (the Windows dialog needs the thread of the caller); the job runs on its own thread and its progress is posted to the dispatcher captured at construction.</remarks>
internal sealed class WritePrintFlow
{
    private const int MaxListedPages = 10;

    private readonly Func<IPrintDestinations> _destinations;
    private readonly PrintPresenter _presenter;
    private readonly Func<WriteSettings> _settings;
    private readonly Action<string> _rememberPrinter;
    private readonly Func<nint> _owner;
    private readonly Dispatcher _dispatcher;
    private CancellationTokenSource? _cancel;

    /// <param name="destinations">The print system (the dialog or the printer list); asked lazily, on the first print.</param>
    /// <param name="presenter">Where the print card, the job card and the messages appear.</param>
    /// <param name="settings">The Write settings in force (the printer used last, the scaling).</param>
    /// <param name="rememberPrinter">Stores the printer a job was sent to.</param>
    /// <param name="owner">The native handle of the window that owns the system dialog (0: none).</param>
    public WritePrintFlow(Func<IPrintDestinations> destinations, PrintPresenter presenter, Func<WriteSettings> settings, Action<string> rememberPrinter, Func<nint> owner)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        ArgumentNullException.ThrowIfNull(presenter);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rememberPrinter);
        ArgumentNullException.ThrowIfNull(owner);
        _destinations = destinations;
        _presenter = presenter;
        _settings = settings;
        _rememberPrinter = rememberPrinter;
        _owner = owner;
        _dispatcher = Dispatcher.UIThread;
    }

    /// <summary>Raised on the UI thread when a run starts and when it ends (the commands read their states again).</summary>
    public event Action? RunningChanged;

    /// <summary>The job (test seam): prints the snapshot with the ticket; by default the platform printer of the ticket.</summary>
    internal Func<PrintTicket, PrintPages, IProgress<PrintProgress>, CancellationToken, Task> Job { get; set; } = PrintOnPlatform;

    /// <summary>Whether a print runs (from the snapshot to the end of the job). UI thread.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Cancels the running print, if any (the window is closing).</summary>
    public void Cancel()
    {
        try
        {
            _cancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run ended meanwhile.
        }
    }

    /// <summary>The text for a page list: the pages counted from 1, ascending, the first ten, then "and 40 more".</summary>
    /// <param name="failedPages">The pages that failed, from 0.</param>
    internal static string FailedPagesText(IReadOnlyList<int> failedPages)
    {
        ArgumentNullException.ThrowIfNull(failedPages);
        var pages = failedPages.Distinct().Order().ToList();
        var listed = string.Join(", ", pages.Take(MaxListedPages).Select(p => (p + 1).ToString(CultureInfo.InvariantCulture)));
        return pages.Count > MaxListedPages ? WriteStrings.Fill(WriteStrings.PrintFailedMoreFormat, listed, pages.Count - MaxListedPages) : listed;
    }

    /// <summary>Prints <paramref name="tab"/>; see the class. Returns when the job has ended or nothing was printed; never throws for a failed print (it is told).</summary>
    public async Task RunAsync(WriteTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (IsRunning || tab.IsDisposed)
        {
            return;
        }

        IsRunning = true;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(tab.Token);
        _cancel = cancel;
        var token = cancel.Token;
        PrintJobCard? card = null;
        PrintTicket? ticket = null;
        RunningChanged?.Invoke();
        try
        {
            var destinations = _destinations();
            if (!destinations.IsAvailable)
            {
                _presenter.Message(WriteStrings.ReasonPrintUnavailable);
                return;
            }

            // The snapshot can take a moment (the fields settled, a layout of its own): the card shows it, with Cancel.
            card = ShowJob(tab, cancel);
            var pages = await PrintSnapshot.TakeAsync(tab, token);
            _presenter.HideJob(card);
            card = null;
            if (token.IsCancellationRequested || tab.IsDisposed)
            {
                return;
            }

            if (pages is null || pages.Pages.Count == 0)
            {
                _presenter.Message(ShellStrings.PrintErrorStart);
                return;
            }

            ticket = await AskAsync(destinations, tab, pages);
            if (ticket is null || token.IsCancellationRequested || tab.IsDisposed)
            {
                return;
            }

            if (ticket.Settings.Printer.Length > 0)
            {
                _rememberPrinter(ticket.Settings.Printer);
            }

            card = ShowJob(tab, cancel);
            var progress = new JobProgress(_dispatcher, card);
            await Job(ticket, pages, progress, token);
            if (progress.FailedPages.Count > 0 && !token.IsCancellationRequested)
            {
                _presenter.Message(WriteStrings.Fill(WriteStrings.PrintFailedPagesFormat, FailedPagesText(progress.FailedPages)));
            }
        }
        catch (OperationCanceledException)
        {
            // A cancelled print ends quietly.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A closed tab's picture reader throws whatever it throws: that is the cancellation, not a failure to tell.
            if (!tab.IsDisposed && !token.IsCancellationRequested)
            {
                _presenter.Message(PrintErrors.Text(ex));
            }
        }
        finally
        {
            ticket?.Dispose();
            if (card is not null)
            {
                _presenter.HideJob(card);
            }

            _cancel = null;
            IsRunning = false;
            RunningChanged?.Invoke();
        }
    }

    // The job on the printer the ticket belongs to: the device context of the Windows dialog, else a CUPS queue.
    private static Task PrintOnPlatform(PrintTicket ticket, PrintPages pages, IProgress<PrintProgress> progress, CancellationToken token)
    {
        if (OperatingSystem.IsWindows())
        {
            return ticket is WindowsPrintTicket windows
                ? WindowsPagePrinter.PrintAsync(windows, pages, progress, token)
                : Task.FromException(new PrintException(ShellStrings.PrintErrorStart));
        }

        return CupsPagePrinter.PrintAsync(ticket, pages, progress, token);
    }

    private PrintJobCard ShowJob(WriteTab tab, CancellationTokenSource cancel) =>
        _presenter.ShowJob(PrintJobCard.TitleFor(tab.Title), () =>
        {
            try
            {
                cancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The run ended while the click was on its way.
            }
        });

    private async Task<PrintTicket?> AskAsync(IPrintDestinations destinations, WriteTab tab, PrintPages pages)
    {
        var app = _settings();
        var current = Math.Clamp(pages.CurrentPage, 0, pages.Pages.Count - 1);
        var defaults = new PrintSettings { Printer = app.LastPrinter, Scaling = app.PrintScaling };
        if (destinations.HasSystemDialog)
        {
            // Called here, on the UI thread: the Windows dialog needs the thread of the caller.
            return await destinations.ShowDialogAsync(new PrintRequest(pages.Pages.Count, current, tab.Title, _owner(), defaults), CancellationToken.None);
        }

        var printers = await destinations.GetPrintersAsync(CancellationToken.None);
        if (printers.Count == 0)
        {
            _presenter.Message(ShellStrings.PrintNoPrinter);
            return null;
        }

        var chosen = await _presenter.ChooseAsync(new PrintCardInput(
            pages.Pages.Count,
            current,
            tab.Title,
            printers,
            defaults,
            name => destinations.SupportsDuplexAsync(name, CancellationToken.None)));
        return chosen is null ? null : new PrintTicket(chosen);
    }

    // Takes the progress from the thread of the job: the failed pages are kept at once (the report is complete when the job returns), the card is updated on the UI thread.
    private sealed class JobProgress(Dispatcher dispatcher, PrintJobCard card) : IProgress<PrintProgress>
    {
        private IReadOnlyList<int> _failed = [];

        public IReadOnlyList<int> FailedPages => Volatile.Read(ref _failed);

        public void Report(PrintProgress value)
        {
            Volatile.Write(ref _failed, value.FailedPages);
            dispatcher.Post(() => card.Report(value));
        }
    }
}
