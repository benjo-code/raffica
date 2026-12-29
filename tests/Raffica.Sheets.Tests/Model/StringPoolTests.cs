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

        pool.IndexTexts(() => false);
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

        pool.IndexTexts(() => false);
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
        pool.IndexTexts(() => false);
        Assert.Equal(0, pool.Intern("a"));
        Assert.Equal(new PooledText("a", null, -1), pool[1]);
    }

    [Fact]
    public void ThePoolKeepsTheCharactersAndNotTheString()
    {
        var pool = new StringPool();
        var text = new string('a', 20);
        var id = pool.AddShared(0, text, null);
        Assert.NotSame(text, pool[id].Text);
        Assert.Equal(text, pool[id].Text);
    }

    [Fact]
    public void TheLengthOfATextNeedsNoString()
    {
        var sheet = new Workbook().AddSheet("S");
        sheet.Cells.Set(0, 0, CellValue.Str(new string('x', 100_000)));
        sheet.Cells.Set(0, 1, CellValue.Str(string.Empty));
        sheet.Cells.Set(0, 2, CellValue.Num(12));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var length = sheet.Cells.Get(0, 0).TextLength;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(100_000, length);
        Assert.InRange(allocated, 0, 1024);
        Assert.Equal((0, 0, 0), (sheet.Cells.Get(0, 1).TextLength, sheet.Cells.Get(0, 2).TextLength, default(CellValue).TextLength));
        Assert.Equal(3, CellValue.Str("abc").TextLength);
    }

    [Fact]
    public void ATextReadAgainIsTheSameInstance()
    {
        var pool = new StringPool();
        var id = pool.Intern("alpha");
        Assert.Same(pool.TextOf(id), pool.TextOf(id));
        Assert.Same(pool.TextOf(id), pool[id].Text);
    }

    [Fact]
    public void TheLast32768TextsAskedForKeepTheirInstance()
    {
        const int Kept = 32_768;
        var pool = new StringPool();
        for (var i = 0; i < 3 * Kept; i++)
        {
            pool.AddPlain($"{i}");
        }

        // From any place in a generation, and also for a text that was in the older one.
        foreach (var start in new[] { 0, 1000, Kept - 1, (2 * Kept) - 500, 1000 })
        {
            var first = pool.TextOf(start);
            for (var i = 1; i < Kept; i++)
            {
                pool.TextOf(start + i);
            }

            Assert.Same(first, pool.TextOf(start));
        }
    }

    [Fact]
    public void ThreadsThatAskForTheSameTextsGetTheSameInstances()
    {
        const int Texts = 30_000;
        var pool = new StringPool();
        for (var i = 0; i < 2 * Texts; i++)
        {
            pool.AddPlain($"{i}");
        }

        // The first half fills most of a generation, so the threads change it on their way.
        for (var i = 0; i < Texts; i++)
        {
            pool.TextOf(i);
        }

        var seen = new string[4][];
        Parallel.For(0, seen.Length, thread => seen[thread] = [.. Enumerable.Range(Texts, Texts).Select(pool.TextOf)]);
        for (var i = 0; i < Texts; i++)
        {
            Assert.Equal($"{Texts + i}", seen[0][i]);
            Assert.All(seen, texts => Assert.Same(seen[0][i], texts[i]));
        }
    }

    // A frame that shows new texts asks for hundreds of them: what is kept beside each string is work for the garbage collector of that frame.
    [Fact]
    public void ATextAskedForCostsLittleMoreThanItsString()
    {
        const int Texts = 32_768;
        const int StringBytes = 40;
        var pool = new StringPool();
        for (var i = 0; i < Texts; i++)
        {
            pool.AddPlain($"{i:D8}");
        }

        long AskForAll()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Texts; i++)
            {
                pool.TextOf(i);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Assert.InRange(AskForAll(), Texts * StringBytes, Texts * (StringBytes + 16));
        Assert.Equal(0, AskForAll());
    }

    // The worst place for texts that are kept in groups of neighbours: each one alone in its group.
    [Theory]
    [InlineData(16)]
    [InlineData(37)]
    [InlineData(64)]
    public void TextsFarApartKeepTheirInstanceToo(int step)
    {
        const int Kept = 32_768;
        var pool = new StringPool();
        for (var i = 0; i < Kept * step; i++)
        {
            pool.AddPlain(i % step == 0 ? $"{i}" : string.Empty);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var texts = new string[Kept];
        for (var i = 0; i < Kept; i++)
        {
            texts[i] = pool.TextOf(i * step);
        }

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 10 * 1024 * 1024);
        for (var i = 0; i < Kept; i++)
        {
            Assert.Equal($"{i * step}", texts[i]);
            Assert.Same(texts[i], pool.TextOf(i * step));
        }
    }

    [Fact]
    public void TextsOfEveryShapeComeBackAsTheyWere()
    {
        var texts = new List<string> { "", "\0", "a\0b", "😀", new('x', 100_000), "after the long one" };
        texts.AddRange(Enumerable.Range(0, 10_000).Select(i => $"{i:D8} 😀 padding to cross a page"));
        var pool = new StringPool();
        var ids = texts.Select((t, i) => pool.AddShared(i, t, null)).ToList();
        for (var i = 0; i < texts.Count; i++)
        {
            Assert.Equal(texts[i], pool[ids[i]].Text);
            Assert.True(pool.SpanOf(ids[i]).SequenceEqual(texts[i]));
            Assert.Equal((i, (string?)null), (pool[ids[i]].SharedIndex, pool.RichXmlOf(ids[i])));
        }
    }

    [Fact]
    public void TextsAsLongAsAPageComeBackAsTheyWere()
    {
        int[] lengths = [32_767, 1, 32_768, 0, 32_769, 32_768, 0, 65_535, 65_536, 3];
        string[] texts = [.. lengths.Select((length, i) => new string((char)('a' + i), length))];
        var (pool, set) = (new StringPool(), new TextSet());
        foreach (var text in texts)
        {
            pool.AddPlain(text);
            set.Add(text);
        }

        // The set knows the second empty text.
        Assert.Equal((texts.Length, texts.Length - 1), (pool.Count, set.Count));
        Assert.Equal(texts, Enumerable.Range(0, pool.Count).Select(id => pool.SpanOf(id).ToString()));
        Assert.Equal(texts.Distinct(), Enumerable.Range(0, set.Count).Select(id => set[id].ToString()));
    }

    [Fact]
    public void AnEntryWithRunsOrAnIndexLeavesItsNeighboursAlone()
    {
        var pool = new StringPool();
        int[] ids = [pool.AddPlain("a"), pool.AddRich("b", "<r/>"), pool.AddPlain("c"), pool.AddShared(int.MaxValue, "d", null), pool.AddShared(0, "e", "<s/>"), pool.AddPlain("f")];

        Assert.Equal([("a", null, -1), ("b", "<r/>", -1), ("c", null, -1), ("d", null, int.MaxValue), ("e", "<s/>", 0), ("f", null, -1)], ids.Select(id => (pool[id].Text, pool.RichXmlOf(id), pool[id].SharedIndex)));
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.TextOf(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.SpanOf(-1).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.RichXmlOf(6));
        Assert.Equal([-1, -1, -1, int.MaxValue, 0, -1], ids.Select(pool.SharedIndexOf));
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.SharedIndexOf(6));
    }

    [Fact]
    public void ASetOfTextsIsAppendedWithoutNewStrings()
    {
        var set = new TextSet();
        for (var i = 0; i < 100_000; i++)
        {
            Assert.Equal(i, set.Add($"value {i:D8}"));
        }

        Assert.Equal(7, set.Add("value 00000007"));
        var pool = new StringPool();
        pool.Intern("first");
        var before = GC.GetAllocatedBytesForCurrentThread();
        var first = pool.AddPlain(set);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 2 * 1024 * 1024);
        Assert.Equal((1, 100_001), (first, pool.Count));
        Assert.Equal("value 00000007", pool[first + 7].Text);
        pool.IndexTexts(() => false);
        Assert.Equal(first + 7, pool.Intern("value 00000007"));
    }

    // Every column of a text file has a set of its own, so a set with few texts must not cost a whole page.
    [Fact]
    public void ManySmallSetsStaySmall()
    {
        const int Sets = 4_000;
        var sets = new TextSet[Sets];
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Sets; i++)
        {
            sets[i] = new TextSet();
            sets[i].Add("short");
        }

        // A first page of 32 Ki characters is 64 KiB for each set, 250 MiB for all of them.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, Sets * 4 * 1024);
        Assert.All(sets, set => Assert.Equal("short", set[0].ToString()));
    }

    [Fact]
    public void SetsAndSingleTextsOfAPoolDoNotMix()
    {
        var pool = new StringPool();
        var expected = new List<string>();
        for (var round = 0; round < 5; round++)
        {
            var set = new TextSet();
            string[] texts = round == 2 ? [] : [.. Enumerable.Range(0, 3_000).Select(i => $"set {round} text {i}"), string.Empty, new('x', 40_000 + round)];
            foreach (var text in texts)
            {
                set.Add(text);
            }

            Assert.Equal(expected.Count, pool.AddPlain(set));
            expected.AddRange(texts);
            expected.Add($"single {round}");
            Assert.Equal(expected.Count - 1, pool.Intern(expected[^1]));
        }

        Assert.Equal(expected, Enumerable.Range(0, pool.Count).Select(id => pool[id].Text));
        pool.IndexTexts(() => false);
        Assert.Equal(expected.IndexOf(string.Empty), pool.Intern(string.Empty));
    }

    [Fact]
    public async Task TextsStayReadableWhilePagesAndSetsAreAdded()
    {
        const int Rounds = 200;
        const int PerRound = 1_000;
        var pool = new StringPool();
        var writer = Task.Run(
            () =>
            {
                for (var round = 0; round < Rounds; round++)
                {
                    var set = new TextSet();
                    for (var i = 0; i < PerRound; i++)
                    {
                        var id = (round * PerRound) + i;
                        if (round % 2 == 0)
                        {
                            set.Add($"text {id}");
                        }
                        else
                        {
                            pool.AddShared(id, $"text {id}", id % 3 == 0 ? $"<r>{id}</r>" : null);
                        }
                    }

                    if (round % 2 == 0)
                    {
                        pool.AddPlain(set);
                    }
                }
            },
            TestContext.Current.CancellationToken);

        void Read()
        {
            int seen;
            do
            {
                seen = pool.Count;
                for (var id = Math.Max(0, seen - 1_500); id < seen; id++)
                {
                    var isShared = id / PerRound % 2 != 0;
                    Assert.Equal(new PooledText($"text {id}", isShared && id % 3 == 0 ? $"<r>{id}</r>" : null, isShared ? id : -1), pool[id]);
                }
            }
            while (seen < Rounds * PerRound && !writer.IsFaulted);
        }

        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(Read, TestContext.Current.CancellationToken)).Append(writer));
        Assert.Equal(Rounds * PerRound, pool.Count);
    }

    [Fact]
    public void TheIndexIsMadeInPieces()
    {
        var pool = new StringPool();
        for (var i = 0; i < 10_000; i++)
        {
            pool.AddPlain($"text {i % 9_000}");
        }

        pool.AddRich("rich", "<r><t>rich</t></r>");
        Assert.False(pool.IsIndexed);

        // It goes on where it was, so each piece brings it nearer to the end.
        var pieces = 0;
        for (var looks = 0; !pool.IndexTexts(() => looks++ > 0); looks = 0)
        {
            Assert.False(pool.IsIndexed);
            Assert.True(++pieces < 100, "it is never done");
        }

        Assert.True(pieces > 3, $"{pieces} pieces");
        Assert.True(pool.IsIndexed);
        Assert.True(pool.IndexTexts(() => true));

        // The first of equal texts, and never a formatted one.
        Assert.Equal((5, 8_999), (pool.Intern("text 5"), pool.Intern("text 8999")));
        Assert.Equal(10_001, pool.Intern("rich"));
        Assert.True(pool.IsIndexed);
        pool.AddPlain("late");
        Assert.False(pool.IsIndexed);
        Assert.True(pool.IndexTexts(() => false));
        Assert.Equal(10_002, pool.Intern("late"));
    }

    [Fact]
    public void ANewTextDoesNotWaitForTheIndex()
    {
        var pool = new StringPool();
        for (var i = 0; i < 100_000; i++)
        {
            pool.AddPlain($"text {i}");
        }

        // It is there twice now, but only once more, however often it comes.
        pool.Intern("warm");
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal((100_001, 100_002, 100_001), (pool.Intern("text 7"), pool.Intern("new"), pool.Intern("text 7")));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024, "the index of all texts was made");
        Assert.False(pool.IsIndexed);

        // In the middle of the index too: "text 3" is known by then, "text 90000" is not.
        var looks = 0;
        Assert.False(pool.IndexTexts(() => looks++ > 1));
        Assert.Equal((3, 100_003, 100_003), (pool.Intern("text 3"), pool.Intern("text 90000"), pool.Intern("text 90000")));

        // Each text has one id from then on, and the same as before.
        Assert.True(pool.IndexTexts(() => false));
        Assert.Equal((100_001, 100_002, 100_003, 8), (pool.Intern("text 7"), pool.Intern("new"), pool.Intern("text 90000"), pool.Intern("text 8")));
        Assert.Equal((100_004, true), (pool.Count, pool.IsIndexed));
        Assert.Equal((pool.TextOf(7), pool.TextOf(90_000)), (pool.TextOf(100_001), pool.TextOf(100_003)));
    }

    // Growing means to put every text into its place again, which one that is typed must not have to wait for.
    [Fact]
    public void TheIndexHasRoomForTheTextsThatAreTypedNext()
    {
        // A table of 2^17 places is full with these.
        const int Texts = (1 << 17) / 4 * 3;
        var pool = new StringPool();
        for (var i = 0; i < Texts; i++)
        {
            pool.AddPlain($"text {i}");
        }

        pool.IndexTexts(() => false);
        var before = GC.GetAllocatedBytesForCurrentThread();
        pool.Intern("new");
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024, "the index has grown");
    }
}
