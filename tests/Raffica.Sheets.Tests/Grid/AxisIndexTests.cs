using Raffica.Sheets.Grid;
using Xunit;

namespace Raffica.Sheets.Tests.Grid;

public sealed class AxisIndexTests
{
    [Fact]
    public void OffsetsAndSizesFollowTheExceptions()
    {
        var axis = new AxisIndex(10, 20, [(1, 50), (4, 0), (7, 30)]);

        Assert.Equal(10, axis.Count);
        Assert.Equal((10 * 20) + 30 - 20 + 10, axis.Total);
        Assert.Equal(0, axis.Offset(0));
        Assert.Equal(70, axis.Offset(2));
        Assert.Equal(110, axis.Offset(4));
        Assert.Equal(110, axis.Offset(5));
        Assert.Equal(axis.Total, axis.Offset(10));
        Assert.Equal(50, axis.Size(1));
        Assert.Equal(0, axis.Size(4));
        Assert.Equal(20, axis.Size(9));
        Assert.Equal(1, axis.IndexAt(20));
        Assert.Equal(1, axis.IndexAt(69.9));
        Assert.Equal(2, axis.IndexAt(70));
        Assert.Equal(0, axis.IndexAt(-5));
        Assert.Equal(9, axis.IndexAt(1e12));
    }

    [Fact]
    public void IndexAtNeverAnswersAHiddenItem()
    {
        // The first two, a run in the middle and the last three are hidden; the odd zoom makes the sizes inexact.
        const double size = 20 * 1.1;
        (int, double)[] hidden = [(0, 0), (1, 0), (4, 0), (5, 0), (6, 0), (17, 0), (18, 0), (19, 0)];
        var axis = new AxisIndex(20, size, hidden);

        for (var offset = -size; offset <= axis.Total + size; offset += 0.5)
        {
            var index = axis.IndexAt(offset);
            Assert.True(axis.Size(index) > 0, $"offset {offset} gave {index}");
        }

        for (var i = 0; i < 20; i++)
        {
            if (axis.Size(i) > 0)
            {
                Assert.Equal(i, axis.IndexAt(axis.Offset(i)));
            }
        }

        Assert.Equal(2, axis.IndexAt(0));
        Assert.Equal(7, axis.IndexAt(axis.Offset(4)));
        Assert.Equal(16, axis.IndexAt(axis.Total));
    }

    [Fact]
    public void AnAxisWithoutAVisibleItemAnswersMinusOne()
    {
        Assert.Equal(-1, new AxisIndex(0, 20, []).IndexAt(0));
        Assert.Equal(-1, new AxisIndex(3, 0, []).IndexAt(0));
        Assert.Equal(1, new AxisIndex(3, 0, [(1, 5)]).IndexAt(100));
        Assert.Equal(1, new AxisIndex(3, 0, [(1, 5)]).IndexAt(-1));
    }

    [Fact]
    public void AMillionRowsNeedNoArray()
    {
        (int, double)[] exceptions = [(3, 40), (500_000, 0)];
        _ = new AxisIndex(1, 20, []).Total;

        var before = GC.GetAllocatedBytesForCurrentThread();
        var axis = new AxisIndex(1_048_576, 20, exceptions);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 1, 1023);
        Assert.Equal(1_048_576 * 20.0, axis.Total);
        Assert.Equal(1_048_575, axis.IndexAt(axis.Total - 1));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(0)]
    public void TheShownStretchesAreTheItemsWithASize(double standard)
    {
        var random = new Random(5);
        for (var round = 0; round < 200; round++)
        {
            var exceptions = Enumerable.Range(0, 12).Where(_ => random.Next(2) == 0).Select(i => (i, (double)(random.Next(3) * 7))).ToArray();
            var axis = new AxisIndex(12, standard, exceptions);

            var shown = axis.Shown().ToArray();

            Assert.Equal(Enumerable.Range(0, 12).Where(i => axis.Size(i) > 0), shown.SelectMany(s => Enumerable.Range(s.First, s.Last - s.First + 1)));
            Assert.All(shown.Skip(1).Zip(shown), pair => Assert.True(pair.First.First > pair.Second.Last + 1));
        }
    }
}
