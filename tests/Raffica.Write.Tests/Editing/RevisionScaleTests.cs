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
}
