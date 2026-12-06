using Avalonia.Threading;
using Raffica.Core.Printing;
using Raffica.Core.Saving;
using Raffica.Hosting.Printing;
using Raffica.Write.Documents;
using Raffica.Write.Layout;

namespace Raffica.Write.Printing;

/// <summary>What an export ended with (for the tests; everything the user needs was shown).</summary>
internal abstract record ExportOutcome;

/// <summary>The PDF was written to <paramref name="Path"/>.</summary>
internal sealed record ExportDone(string Path) : ExportOutcome;

/// <summary>Nothing was written: the user cancelled the picker or the job, the tab was closed, or the export could not start (another job of the window runs, the tab is closed).</summary>
internal sealed record ExportCancelled : ExportOutcome
{
    public static ExportCancelled Instance { get; } = new();
}

/// <summary>The export failed; the card was shown. An existing file at the target was not replaced.</summary>
internal sealed record ExportFailed(ExportProblem Problem) : ExportOutcome;

/// <summary>Why an export failed, as the user is told (<see cref="ExportErrorCard"/>); never an exception message.</summary>
internal enum ExportProblem
{
    /// <summary>The target or its folder cannot be written: read-only, no permission.</summary>
    TargetNotWritable,

    /// <summary>The disk or the quota is full.</summary>
    DiskFull,

    /// <summary>Anything else: the document could not be laid out, a write failed for another reason.</summary>
    Unknown,

    /// <summary>The target is a document that is open in a tab of the window (the same path, or another name of the same file): a PDF never replaces it.</summary>
    TargetIsOpenDocument,

    /// <summary>The target's name does not end in <c>.pdf</c>: a PDF never replaces a file of another kind.</summary>
    NotAPdf,
}

/// <summary>What the export flow needs of the window.</summary>
internal interface IExportInteraction
{
    /// <summary>Asks for the file to write (the system save picker, a test's seam); null when the user cancelled.</summary>
    Task<string?> PickTargetAsync(WriteTab tab);

    /// <summary>Shows the card of the running job for the tab (with its Cancel).</summary>
    PrintJobCard ShowJob(WriteTab tab, string title, Action cancel);

    /// <summary>Takes the card away again.</summary>
    void HideJob(WriteTab tab, PrintJobCard card);

    /// <summary>Tells the user that the export failed (a card in the queue; the caller does not wait for it).</summary>
    void ShowError(WriteTab tab, string fileName, ExportProblem problem);

    /// <summary>A one-line note in the status bar.</summary>
    void Note(string text);

    /// <summary>The commands read their states again (a job started or ended).</summary>
    void CommandsChanged();

    /// <summary>The author written into the PDF (the name of the Write settings; empty when none was given, never the system user name).</summary>
    string Author { get; }

    /// <summary>The paths of the documents open in the tabs of the window (untitled tabs have none). UI thread.</summary>
    IReadOnlyList<string> OpenDocumentPaths();
}

/// <summary>
/// Export as PDF: asks for the target, takes the print snapshot (<see cref="PrintSnapshot.TakeAsync"/>: the whole document, the fields settled, the markup off), writes the PDF on a pool thread into a
/// temporary file next to the target (<see cref="AtomicFile.NewTemporaryPath"/>) and moves it into place (<see cref="AtomicFile.MoveIntoPlace"/>, links resolved); a read-only target is refused before
/// anything is written, so are a name that does not end in <c>.pdf</c> and the document of any open tab of the window (<see cref="IsOpenDocument"/>), and an existing target stays as it was on every failure and every cancellation. The job shows as a <see cref="PrintJobCard"/> with Cancel; closing the tab cancels it too (the tab's
/// token is linked in), and the temporary file is deleted. One job at a time per window.
/// </summary>
/// <remarks><b>Threading.</b> <see cref="RunAsync"/> is called and continues on the UI thread; the write runs on one pool thread, its progress is posted to the dispatcher the window gives at construction (captured on the UI thread, never read on the pool).</remarks>
internal sealed class PdfExportFlow(IExportInteraction ui, Dispatcher dispatcher)
{
    private bool _running;

    /// <summary>Test seam: runs on the pool thread right after the temporary file was created, before anything is written into it.</summary>
    internal static Action<WriteTab, string>? AfterTemporaryCreated { get; set; }

    /// <summary>Whether an export runs (from the picker to the end of the write). UI thread.</summary>
    public bool IsRunning => _running;

    /// <summary>Exports <paramref name="tab"/> as a PDF; see the class. Never throws for a failed export (it is told and returned).</summary>
    public async Task<ExportOutcome> RunAsync(WriteTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_running || tab.IsDisposed)
        {
            return ExportCancelled.Instance;
        }

        _running = true;
        PrintJobCard? card = null;
        CancellationTokenSource? cancel = null;
        var finished = false;
        var token = CancellationToken.None;
        var fileName = string.Empty;
        try
        {
            ui.CommandsChanged();
            var picked = await ui.PickTargetAsync(tab);
            if (picked is null || tab.IsDisposed)
            {
                return ExportCancelled.Instance;
            }

            var target = Path.GetFullPath(picked);
            fileName = Path.GetFileName(target);
            if (!IsPdfName(target))
            {
                return Fail(tab, fileName, ExportProblem.NotAPdf);
            }

            cancel = CancellationTokenSource.CreateLinkedTokenSource(tab.Token);
            token = cancel.Token;
            var source = cancel;
            card = ui.ShowJob(tab, WriteStrings.Fill(WriteStrings.ExportJobTitleFormat, tab.Title), () =>
            {
                if (!finished)
                {
                    source.Cancel();
                }
            });

            var pages = await PrintSnapshot.TakeAsync(tab, token);
            if (pages is null)
            {
                return token.IsCancellationRequested || tab.IsDisposed ? ExportCancelled.Instance : Fail(tab, fileName, ExportProblem.Unknown);
            }

            if (pages.Pages.Count == 0)
            {
                // A real document always has a page; a PDF without one is never written over a file.
                return Fail(tab, fileName, ExportProblem.Unknown);
            }

            var info = new PdfExportInfo(Path.GetFileNameWithoutExtension(pages.DocumentName), ui.Author);
            var progress = new DispatcherProgress(dispatcher, card, pages.Pages.Count);

            // Right before the write: the target is no document of an open tab (the tabs are read now, on the UI thread; the file system is asked on the pool).
            var open = ui.OpenDocumentPaths();
            if (await Task.Run(() => IsOpenDocument(target, open, FileIdentity.AreSameFile, NullMeansSame), CancellationToken.None))
            {
                return Fail(tab, fileName, ExportProblem.TargetIsOpenDocument);
            }

            token.ThrowIfCancellationRequested();
            await Task.Run(() => Write(tab, target, pages, info, progress, token), CancellationToken.None);
            ui.Note(WriteStrings.Fill(WriteStrings.ExportDoneNoteFormat, fileName));
            return new ExportDone(target);
        }
        catch (OperationCanceledException)
        {
            return ExportCancelled.Instance;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A closed tab's picture reader throws whatever it throws: that is the cancellation, not a failure to tell.
            return tab.IsDisposed || token.IsCancellationRequested ? ExportCancelled.Instance : Fail(tab, fileName, ProblemOf(ex));
        }
        finally
        {
            finished = true;
            if (card is not null)
            {
                ui.HideJob(tab, card);
            }

            cancel?.Dispose();
            _running = false;
            ui.CommandsChanged();
        }
    }

    /// <summary>The problem the user is told for a failure: no access or a read-only target, a full disk, anything else.</summary>
    internal static ExportProblem ProblemOf(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        SaveFailureReason? reason = error switch
        {
            SaveFailureException failure => failure.Reason,
            IOException or UnauthorizedAccessException => AtomicFile.FailureOf(error, string.Empty).Reason,
            _ => null,
        };

        return reason switch
        {
            SaveFailureReason.NotWritable => ExportProblem.TargetNotWritable,
            SaveFailureReason.DiskFull => ExportProblem.DiskFull,
            _ => ExportProblem.Unknown,
        };
    }

    /// <summary>Whether a target's name ends in <c>.pdf</c> (any case).</summary>
    internal static bool IsPdfName(string target) => string.Equals(Path.GetExtension(target), ".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="target"/> is one of the <paramref name="open"/> documents: the spelling first (<see cref="PathRules.AreEqual(string?, string?)"/> of the full paths), then the file system
    /// (<paramref name="sameFile"/>, <see cref="FileIdentity.AreSameFile"/> in the app) for links, hard links and short names. A null answer ("cannot tell") counts as the same file when
    /// <paramref name="nullMeansSame"/> (Windows, Linux and macOS, where it is a real failure: a refused export costs a click, a replaced document costs data), as the PDF app's <c>OpenTargetGuard</c> does.
    /// Asks the file system, so it runs on a pool thread.
    /// </summary>
    internal static bool IsOpenDocument(string target, IReadOnlyList<string> open, Func<string, string, bool?> sameFile, bool nullMeansSame)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(sameFile);
        var full = Path.GetFullPath(target);
        if (open.Any(path => PathRules.AreEqual(full, Path.GetFullPath(path))))
        {
            return true;
        }

        return open.Any(path => sameFile(full, path) ?? nullMeansSame);
    }

    // FileIdentity answers null for every pair on a system without an identity call: there only the spelling decides.
    private static bool NullMeansSame => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    private ExportFailed Fail(WriteTab tab, string fileName, ExportProblem problem)
    {
        ui.ShowError(tab, fileName, problem);
        return new ExportFailed(problem);
    }

    // On one pool thread: the temporary file next to the target, the PDF into it, flushed to disk, then the move into place. The temporary file never outlives the call.
    private static void Write(WriteTab tab, string target, PrintPages pages, PdfExportInfo info, IProgress<int> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resolved = AtomicFile.ResolveLink(target);

        // A read-only target is refused here, before anything is written; what an existing target passes on (permissions, Hidden, access rules) is given to the new file.
        var metadata = AtomicFile.TargetMetadata.Read(resolved);
        var temporary = AtomicFile.NewTemporaryPath(target);
        try
        {
            using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None }))
            {
                AfterTemporaryCreated?.Invoke(tab, temporary);
                PdfExport.Write(stream, pages.Pages, pages.ImageBytes, info, progress, token);
                stream.Flush(flushToDisk: true);
            }

            metadata.ApplyTo(temporary);
            token.ThrowIfCancellationRequested();
            AtomicFile.MoveIntoPlace(temporary, resolved, replaceExisting: true);
            metadata.AfterReplace(resolved);
        }
        finally
        {
            DeleteQuietly(temporary);
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A temporary file a scanner holds for a moment: nothing more can be done here.
        }
    }

    // The pages written, shown on the job card: posted from the pool thread to the dispatcher of the window.
    private sealed class DispatcherProgress(Dispatcher dispatcher, PrintJobCard card, int total) : IProgress<int>
    {
        public void Report(int value) => dispatcher.Post(() => card.Report(new PrintProgress(value, total, [])));
    }
}
