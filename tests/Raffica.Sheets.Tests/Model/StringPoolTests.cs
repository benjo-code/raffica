using Raffica.Sheets.Model;
using Xunit;

namespace Raffica.Sheets.Tests.Model;

public sealed class StringPoolTests
{
    [Fact]
    public void AnEqualTextHasOneId()
    {
        var pool = new StringPool();
        var id = pool.Intern("a");

        Assert.Equal(id, pool.Intern("a"));
        Assert.NotEqual(id, pool.Intern("A"));
        Assert.Equal(new PooledText("a", null, -1), pool[id]);
        Assert.Equal(2, pool.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => pool[2]);
        Assert.Throws<ArgumentOutOfRangeException>(() => pool[-1]);
    }

    [Fact]
    public void APlainSharedTextIsReusedAndARichOneIsNot()
    {
        var pool = new StringPool();
        var rich = pool.AddShared(0, "a", "<r/>");
        var plain = pool.AddShared(1, "a", null);
        var again = pool.AddShared(2, "a", null);

        Assert.Equal(plain, pool.Intern("a"));
        Assert.Equal(3, new[] { rich, plain, again }.Distinct().Count());
        Assert.Equal(new PooledText("a", "<r/>", 0), pool[rich]);
        Assert.Equal(new PooledText("a", null, 2), pool[again]);
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.AddShared(-1, "a", null));
    }

    [Fact]
    public void ARichTextOfACellHasNoSharedIndexAndIsNeverReused()
    {
        var pool = new StringPool();
        var rich = pool.AddRich("a", "<r/>");

        Assert.Equal(new PooledText("a", "<r/>", -1), pool[rich]);
        Assert.NotEqual(rich, pool.AddRich("a", "<r/>"));
        Assert.NotEqual(rich, pool.Intern("a"));
    }

    [Fact]
    public void ATextAddedAfterTheFirstInternIsFoundToo()
    {
        var pool = new StringPool();
        pool.Intern("a");
        var shared = pool.AddShared(0, "b", null);

        Assert.Equal(shared, pool.Intern("b"));
        Assert.Equal(shared, pool.Intern("xbx".AsSpan(1, 1)));
        Assert.Equal("c", pool[pool.Intern("xcx".AsSpan(1, 1))].Text);
        Assert.Equal(3, pool.Count);
    }

    [Fact]
    public async Task EntriesStayReadableWhileThePoolGrows()
    {
        const int Texts = 100_000;
        var pool = new StringPool();
        var writer = Task.Run(
            () =>
            {
                for (var i = 0; i < Texts; i++)
                {
                    pool.AddShared(i, "t", null);
                }
            },
            TestContext.Current.CancellationToken);

        int seen;
        do
        {
            seen = pool.Count;
            for (var id = Math.Max(0, seen - 5_000); id < seen; id++)
            {
                Assert.Equal(new PooledText("t", null, id), pool[id]);
            }
        }
        while (seen < Texts && !writer.IsFaulted);

        await writer;
        Assert.Equal(new PooledText("t", null, 0), pool[0]);
    }

    [Fact]
    public void APlainTextOfAReaderIsFoundByALaterIntern()
    {
        var pool = new StringPool();

        Assert.Equal((0, 1), (pool.AddPlain("a"), pool.AddPlain("a")));
        Assert.Equal(0, pool.Intern("a"));
        Assert.Equal(new PooledText("a", null, -1), pool[1]);
    }
}
