using System.Diagnostics;
using System.Xml.Linq;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Editing;
using Raffica.Write.Tests.Support;
using Xunit;
using static Raffica.Write.Tests.Support.TocDocument;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// What a hostile file can make the editing code cost: tens of thousands of unclosed bookmarks, thousands of comment threads over a long story, unclosed fields, a slow comments loader. The bounds are wide on purpose (many times what the
/// linear code takes on a slow machine); a scan that looks forward from every marker or walks the story for every thread needs many seconds here. The class asserts time, so it runs alone (<see cref="WallClockGroup"/>).
/// </summary>
[Collection(WallClockGroup.Name)]
public sealed class HostileEditingCostTests
{
    private static WordDocument DocumentOf(IEnumerable<Block> blocks)
    {
        var story = new Story(new OoxmlRoot(XName.Get("document", XmlSnippets.W), []));
        foreach (var block in blocks)
        {
            story.Blocks.Add(block);
        }

        return new WordDocument(story);
    }

    private static Paragraph WithStarts(int firstId, int count, bool close)
    {
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(Text("ab"));
        for (var i = 0; i < count; i++)
        {
            paragraph.Inlines.Add(new BookmarkStart(firstId + i, "b" + (firstId + i).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            paragraph.Inlines.Add(Text("c"));
            if (close)
            {
                paragraph.Inlines.Add(new BookmarkEnd(firstId + i));
            }
        }

        return paragraph;
    }

    [Fact]
    public void FiftyThousandUnclosedBookmarkStartsScanLinearly()
    {
        const int perParagraph = 12_500;
        var document = DocumentOf(Enumerable.Range(0, 4).Select(i => (Block)WithStarts(i * perParagraph, perParagraph, close: false)));
        var editor = new TextEditor(document, (_, _) => ProjectionHost.Plain);

        var watch = Stopwatch.StartNew();
        var found = BookmarkOperations.Scan(document, (_, _) => ProjectionHost.Plain);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Scan took {watch.Elapsed}");
        Assert.Equal(4 * perParagraph, found.Count);
        Assert.All(found, f => Assert.Null(f.End));

        watch.Restart();
        var first = (Paragraph)document.Body.Blocks[0];
        var last = (Paragraph)document.Body.Blocks[3];
        var result = editor.Delete(new TextRange(new TextPosition(StoryRef.Body, first, 1), new TextPosition(StoryRef.Body, last, 3)));
        Assert.NotEmpty(result.Changes);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Delete took {watch.Elapsed}");
    }

    [Fact]
    public void ManyClosedNestedBookmarksOfOneIdMatchAsBefore()
    {
        // The end of a start is the first end of its id after it that no earlier start took: the first start takes the first end.
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(new BookmarkStart(1, "outer"));
        paragraph.Inlines.Add(Text("a"));
        paragraph.Inlines.Add(new BookmarkStart(1, "inner"));
        paragraph.Inlines.Add(Text("b"));
        paragraph.Inlines.Add(new BookmarkEnd(1));
        paragraph.Inlines.Add(Text("c"));
        paragraph.Inlines.Add(new BookmarkEnd(1));
        paragraph.Inlines.Add(new BookmarkEnd(1));
        paragraph.Inlines.Add(new BookmarkStart(1, "late"));
        var document = DocumentOf([paragraph]);

        var found = BookmarkOperations.Scan(document, (_, _) => ProjectionHost.Plain);
        Assert.Equal(["outer", "inner", "late"], found.Select(f => f.Name));
        Assert.Equal([0, 1, 3], found.Select(f => f.StartOffset));
        Assert.NotNull(found[0].End);
        Assert.NotNull(found[1].End);
        Assert.Null(found[2].End);
        Assert.Equal([2, 3], [found[0].EndOffset, found[1].EndOffset]);
        Assert.NotSame(found[0].End, found[1].End);
    }

    [Fact]
    public void AParagraphsBetweenWalkVisitsTheStoryOncePerCall()
    {
        const int paragraphs = 100_000;
        const int threads = 2000;
        var blocks = new List<Block>(paragraphs);
        for (var i = 0; i < paragraphs; i++)
        {
            blocks.Add(Plain("p"));
        }

        var document = DocumentOf(blocks);

        // The old form (one call per thread) stays correct.
        var one = CommentAnchors.ParagraphsBetween(document, new TextPosition(StoryRef.Body, (Paragraph)blocks[10], 0), new TextPosition(StoryRef.Body, (Paragraph)blocks[12], 0), 100);
        Assert.Equal([blocks[10], blocks[11], blocks[12]], one);

        var watch = Stopwatch.StartNew();
        var index = CommentAnchors.IndexParagraphs(document, StoryRef.Body);
        Assert.NotNull(index);
        var total = 0;
        for (var t = 0; t < threads; t++)
        {
            var start = paragraphs - 1 - ((t * 37) % (paragraphs - 5)) - 4;
            var found = CommentAnchors.ParagraphsBetween(index, new TextPosition(StoryRef.Body, (Paragraph)blocks[start], 0), new TextPosition(StoryRef.Body, (Paragraph)blocks[start + 3], 0), 100);
            Assert.Equal(4, found.Count);
            Assert.Same(blocks[start], found[0]);
            total += found.Count;
        }

        Assert.Equal(4 * threads, total);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Fact]
    public void AParagraphsBetweenIndexAnswersLikeTheWalkForEveryEdge()
    {
        var a = Plain("a");
        var b = Plain("b");
        var c = Plain("c");
        var stranger = Plain("x");
        var document = DocumentOf([a, b, c]);
        var index = CommentAnchors.IndexParagraphs(document, StoryRef.Body)!;
        TextPosition At(Paragraph p) => new(StoryRef.Body, p, 0);

        foreach (var (start, end, limit) in new[] { (a, c, 10), (a, c, 2), (b, b, 5), (c, a, 5), (a, stranger, 5), (stranger, c, 5), (b, c, 0) })
        {
            Assert.Equal(CommentAnchors.ParagraphsBetween(document, At(start), At(end), limit), CommentAnchors.ParagraphsBetween(index, At(start), At(end), limit));
        }
    }

    [Fact]
    public void AFieldRestartFloodIsBounded()
    {
        const int orphans = 50_000;
        var blocks = new List<Block>(orphans + 3);
        for (var i = 0; i < orphans; i++)
        {
            var paragraph = new Paragraph();
            paragraph.Inlines.Add(Mark(FieldCharKind.Begin));
            paragraph.Inlines.Add(Code(" TOC \\o \"1-3\" "));
            paragraph.Inlines.Add(Text("never closed"));
            blocks.Add(paragraph);
        }

        var watch = Stopwatch.StartNew();
        var found = FieldRanges.In(blocks);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        Assert.Null(found);
    }

    [Fact]
    public void AFieldAfterAFewOrphansIsStillFound()
    {
        var blocks = new List<Block>();
        for (var i = 0; i < 5; i++)
        {
            var orphan = new Paragraph();
            orphan.Inlines.Add(Mark(FieldCharKind.Begin));
            orphan.Inlines.Add(Code(" SEQ Figure "));
            blocks.Add(orphan);
        }

        var first = new Paragraph();
        first.Inlines.Add(Mark(FieldCharKind.Begin));
        first.Inlines.Add(Code(" TOC "));
        first.Inlines.Add(Mark(FieldCharKind.Separate));
        var last = new Paragraph();
        last.Inlines.Add(Mark(FieldCharKind.End));
        blocks.Add(first);
        blocks.Add(last);

        // Every orphan opens a field that stays open, so the walk skips them one by one until the real field stands alone.
        Assert.Equal([(5, 6)], (FieldRanges.In(blocks) ?? []).Select(r => (r.First, r.Last)).ToList());
    }

    private static async Task<bool> Finishes(Task task, TimeSpan within) =>
        ReferenceEquals(task, await Task.WhenAny(task, Task.Delay(within, TestContext.Current.CancellationToken)));

    private static async Task<T> Within<T>(Func<T> action)
    {
        var task = Task.Run(action, TestContext.Current.CancellationToken);
        Assert.True(await Finishes(task, TimeSpan.FromSeconds(5)), "blocked while the loader runs");
        return await task;
    }

    private static CommentCollection NewCollection() => new(new OoxmlRoot(XName.Get("comments", XmlSnippets.W), []));

    [Fact]
    public async Task TheCommentsLoaderParsesOutsideTheDocumentLock()
    {
        var model = DocumentOf([Plain("x")]);
        using var started = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        var calls = 0;
        var loaded = NewCollection();
        model.CommentsLoader = () =>
        {
            Interlocked.Increment(ref calls);
            started.Set();
            Assert.True(gate.Wait(TimeSpan.FromSeconds(30)));
            model.CommentsUnreadable = true;
            return loaded;
        };

        var loading = Task.Run(() => model.Comments, TestContext.Current.CancellationToken);
        Assert.True(started.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        // The loader runs and holds nothing: the loader slot answers at once (the ticket has taken it).
        Assert.Null(await Within(() => model.CommentsLoader));
        var waiting = Task.Run(() => model.CommentsUnreadable, TestContext.Current.CancellationToken);
        Assert.False(await Finishes(waiting, TimeSpan.FromMilliseconds(300)), "a second asker must wait for the loader, not read around it");

        gate.Set();
        Assert.Same(loaded, await loading);
        Assert.True(await waiting);
        Assert.Same(loaded, model.Comments);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ASetterEndsTheWaitForTheLoader()
    {
        var model = DocumentOf([Plain("x")]);
        using var started = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        var fromLoader = NewCollection();
        var set = NewCollection();
        model.CommentsLoader = () =>
        {
            started.Set();
            Assert.True(gate.Wait(TimeSpan.FromSeconds(30)));
            return fromLoader;
        };

        var loading = Task.Run(() => model.Comments, TestContext.Current.CancellationToken);
        Assert.True(started.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        var waiting = Task.Run(() => model.Comments, TestContext.Current.CancellationToken);
        Assert.False(await Finishes(waiting, TimeSpan.FromMilliseconds(200)));

        await Within(() =>
        {
            model.Comments = set;
            return 0;
        });
        Assert.Same(set, await waiting);

        gate.Set();
        Assert.Same(set, await loading);
        Assert.Same(set, model.Comments);
    }

    [Fact]
    public void AFailingLoaderLeavesNoLoaderAndTheNextAskIsAnswered()
    {
        var model = DocumentOf([Plain("x")]);
        model.CommentsLoader = () => throw new InvalidOperationException("no document text here");
        Assert.Throws<InvalidOperationException>(() => model.Comments);
        Assert.Null(model.CommentsLoader);
        Assert.Null(model.Comments);
    }
}
