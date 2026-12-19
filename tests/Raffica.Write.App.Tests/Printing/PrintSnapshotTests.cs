using System.Reflection;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Layout;
using Raffica.Write.Model;
using Raffica.Write.Printing;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Documents;
using Raffica.WriteApp.Tests.Editing;
using Xunit;
using DocumentLayout = Raffica.Write.Layout.DocumentLayout;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>The print snapshot (milestone 4.7, task 5): fields settled, the whole document, markup off, and the pages kept while typing is queued.</summary>
public sealed class PrintSnapshotTests
{
    private static readonly TimeSpan Gate = TimeSpan.FromSeconds(30);

    private static string Revisions => RepoPaths.Corpus("generated-revisions");

    // A fresh pages layout of the tab's model with markup off, laid out to its end.
    private static async Task<DocumentLayout> FreshAsync(WriteTab tab)
    {
        var layout = DocumentLayout.Create(tab.Docx.Model, tab.Fonts, new LayoutOptions(LayoutMode.Pages, LayoutRunner.FlowTextWidth, tab.Images.Read, Markup: false));
        await layout.LayOutRestAsync(null, CancellationToken.None);
        return layout;
    }

    private static List<string> TextsOf(DocumentLayout layout) => [.. Enumerable.Range(0, layout.LaidOutPages).Select(i => layout.Page(i).Text)];

    private static string ModelText(WriteTab tab) =>
        string.Concat(tab.Docx.Model.Body.Blocks.OfType<Paragraph>().Select(p => ParagraphProjection.Build(p, ProjectionHost.Plain).Text));

    [AvaloniaFact]
    public async Task TheSnapshotEqualsAFreshLayoutWithMarkupOff()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window, "revisions.docx", Revisions);
        Assert.True(tab.Runner.MarkupShown, "the view shows the tracked changes as markup");
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsSettled);
        Assert.True(tab.Runner.PageLayout.Markup);
        var detached = PrintSnapshot.DetachedLayouts;
        var taken = PrintSnapshot.Taken;

        var pages = await SaveHarness.AwaitAsync(PrintSnapshot.TakeAsync(tab, CancellationToken.None));

        Assert.NotNull(pages);
        Assert.True(PrintSnapshot.DetachedLayouts > detached, "a view with markup is not printed: a layout of its own is made");
        Assert.True(PrintSnapshot.Taken > taken);
        var fresh = await FreshAsync(tab);
        Assert.Equal(fresh.LaidOutPages, pages.Pages.Count);
        Assert.Equal(TextsOf(fresh), pages.Pages.Select(p => p.Text).ToList());
        Assert.Equal("revisions.docx", pages.DocumentName);
        Assert.Equal(0, pages.CurrentPage);
        Assert.NotNull(pages.ImageBytes);

        // The view keeps its markup, and the scope is over.
        Assert.True(tab.Runner.PageLayout.Markup);
        Assert.False(tab.Editor!.IsReadingModel);
        Assert.False(tab.Runner.IsLeased);
        Assert.True(tab.Editor.CanEdit);
    }

    [AvaloniaFact]
    public async Task ASettledViewLayoutWithoutMarkupIsReused()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = fixture.Copy(WindowFixture.Thesis, "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;

        // The thesis' own table of contents is stale: a refresh would edit the model and leave the view's layout unsettled.
        tab.RefreshesFields = false;
        WindowFixture.Pump();
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsSettled);
        var detached = PrintSnapshot.DetachedLayouts;

        var pages = await SaveHarness.AwaitAsync(PrintSnapshot.TakeAsync(tab, CancellationToken.None));

        Assert.NotNull(pages);
        Assert.Equal(detached, PrintSnapshot.DetachedLayouts);
        var view = tab.Runner.PageLayout;
        Assert.Equal(view.LaidOutPages, pages.Pages.Count);
        for (var i = 0; i < pages.Pages.Count; i++)
        {
            Assert.Same(view.Page(i), pages.Pages[i]);
        }

        Assert.False(tab.Runner.IsLeased);
    }

    /// <summary>A composition the way a platform starts one: the caret at the start of the first body paragraph, the view focused, its input method client asked for, then the preedit set.</summary>
    internal static void Compose(WriteWindow window, WriteTab tab, string text)
    {
        var view = window.ViewOf(tab)!;
        var session = tab.EnsureEditor();
        _ = session.Selection;
        var paragraph = tab.Docx.Model.Body.Blocks.OfType<Paragraph>().First();
        var at = new TextPosition(StoryRef.Body, paragraph, 0);
        session.SetSelection(new TextRange(at, at));
        view.Focus();
        WindowFixture.Pump();
        var args = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        view.RaiseEvent(args);
        var client = args.Client ?? throw new InvalidOperationException("the view gave no client");
        client.SetPreeditText(text);
        WindowFixture.Pump();
    }

    /// <summary>Whether any page holds <paramref name="text"/>, in its text or in the text of one of its glyph runs.</summary>
    internal static bool AnyPageHolds(IEnumerable<LaidOutPage> pages, string text) =>
        pages.Any(page => page.Text.Contains(text, StringComparison.Ordinal)
            || page.Items.OfType<GlyphRunItem>().Any(run => run.Text.Span.IndexOf(text.AsSpan(), StringComparison.Ordinal) >= 0));

    [AvaloniaFact]
    public async Task APreeditOfTheViewIsNeverInTheSnapshot()
    {
        const string Preedit = "Qzxjvw";
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = fixture.Copy(WindowFixture.Thesis, "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.RefreshesFields = false;
        WindowFixture.Pump();
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsSettled);

        // The input method's preedit is laid out into the view's pages layout, which is otherwise one the snapshot reuses.
        Compose(window, tab, Preedit);
        Assert.True(window.ViewOf(tab)!.IsComposing);
        var view = tab.Runner.PageLayout;
        Assert.Equal(Preedit, view.PreeditText);
        Assert.True(AnyPageHolds(Enumerable.Range(0, view.LaidOutPages).Select(view.Page), Preedit), "the view shows the preedit");
        var detached = PrintSnapshot.DetachedLayouts;

        var pages = await SaveHarness.AwaitAsync(PrintSnapshot.TakeAsync(tab, CancellationToken.None), 120_000);

        Assert.NotNull(pages);
        Assert.True(PrintSnapshot.DetachedLayouts > detached, "a layout that shows a preedit is not reused: a layout of its own is made");
        Assert.False(AnyPageHolds(pages.Pages, Preedit), "no printed page holds the uncommitted preedit");
        Assert.False(tab.Runner.IsLeased);
    }

    [AvaloniaFact]
    public async Task APageTheLayoutRefusesFailsTheWholeSnapshot()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window, "revisions.docx", Revisions);
        await WindowFixture.WaitAsync(() => tab.Runner.PageLayout.IsSettled);
        var taken = PrintSnapshot.Taken;
        PrintSnapshot.RefusesPage = (t, page) => ReferenceEquals(t, tab) && page == 0;
        try
        {
            // A truncated document is never printed: no snapshot with a page left out.
            var pages = await SaveHarness.AwaitAsync(PrintSnapshot.TakeAsync(tab, CancellationToken.None));

            Assert.Null(pages);
            Assert.Equal(taken, PrintSnapshot.Taken);
            Assert.False(tab.Runner.IsLeased);
            Assert.False(tab.Editor!.IsReadingModel);
        }
        finally
        {
            PrintSnapshot.RefusesPage = null;
        }
    }

    [AvaloniaFact]
    public async Task TypingDuringTheSnapshotIsQueuedAndReplayed()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window, "revisions.docx", Revisions);
        tab.Runner.LeaseWaitTimeout = Gate;
        var session = tab.Editor!;
        var view = window.ViewOf(tab)!;
        await WindowFixture.WaitAsync(() => view.IsLoaded);
        using var reached = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var leaseThread = 0;
        PrintSnapshot.AfterLeaseTaken = t =>
        {
            if (ReferenceEquals(t, tab))
            {
                leaseThread = Environment.CurrentManagedThreadId;
                reached.Set();
                release.Wait(Gate);
            }
        };
        try
        {
            var task = PrintSnapshot.TakeAsync(tab, CancellationToken.None);
            await WindowFixture.WaitAsync(() => reached.IsSet);
            Assert.NotEqual(Environment.CurrentManagedThreadId, leaseThread);
            Assert.True(tab.Runner.IsLeased, "the pool thread holds the lease while it lays out");
            Assert.Equal(EditBlockedReason.Printing, session.BlockedReason);
            Assert.True(session.IsReadingModel);
            Assert.False(session.IsSaving);
            Assert.False(session.CanEdit);

            // Keys typed now go into the queue in order; the UI thread is never blocked by the pool thread's lease.
            view.Focus();
            foreach (var key in "Pr1nt")
            {
                window.KeyTextInput(key.ToString());
                WindowFixture.Pump();
            }

            Assert.True(session.PendingCount > 0, "the typed keys are queued");
            Assert.DoesNotContain("Pr1nt", ModelText(tab), StringComparison.Ordinal);
            release.Set();
            var pages = await SaveHarness.AwaitAsync(task);

            Assert.NotNull(pages);
            Assert.All(pages.Pages, p => Assert.DoesNotContain("Pr1nt", p.Text, StringComparison.Ordinal));
            Assert.Equal(0, session.PendingCount);
            Assert.True(session.CanEdit);
            Assert.False(session.IsReadingModel);
            Assert.Contains("Pr1nt", ModelText(tab), StringComparison.Ordinal);
            Assert.True(tab.IsDirty);
            Assert.False(tab.Runner.IsLeased);
        }
        finally
        {
            release.Set();
            PrintSnapshot.AfterLeaseTaken = null;
        }
    }

    // The lease stays on the pool thread that took it until it is given back (the snapshot lays out on that thread and awaits nothing in between): lease requests of other pool threads (a save's read of the model, a recovery copy) queued while the snapshot lays out wait and then
    // get it, and none of them runs on a thread the runner still names as the owner (it would throw "this thread holds the edit lease already" instead of waiting).
    [AvaloniaFact]
    public async Task LeaseRequestsOfOtherPoolThreadsDuringTheSnapshotWaitAndSucceed()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window, "revisions.docx", Revisions);
        tab.Runner.LeaseWaitTimeout = Gate;
        var requests = new List<Task>();
        var leaseThread = 0;
        var releaseThread = 0;
        PrintSnapshot.BeforeLeaseReleased = t =>
        {
            if (ReferenceEquals(t, tab))
            {
                releaseThread = Environment.CurrentManagedThreadId;
            }
        };
        PrintSnapshot.AfterLeaseTaken = t =>
        {
            if (ReferenceEquals(t, tab))
            {
                leaseThread = Environment.CurrentManagedThreadId;
                for (var i = 0; i < 32; i++)
                {
                    requests.Add(Task.Run(() =>
                    {
                        using var lease = tab.Runner.PauseForEdit();
                    }));
                }
            }
        };
        try
        {
            var pages = await SaveHarness.AwaitAsync(PrintSnapshot.TakeAsync(tab, CancellationToken.None));
            Assert.NotNull(pages);
            await SaveHarness.AwaitAsync(Task.WhenAll(requests));
        }
        finally
        {
            PrintSnapshot.AfterLeaseTaken = null;
            PrintSnapshot.BeforeLeaseReleased = null;
        }

        Assert.Equal(32, requests.Count);
        Assert.All(requests, r => Assert.True(r.IsCompletedSuccessfully));
        Assert.NotEqual(0, leaseThread);
        Assert.Equal(leaseThread, releaseThread);

        // The work under the lease is synchronous: an await there could give the owning thread back to the pool (with the work-stealing queue it usually runs the awaited layout itself, so the thread check above
        // alone does not see the risk).
        var underLease = typeof(PrintSnapshot).GetMethod("LayOutOwnOnPool", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(underLease);
        Assert.Equal(typeof(PrintPages), underLease.ReturnType);
        Assert.False(tab.Runner.IsLeased);
        Assert.True(tab.Editor!.CanEdit);
    }

    [AvaloniaFact]
    public async Task APrefixTabWaitsForTheWholeDocument()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        using var gate = new ManualResetEventSlim();

        // The gate is closed when the first sharp page is drawn, before the window's own handler starts the runner (and with it the full open on a pool thread); a gate set after a pump of the
        // dispatcher can come after the full open has begun.
        var startedBeforeTheGate = true;
        window.FirstSharpPageDrawn += shown =>
        {
            startedBeforeTheGate = !shown.Runner.PageTask.IsCompleted;
            shown.Runner.BeforeFullOpen = () => gate.Wait(Gate);
        };
        var path = fixture.Copy(WindowFixture.Thesis, "thesis.docx");
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;
        tab.RefreshesFields = false;
        await WindowFixture.WaitAsync(() => tab.Runner.BeforeFullOpen is not null);
        Assert.False(startedBeforeTheGate, "the full open had not begun when the gate was closed");
        tab.Runner.Start();
        Task<PrintPages?> task;
        try
        {
            Assert.True(tab.Docx.IsPrefix, "the thesis opens by the prefix path");
            task = PrintSnapshot.TakeAsync(tab, CancellationToken.None);
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(20);
                WindowFixture.Pump();
            }

            Assert.False(task.IsCompleted, "the snapshot waits for the whole document");
        }
        finally
        {
            gate.Set();
        }

        var pages = await SaveHarness.AwaitAsync(task);

        Assert.NotNull(pages);
        Assert.False(tab.Docx.IsPrefix);
        var fresh = await FreshAsync(tab);
        Assert.True(fresh.LaidOutPages > 300);
        Assert.Equal(fresh.LaidOutPages, pages.Pages.Count);
    }

    [AvaloniaFact]
    public async Task FieldsAreSettledBeforeTheSnapshot()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var path = fixture.Write("fields.docx", FieldTestDocument.TocBytes());
        var tab = Assert.IsType<Opened>(await window.Flow.OpenAsync(path)).Tab;

        // A clock that never fires: only the snapshot's settle refreshes the results.
        tab.FieldClock = new ManualFieldClock();
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => window.ViewOf(tab) is not null);
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady);
        Assert.Contains("see page 77", ModelText(tab), StringComparison.Ordinal);

        var pages = await SaveHarness.AwaitAsync(PrintSnapshot.TakeAsync(tab, CancellationToken.None));

        Assert.NotNull(pages);
        var text = string.Concat(pages.Pages.Select(p => p.Text));
        Assert.Contains("see page 1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("77", text, StringComparison.Ordinal);
        Assert.False(tab.IsDirty, "a refresh is not an edit");
    }

    [Fact]
    public void EveryCommandHasAReasonWhilePrinting()
    {
        var ids = typeof(WriteCommandIds).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        var saving = new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(EditBlockedReason.Saving, true, true, true), () => new SaveCommandState(true, false, true, false, false, true));
        var printing = new WriteCommandRules(() => true, () => 1.0, () => true, () => new EditCommandState(EditBlockedReason.Printing, true, true, true), () => new SaveCommandState(true, false, false, false, false, true, Printing: true));
        var checkedIds = 0;
        foreach (var id in ids)
        {
            Assert.True(saving.Allows(id) == printing.Allows(id), id);
            if (saving.Allows(id))
            {
                continue;
            }

            checkedIds++;
            var reason = printing.ReasonFor(id);
            Assert.False(string.IsNullOrWhiteSpace(reason), id);
            if (saving.ReasonFor(id) == WriteStrings.ReasonEditSaving)
            {
                Assert.Equal(WriteStrings.ReasonEditPrinting, reason);
            }
        }

        Assert.True(checkedIds > 50, checkedIds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(SaveRefusal.Printing, new SaveCommandState(true, false, false, false, false, true, Printing: true).Refusal(saveAs: false));
        Assert.Equal(WriteStrings.ReasonEditPrinting, printing.ReasonFor(WriteCommandIds.Save));
        Assert.Equal(WriteStrings.ReasonEditPrinting, printing.ReasonFor(WriteCommandIds.SaveAs));
        Assert.False(string.IsNullOrWhiteSpace(WriteStrings.ReasonEditPrinting));
    }
}
