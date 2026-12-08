using System.Diagnostics;
using System.Text;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Tests.Layout;
using Xunit;
using static Raffica.Write.Tests.Editing.RevisionEditingTests;

namespace Raffica.Write.Tests.Editing;

/// <summary>Accepting and rejecting every revision of a large document must not grow with the square of the number of revisions (thousands of moves and of merging marks). The bound is generous; a quadratic scan of the moves or the marks misses it by far.</summary>
[Collection(WallClockGroup.Name)]
public sealed class RevisionScaleTests
{
    private const int Groups = 4000;

    private static string Build()
    {
        // Per group: an insertion and a deletion in one paragraph, a deleted mark, and a move pair (4 revisions of text and 1 mark) = 5 per paragraph group, 20,000 in all with the marks and the move halves.
        var body = new StringBuilder();
        for (var g = 0; g < Groups; g++)
        {
            var id = g * 10;
            body.Append(Para(Run("a" + g) + Stamped("ins", Run("i"), id + 1) + Stamped("del", DelRun("d"), id + 2) + Range("moveFromRangeStart", id + 3, "m" + g) + Stamped("moveFrom", Run("f"), id + 4) + Range("moveFromRangeEnd", id + 3)));
            body.Append(MarkedPara("del", Run("b" + g) + Range("moveToRangeStart", id + 5, "m" + g) + Stamped("moveTo", Run("f"), id + 6) + Range("moveToRangeEnd", id + 5), id: id + 7));
            body.Append(Para(Run("c" + g)));
        }

        return body.ToString();
    }

    [Fact]
    public void AcceptingAndRejectingTwentyThousandRevisionsIsFast()
    {
        var output = new StringBuilder();
        foreach (var action in new[] { RevisionAction.Accept, RevisionAction.Reject })
        {
            var document = LayoutModel.Document(Build());
            var total = RevisionScanner.Scan(document).Items.Count;
            Assert.True(total >= 20_000, "revisions: " + total);
            var editor = Editor(document);

            var watch = Stopwatch.StartNew();
            var result = editor.ResolveRevisions(action, new RevisionSelector.All());
            watch.Stop();

            Assert.NotNull(result);
            Assert.Equal(total, editor.LastRevisionOutcome.Changed + editor.LastRevisionOutcome.Left);
            Assert.True(editor.LastRevisionOutcome.Changed >= 19_000);
            output.Append(FormattableString.Invariant($"{action}: {total} revisions in {watch.ElapsedMilliseconds} ms; "));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), output.ToString());
        }

    }

    [Fact]
    public void AcceptingFiveThousandDeletedRowsBesideTwentyThousandOtherRevisionsIsFast()
    {
        // 5,000 deleted rows in one table (a row is a revision, so is the deleted text and the deleted mark in it) beside the 20,000 revisions of Build(), and a second table of 5,000 inserted rows rejected in the same call.
        const int Rows = 5000;
        var deleted = new StringBuilder();
        var inserted = new StringBuilder();
        for (var r = 0; r < Rows; r++)
        {
            var id = 1_000_000 + (r * 10);
            deleted.Append("<w:tr><w:trPr>" + Mark("del", id) + "</w:trPr><w:tc><w:tcPr><w:tcW w:w=\"2000\" w:type=\"dxa\"/></w:tcPr>" + MarkedPara("del", Stamped("del", DelRun("r" + r), id + 1), id: id + 2) + "</w:tc></w:tr>");
            inserted.Append("<w:tr><w:trPr>" + Mark("ins", id + 5) + "</w:trPr><w:tc><w:tcPr><w:tcW w:w=\"2000\" w:type=\"dxa\"/></w:tcPr>" + MarkedPara("ins", Stamped("ins", Run("n" + r), id + 6), id: id + 7) + "</w:tc></w:tr>");
        }

        var keep = "<w:tr><w:tc><w:tcPr><w:tcW w:w=\"2000\" w:type=\"dxa\"/></w:tcPr>" + Para(Run("keep")) + "</w:tc></w:tr>";
        var grid = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid>";
        var body = Build() + Para(Run("between")) + grid + keep + deleted + "</w:tbl>" + Para(Run("middle")) + grid + keep + inserted + "</w:tbl>" + Para(Run("end"));
        var document = LayoutModel.Document(body);
        var total = RevisionScanner.Scan(document).Items.Count;
        Assert.True(total >= 40_000, "revisions: " + total);
        var editor = Editor(document);

        var watch = Stopwatch.StartNew();
        var result = editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All());
        watch.Stop();

        Assert.NotNull(result);
        // Accepting removes the 5,000 deleted rows and keeps the inserted ones: only the deleted rows are removed from the first table.
        var tables = document.Body.Blocks.OfType<Table>().ToList();
        Assert.Equal(2, tables.Count);
        Assert.Single(tables[0].Rows);
        Assert.Equal(1 + Rows, tables[1].Rows.Count);
        Assert.Equal(total, editor.LastRevisionOutcome.Changed + editor.LastRevisionOutcome.Left);
        var message = FormattableString.Invariant($"{total} revisions in {watch.ElapsedMilliseconds} ms");
        // Measured: 0.85 to 1.2 s on the Windows PC after the indexes, 6.6 s before (one scan of all items per removed row). A bound of 4 s catches the old quadratic cost but only by a factor of 1.6, and only on a machine as fast as this one.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), message);
    }

    [Theory]
    [InlineData("survivor-first")]
    [InlineData("survivor-last")]
    [InlineData("nested")]
    public void AcceptingTwentyThousandAnchoredDeletedRowsMovesTheirAnchorsInLinearTime(string shape)
    {
        // Every deleted row holds a comment end with its reference and a bookmark: all of them move to the one surviving row (the one before them, the one behind them, or the one next to a nested table) and none is lost.
        const int Rows = 20_000;
        var deleted = new StringBuilder();
        for (var r = 0; r < Rows; r++)
        {
            var id = 1_000_000 + (r * 10);
            deleted.Append("<w:tr><w:trPr>" + Mark("del", id) + "</w:trPr><w:tc><w:tcPr><w:tcW w:w=\"2000\" w:type=\"dxa\"/></w:tcPr>"
                + MarkedPara("del", Stamped("del", DelRun("r" + r), id + 1) + $"<w:commentRangeEnd w:id=\"{r}\"/><w:r><w:commentReference w:id=\"{r}\"/></w:r><w:bookmarkStart w:id=\"{r}\" w:name=\"b{r}\"/><w:bookmarkEnd w:id=\"{r}\"/>", id: id + 2) + "</w:tc></w:tr>");
        }

        var keep = "<w:tr><w:tc><w:tcPr><w:tcW w:w=\"2000\" w:type=\"dxa\"/></w:tcPr>" + Para(Run("keep")) + "</w:tc></w:tr>";
        var grid = "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid>";
        var table = shape switch
        {
            "survivor-first" => grid + keep + deleted + "</w:tbl>",
            "survivor-last" => grid + deleted + keep + "</w:tbl>",
            _ => grid + keep + "<w:tr><w:tc><w:tcPr><w:tcW w:w=\"2000\" w:type=\"dxa\"/></w:tcPr>" + Para(Run("outer")) + grid + keep + deleted + "</w:tbl>" + Para(Run("tail")) + "</w:tc></w:tr></w:tbl>",
        };
        var document = LayoutModel.Document(Para(Run("intro")) + table + Para(Run("end")));
        var editor = Editor(document);

        var watch = Stopwatch.StartNew();
        var result = editor.ResolveRevisions(RevisionAction.Accept, new RevisionSelector.All());
        watch.Stop();

        Assert.NotNull(result);
        var inlines = TableRevisions.ParagraphsUnder(document.Body.Blocks).SelectMany(p => RevisionOperations.Flatten(p.Inlines)).ToList();
        Assert.Equal(Rows, inlines.OfType<CommentRangeEnd>().Count());
        Assert.Equal(Rows, inlines.OfType<BookmarkStart>().Count());
        Assert.Equal(Rows, inlines.OfType<Run>().Count(r => r.Content.OfType<CommentReference>().Any()));
        var message = FormattableString.Invariant($"{shape}: {Rows} anchored rows in {watch.ElapsedMilliseconds} ms");
        // Measured on the Windows PC: 7.4, 6.9 and 12.3 s before (a walk over the rows for every anchored row), 1.3, 1.0 and 0.6 s after. The 3 s bound is 2.3 times the slowest time after and 2.3 times below the fastest time before: it separates the two on this machine only, a machine twice as slow would need a larger bound.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), message);
    }

    [Theory]
    [InlineData(RevisionAction.Accept)]
    [InlineData(RevisionAction.Reject)]
    public void FiftyThousandRevisionsInOneParagraphAreResolvedInLinearTimeAndUndoneExactly(RevisionAction action)
    {
        // Every revision stands in one paragraph: the touch of that paragraph collects the units of all of them (a membership scan of the list was quadratic: 20,000 revisions 0.8 s, 40,000 2.9 s, 80,000 18 s).
        const int Pairs = 25_000;
        var inner = new StringBuilder(Run("start"));
        for (var k = 0; k < Pairs; k++)
        {
            inner.Append(Stamped("ins", Run("i"), (k * 2) + 1)).Append(Stamped("del", DelRun("d"), (k * 2) + 2));
        }

        var document = LayoutModel.Document(Para(inner.ToString()) + Para(Run("tail")));
        var total = RevisionScanner.Scan(document).Items.Count;
        Assert.Equal(Pairs * 2, total);
        var before = Dump(document);
        var editor = Editor(document);

        var watch = Stopwatch.StartNew();
        var result = editor.ResolveRevisions(action, new RevisionSelector.All());
        watch.Stop();

        Assert.NotNull(result);
        Assert.Equal(new RevisionOutcome(total, 0), editor.LastRevisionOutcome);
        var paragraphs = Paragraphs(document);
        var expected = "start" + new string(action == RevisionAction.Accept ? 'i' : 'd', Pairs);
        Assert.Equal(expected, TextOf(paragraphs[0]));
        Assert.Equal("tail", TextOf(paragraphs[1]));
        var message = FormattableString.Invariant($"{action}: {total} revisions in {watch.ElapsedMilliseconds} ms");
        // Generous: the linear code needs a fraction of it, the quadratic one about 5 s for this many.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2.5), message);

        Assert.NotNull(editor.History.Undo());
        Assert.Equal(before, Dump(document));
    }
}
