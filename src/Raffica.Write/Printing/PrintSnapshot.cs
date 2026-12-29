using System.Diagnostics;
using Raffica.Hosting.Recovery;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace Raffica.Write.Printing;

/// <summary>
/// Takes the pages a print or a PDF export draws (<see cref="PrintPages"/>): the whole document, the field results brought up to date first (as a save does) and a complete pages layout with the markup off.
/// </summary>
/// <remarks>
/// <b>Order.</b> The whole model first (a tab still opening by the prefix path waits for <see cref="LayoutRunner.FullModelTask"/>, so a truncated document is never printed); a running save, print or recovery copy is awaited
/// (await only, the UI thread stays free); then the fields are settled (<see cref="WriteTab.SettleFieldsAsync"/>, synchronous). <b>Fast path:</b> when the view's pages layout is not stale, is settled and shows no markup,
/// its pages are read under a UI-thread lease (a moment: nothing is laid out). <b>Otherwise</b> a print scope is opened (<see cref="EditSession.BeginPrint"/>: typing is queued and replayed when it ends, as during a save)
/// and a pool thread takes the lease, makes a layout of its own with the markup off (<see cref="LayoutRunner.CreateDetachedPrintLayout"/>), lays it out to its end, reads every page and gives the lease back; the scope ends on
/// the UI thread. A UI-thread request for the lease meanwhile (an input method's preedit, a rebuild of the pages layout) waits for the pool thread, as during the read of a save.
/// <b>Threading.</b> <see cref="TakeAsync"/> is called and continues on the UI thread.
/// </remarks>
internal static class PrintSnapshot
{
    private static int s_taken;
    private static int s_detached;

    /// <summary>How many snapshots were taken in this process (tests and the startup guard).</summary>
    internal static int Taken => Volatile.Read(ref s_taken);

    /// <summary>How many layouts of their own the snapshots made (tests: a settled view without markup is reused).</summary>
    internal static int DetachedLayouts => Volatile.Read(ref s_detached);

    /// <summary>Test seam: runs on the pool thread right after it took the lease, before the layout of its own is made.</summary>
    internal static Action<WriteTab>? AfterLeaseTaken { get; set; }

    /// <summary>Test seam: runs on the pool thread that holds the lease right before it gives it back (the thread that took it).</summary>
    internal static Action<WriteTab>? BeforeLeaseReleased { get; set; }

    /// <summary>Test seam: a page of a tab for which this answers true is read as one the layout refuses (<see cref="DocumentLayout.TryGetPage"/> false).</summary>
    internal static Func<WriteTab, int, bool>? RefusesPage { get; set; }

    /// <summary>
    /// The pages of <paramref name="tab"/> for a print or an export; null for a closed tab, a cancelled <paramref name="token"/>, a failed open or layout of the tab. A failure of the layout of its own other than a
    /// cancellation or a closed tab propagates.
    /// </summary>
    public static async Task<PrintPages?> TakeAsync(WriteTab tab, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.IsDisposed || token.IsCancellationRequested)
        {
            return null;
        }

        var runner = tab.Runner;
        await runner.FullModelTask;
        while (true)
        {
            if (!Usable(tab, token))
            {
                return null;
            }

            // A save, another print or a recovery copy reads the model on a pool thread under the lease: wait for it, so that neither the settle nor the lease of the UI thread below meets it.
            if (tab.Editor is { IsReadingModel: true } reading)
            {
                await reading.WhenNotReadingModelAsync();
                continue;
            }

            if (RecoverySnapshot.IsRunning(tab.Docx))
            {
                await RecoverySnapshot.WhenIdleAsync(tab.Docx);
                continue;
            }

            // The field results first (a refresh is not an edit). The call finishes synchronously, so nothing comes in between it and the read below.
            var settle = tab.SettleFieldsAsync(token);
            if (!settle.IsCompletedSuccessfully)
            {
                await settle;
                continue;
            }

            break;
        }

        if (!Usable(tab, token))
        {
            return null;
        }

        var pages = Reuse(tab) ?? await LayOutOwnAsync(tab, token);
        if (pages is not null)
        {
            Interlocked.Increment(ref s_taken);
        }

        return pages;
    }

    private static bool Usable(WriteTab tab, CancellationToken token) =>
        !tab.IsDisposed && !token.IsCancellationRequested && !tab.Runner.IsFaulted && tab.Runner.FullModelReady && !tab.Docx.IsPrefix;

    // The fast path: the view's pages, when they are complete, current, without markup and without an input method's preedit (it is laid out into the view's pages and is in no
    // model; Print and Export end a composition first, this is the second line of defence). UI thread, under a short lease (no layout step runs while the pages are read). Null
    // sends the snapshot to the slow path.
    private static PrintPages? Reuse(WriteTab tab)
    {
        var runner = tab.Runner;
        if (runner.PageLayoutIsStale || runner.MarkupShown || runner.PageLayout is not { IsSettled: true, Markup: false, PreeditText: null })
        {
            return null;
        }

        using var lease = runner.PauseForEdit();
        var layout = runner.PageLayout;
        if (runner.PageLayoutIsStale || layout is not { IsSettled: true, Markup: false, PreeditText: null })
        {
            return null;
        }

        return Read(tab, layout, CaretBlock(tab));
    }

    // The slow path: a print scope on the UI thread, the layout of its own on a pool thread under the lease.
    private static async Task<PrintPages?> LayOutOwnAsync(WriteTab tab, CancellationToken token)
    {
        var session = tab.EnsureEditor();
        var scope = session.BeginPrint();
        try
        {
            // The scope keeps every edit out from here on, so the caret's block is the one the pool thread lays out.
            var caretBlock = CaretBlock(tab);
            return await Task.Run(() => LayOutOwnOnPool(tab, caretBlock, token), CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ObjectDisposedException) when (tab.IsDisposed)
        {
            return null;
        }
        finally
        {
            try
            {
                // Ends the scope on the UI thread: what was typed meanwhile is replayed now. A replay that fails has faulted the session (the window shows it as any edit failure); the snapshot itself is done.
                scope.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Nothing more to do here.
            }
        }
    }

    // On one pool thread from the take of the lease to its release: the runner knows the lease by the thread that holds it, so no await may hand the work to another thread in between (a thread given back
    // to the pool while it is still named the owner would make a later lease request that runs on it throw instead of wait). The layout runs here, page by page, the token checked before each page.
    private static PrintPages? LayOutOwnOnPool(WriteTab tab, int caretBlock, CancellationToken token)
    {
        var lease = tab.Runner.PauseForEdit();
        try
        {
            AfterLeaseTaken?.Invoke(tab);
            if (tab.IsDisposed)
            {
                return null;
            }

            var layout = tab.Runner.CreateDetachedPrintLayout();
            Interlocked.Increment(ref s_detached);
            while (!layout.IsComplete)
            {
                token.ThrowIfCancellationRequested();
                if (tab.IsDisposed)
                {
                    return null;
                }

                layout.LayOutThrough(layout.LaidOutPages);
            }

            // A fresh layout has no header or footer refresh pending (only an edit of a part leaves one), so it is settled once it is complete.
            Debug.Assert(layout.IsSettled, "a fresh layout is settled when it is complete");

            return Read(tab, layout, caretBlock);
        }
        finally
        {
            try
            {
                BeforeLeaseReleased?.Invoke(tab);
            }
            finally
            {
                lease.Dispose();
            }
        }
    }

    // Every page of a settled layout, and the page of the caret's block; null when the layout refuses a page (a truncation came in between), so a document with a page missing
    // is never printed or exported: the fast path then takes the slow one, the slow path fails the snapshot.
    private static PrintPages? Read(WriteTab tab, DocumentLayout layout, int caretBlock)
    {
        var count = layout.LaidOutPages;
        var pages = new List<LaidOutPage>(count);
        for (var i = 0; i < count; i++)
        {
            if (RefusesPage?.Invoke(tab, i) == true || !layout.TryGetPage(i, out var page) || page is null)
            {
                return null;
            }

            pages.Add(page);
        }

        var current = caretBlock >= 0 ? layout.Locate(caretBlock)?.Page ?? 0 : 0;
        return new PrintPages(pages, Math.Clamp(current, 0, Math.Max(0, pages.Count - 1)), tab.Title, tab.Images.Read);
    }

    // The top-level body block of the caret, or -1 without a session or a caret in the body. UI thread, while no edit can come in.
    private static int CaretBlock(WriteTab tab) =>
        tab.Editor?.Caret is { Story.Kind: StoryKind.Body, Paragraph: { } paragraph } ? TextUnits.IndexUnder(tab.Docx.Model.Body.Blocks, paragraph) : -1;
}
