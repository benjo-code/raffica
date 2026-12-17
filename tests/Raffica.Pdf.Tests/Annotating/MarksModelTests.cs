using Avalonia.Headless.XUnit;
using Raffica.Core.Annotations;
using Raffica.Core.Pdf;
using Raffica.Core.Text;
using Raffica.Pdf.Annotating;
using Raffica.Pdf.Tests.Viewing;
using Xunit;

namespace Raffica.Pdf.Tests.Annotating;

public sealed class MarksModelTests
{
    private static readonly AnnotationColor Red = new(220, 38, 38);

    // A model without a page view reads at once; the test waits until everything that was started is read.
    private static async Task<MarksModel> LoadedAsync(ViewFixture f)
    {
        var model = new MarksModel(f.Tab);
        await SettleAsync(model);
        return model;
    }

    private static async Task SettleAsync(MarksModel model)
    {
        for (var i = 0; i < 3; i++)
        {
            ViewFixture.Pump();
            await model.Idle;
        }
    }

    private static List<MarkEntry> Entries(MarksModel model, MarkFilter filter = MarkFilter.All) =>
        model.Rows(filter).OfType<EntryRow>().Select(r => r.Entry).ToList();

    private static Task<PdfAnnotation?> AddInkAsync(ViewFixture f, int page, double x, double y, string? comment = null) =>
        f.Tab.Annotations.Editor.ApplyDrawingAsync(page, DrawingGeometry.Ink([[new DisplayPoint(x, y), new DisplayPoint(x + 20, y + 5)]], 2), Red, comment, null);

    private static Task<PdfAnnotation?> AddRectangleAsync(ViewFixture f, int page, double left, double top) =>
        f.Tab.Annotations.Editor.ApplyDrawingAsync(page, DrawingGeometry.Rectangle(new PageRect(left, top, left + 40, top + 20), 2), Red, null, null);

    [AvaloniaFact]
    public async Task PopupsAndRepliesAreNotListed()
    {
        using var f = await ViewFixture.OpenAsync("annotations-foreign.pdf", show: false);
        var model = await LoadedAsync(f);

        var entries = Entries(model);
        Assert.DoesNotContain(entries, e => e.Annotation.Subtype is "Link" or "Popup" or "Widget");
        Assert.DoesNotContain(entries, e => e.Annotation.Name == "reply-0001");

        // The highlight with a reply, the bare highlight, the ink, the free text and the sticky note on page 1, the underline and the strike-out on page 2.
        Assert.Equal(7, entries.Count);
        var note = Assert.Single(entries, e => e.Annotation.Subtype == "Text");
        Assert.Equal("Other: Text", note.KindText);
        Assert.NotNull(note.LockReason);
    }

    [AvaloniaFact]
    public async Task SortOrderIsPageTopLeftIndex()
    {
        using var f = await ViewFixture.OpenAsync("pages-marked.pdf", show: false);
        var late = await AddRectangleAsync(f, 2, 50, 50);
        var right = await AddRectangleAsync(f, 0, 200, 100);
        var left = await AddRectangleAsync(f, 0, 50, 100);
        var top = await AddRectangleAsync(f, 0, 120, 40);
        var model = await LoadedAsync(f);

        Assert.Equal(new[] { top!.Name, left!.Name, right!.Name, late!.Name }, Entries(model).Select(e => e.Annotation.Name).ToArray());
    }

    [AvaloniaFact]
    public async Task GroupsManyCommentlessStrokesAndNeverGroupsCommentedOnes()
    {
        using var f = await ViewFixture.OpenAsync("pages-marked.pdf", show: false);
        for (var i = 0; i < 5; i++)
        {
            await AddInkAsync(f, 0, 20 + (30 * i), 100);
        }

        await AddInkAsync(f, 0, 20, 200, "keep me");

        // Page 2 has four strokes without a comment and one with: not five without a comment, so no group.
        for (var i = 0; i < 4; i++)
        {
            await AddInkAsync(f, 1, 20 + (30 * i), 100);
        }

        await AddInkAsync(f, 1, 20, 200, "and me");
        var model = await LoadedAsync(f);

        var rows = model.Rows(MarkFilter.All);
        var group = Assert.Single(rows.OfType<GroupRow>());
        Assert.Equal(0, group.Page);
        Assert.Equal(5, group.Strokes.Count);
        Assert.Equal("Freehand, 5 strokes", group.Text);
        Assert.False(group.Expanded);

        // Group, the commented stroke, and the five strokes of page 2 as single entries.
        Assert.Equal(7, rows.Count);
        Assert.Equal("keep me", Assert.IsType<EntryRow>(rows[1]).Entry.Annotation.Contents);

        model.ToggleGroup(0);
        rows = model.Rows(MarkFilter.All);
        Assert.True(Assert.Single(rows.OfType<GroupRow>()).Expanded);
        Assert.Equal(12, rows.Count);
        Assert.Equal(11, rows.OfType<EntryRow>().Count());
    }

    [AvaloniaFact]
    public async Task OnlyInvalidatedPagesAreReRead()
    {
        using var f = await ViewFixture.OpenAsync("annotations-foreign.pdf", show: false);
        var model = await LoadedAsync(f);
        Assert.Equal(1, model.ReadsOf(0));
        Assert.Equal(1, model.ReadsOf(1));

        await model.RefreshAsync(new HashSet<int> { 1 });
        Assert.Equal(1, model.ReadsOf(0));
        Assert.Equal(2, model.ReadsOf(1));

        // A change reaches the model through the invalidated pages of the session, on another thread; only that page is read again.
        await AddRectangleAsync(f, 1, 30, 30);
        await f.Tab.Annotations.FlushAsync();
        await SettleAsync(model);
        Assert.Equal(1, model.ReadsOf(0));
        Assert.Equal(3, model.ReadsOf(1));
        Assert.Equal(8, Entries(model).Count);
    }

    [AvaloniaFact]
    public async Task NothingIsReadBeforeTheFirstSharpPage()
    {
        using var f = await ViewFixture.OpenAsync("annotations-foreign.pdf", show: false);
        var model = new MarksModel(f.Tab, f.View);
        await SettleAsync(model);
        await model.RefreshAsync(null);
        Assert.Equal(0, model.ReadCount);
        Assert.Empty(model.Rows(MarkFilter.All));

        f.Window.Content = f.View;
        f.Window.Show();
        await ViewFixture.WaitAsync(() => f.View.FirstSharpPageShown);
        await ViewFixture.WaitAsync(() => model.ReadCount > 0);
        await SettleAsync(model);
        Assert.Equal(2, model.ReadCount);
        Assert.Equal(7, Entries(model).Count);
    }

    [AvaloniaFact]
    public async Task FilterChangesTheSummary()
    {
        using var f = await ViewFixture.OpenAsync("annotations-foreign.pdf", show: false);
        var model = await LoadedAsync(f);

        Assert.Equal("7 marks on 2 pages", model.Summary(MarkFilter.All));
        Assert.Equal("2 marks, all on page 1", model.Summary(MarkFilter.Highlight));
        Assert.Equal("1 mark on page 2", model.Summary(MarkFilter.Underline));
        Assert.Equal("1 mark on page 2", model.Summary(MarkFilter.StrikeOut));
        Assert.Equal("2 marks, all on page 1", model.Summary(MarkFilter.Drawings));
        Assert.Equal("1 mark on page 1", model.Summary(MarkFilter.Other));
    }

    [AvaloniaFact]
    public async Task AFileWithoutMarksHasAnEmptyModel()
    {
        using var f = await ViewFixture.OpenAsync("text-basic.pdf", show: false);
        var model = await LoadedAsync(f);

        Assert.False(model.HasMarks);
        Assert.Empty(model.Rows(MarkFilter.All));
        Assert.Equal(string.Empty, model.Summary(MarkFilter.All));
    }

    [AvaloniaFact]
    public async Task SaveDuringTheFirstReadStillListsEveryMark()
    {
        using var copy = new TempCopy("annotations-foreign.pdf");
        using var f = await ViewFixture.OpenAsync(copy.Path, show: false);
        await AddRectangleAsync(f, 1, 30, 30);

        // The first read of page 1 is held until the save has replaced the document.
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = false;
        var model = new MarksModel(
            f.Tab,
            null,
            async (document, page) =>
            {
                if (!held)
                {
                    held = true;
                    reading.SetResult();
                    await release.Task;
                }

                return await document.GetAnnotationsAsync(page);
            });
        var emptyShown = false;
        model.Changed += () => emptyShown |= model.IsLoaded && !model.HasMarks;
        await ViewFixture.WaitAsync(() => reading.Task.IsCompleted);

        var before = f.Tab.Session.Document;
        var saved = await f.Tab.Annotations.Editor.SaveAsync(new PdfEngine(), copy.Path, false, null, TestContext.Current.CancellationToken);
        Assert.NotNull(saved);
        Assert.NotSame(before, f.Tab.Session.Document);
        release.SetResult();
        await SettleAsync(model);
        await SettleAsync(model);

        Assert.True(model.IsLoaded);
        Assert.False(emptyShown);
        Assert.Equal(8, Entries(model).Count);
        Assert.Equal("8 marks on 2 pages", model.Summary(MarkFilter.All));
    }

    // The number of before stays only until the new document was read, also when that ends with a page that cannot be read: then nobody knows the number.
    [AvaloniaTheory]
    [InlineData(false, 8)]
    [InlineData(true, null)]
    public async Task TheKnownCountStaysWhileASavedDocumentIsReadAgain(bool fails, int? after)
    {
        using var copy = new TempCopy("annotations-foreign.pdf");
        using var f = await ViewFixture.OpenAsync(copy.Path, show: false);
        await AddRectangleAsync(f, 1, 30, 30);
        var first = f.Tab.Session.Document;
        var known = new List<int?>();
        MarksModel? model = null;
        model = new MarksModel(
            f.Tab,
            null,
            async (document, page) =>
            {
                known.Add(model?.KnownCount(MarkFilter.All));
                return fails && page == 1 && !ReferenceEquals(document, first) ? throw new InvalidOperationException("never") : await document.GetAnnotationsAsync(page);
            });
        await SettleAsync(model);
        Assert.All(known, count => Assert.Null(count));
        Assert.Equal(8, model.KnownCount(MarkFilter.All));
        known.Clear();

        Assert.NotNull(await f.Tab.Annotations.Editor.SaveAsync(new PdfEngine(), copy.Path, false, null, TestContext.Current.CancellationToken));
        await ViewFixture.WaitAsync(() => known.Count >= 2);
        await SettleAsync(model);
        Assert.All(known, count => Assert.Equal(8, count));
        Assert.Equal(!fails, model.IsLoaded);
        Assert.Equal(after, model.KnownCount(MarkFilter.All));
    }

    [AvaloniaFact]
    public async Task FailedPageReadIsRetriedAndNotReportedAsNoMarks()
    {
        using var f = await ViewFixture.OpenAsync("annotations-foreign.pdf", show: false);
        var failures = 0;
        var model = new MarksModel(
            f.Tab,
            null,
            (document, page) =>
            {
                if (page == 1 && failures++ == 0)
                {
                    throw new InvalidOperationException("the page cannot be read now");
                }

                return document.GetAnnotationsAsync(page);
            });
        await SettleAsync(model);

        Assert.Equal(2, failures);
        Assert.Equal(2, model.ReadsOf(1));
        Assert.True(model.IsLoaded);
        Assert.Equal(7, Entries(model).Count);
    }

    [AvaloniaFact]
    public async Task APageThatNeverReadsIsNeverReportedAsEmptyAndTheRetriesAreBounded()
    {
        using var f = await ViewFixture.OpenAsync("annotations-foreign.pdf", show: false);
        var model = new MarksModel(f.Tab, null, (_, _) => throw new InvalidOperationException("never"));
        await SettleAsync(model);

        Assert.False(model.IsLoaded);
        Assert.Equal(4, model.ReadCount);

        // Another request for the pages asks again, once.
        await model.RefreshAsync(new HashSet<int> { 0 });
        await SettleAsync(model);
        Assert.False(model.IsLoaded);
        Assert.Equal(7, model.ReadCount);
    }
}
