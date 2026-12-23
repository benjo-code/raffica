using System.Globalization;
using System.Text;
using System.Xml;
using Raffica.Sheets.Model;
using Raffica.Sheets.Xlsx;
using Raffica.Sheets.Xlsx.Reading;
using Xunit;

namespace Raffica.Sheets.Tests.Xlsx;

/// <summary>What the batches of the shared strings hold, and that nobody waits for one that is not wanted any more.</summary>
public sealed class SharedStringsBatchTests
{
    private const string Head = $"<sst xmlns=\"{Names.Main}\">";

    // Far more than any of these needs, and far less than for ever.
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(30);

    private static string Plain(int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"<si><t>{i.ToString(CultureInfo.InvariantCulture)}</t></si>"));

    private static SharedStrings Open(Func<Stream> content) => new(
        stop => LimitedReader.CreateReader(new PartStream(content(), new Lock(), readsAhead: true, stop), "/s.xml", new NameTable(), XlsxLimits.Default),
        "/s.xml",
        new StringPool(),
        XlsxLimits.Default);

    [Fact]
    public void ABatchEndsAtANumberOfCharactersToo()
    {
        const int Large = 200;
        const int Characters = 100_000;
        var rich = $"<si><r><rPr><rFont val=\"{new string('a', Characters)}\"/></rPr><t>x</t></r></si>";
        var xml = Head + Plain(SharedStrings.BatchSize) + string.Concat(Enumerable.Repeat(rich, Large)) + "</sst>";
        using var strings = Open(() => new MemoryStream(Encoding.UTF8.GetBytes(xml)));

        // Takes the first batch behind the single entries and lets the next one begin.
        Assert.True(strings.IdOf(SharedStrings.BatchSize) >= 0);
        Assert.InRange(strings.EntriesRead, SharedStrings.BatchSize + 1, SharedStrings.BatchSize + (2 * ((SharedStrings.BatchCharacters / Characters) + 1)));

        for (var i = 0; i < Large; i++)
        {
            Assert.True(strings.IdOf(SharedStrings.BatchSize + i) >= 0);
        }

        Assert.Equal(-1, strings.IdOf(SharedStrings.BatchSize + Large));
        Assert.True(strings.IsComplete);
    }

    [Theory]
    [InlineData("<other>", "<a>1</a>")]
    [InlineData("<si><!--", "a comment ")]
    public async Task ClosingWaitsForNoEntryAndNoSkippedElement(string start, string endless)
    {
        var part = new EndlessStream(Head + Plain(SharedStrings.BatchSize) + start, endless);
        var strings = Open(() => part);
        strings.IdOf(SharedStrings.BatchSize - 1);
        await part.IsEndless.WaitAsync(s_patience, TestContext.Current.CancellationToken);

        await Task.Run(strings.Dispose, TestContext.Current.CancellationToken).WaitAsync(s_patience, TestContext.Current.CancellationToken);
        Assert.Equal(SharedStrings.BatchSize, strings.EntriesRead);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(SharedStrings.BatchSize + 10)]
    public async Task ReadingAllIsCancelledInsideAnEntry(int entries)
    {
        var part = new EndlessStream(Head + Plain(entries) + "<si><!--", "a comment ");
        using var strings = Open(() => part);
        using var cancel = new CancellationTokenSource();
        var read = Task.Run(() => strings.ReadAll(cancel.Token), TestContext.Current.CancellationToken);
        await part.IsEndless.WaitAsync(s_patience, TestContext.Current.CancellationToken);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(s_patience, TestContext.Current.CancellationToken));
        Assert.False(strings.IsComplete);
    }

    [Fact]
    public async Task ACancelledReadGoesOnWithTheNextCall()
    {
        const int Entries = 3 * SharedStrings.BatchSize;
        using var released = new ManualResetEventSlim();
        var part = new HeldStream(Encoding.UTF8.GetBytes(Head + Plain(Entries) + "</sst>"), released);
        using var strings = Open(() => part);
        using var cancel = new CancellationTokenSource();
        var read = Task.Run(() => strings.ReadAll(cancel.Token), TestContext.Current.CancellationToken);
        await part.IsHeld.WaitAsync(s_patience, TestContext.Current.CancellationToken);
        await cancel.CancelAsync();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(s_patience, TestContext.Current.CancellationToken));
        }
        finally
        {
            released.Set();
        }

        strings.ReadAll(TestContext.Current.CancellationToken);
        Assert.Equal(Enumerable.Range(0, Entries), Enumerable.Range(0, Entries).Select(i => strings.IdOf(i)));
        Assert.Equal(-1, strings.IdOf(Entries));
    }

    /// <summary>Begins with a text and repeats another one for ever.</summary>
    private sealed class EndlessStream(string start, string endless) : MemoryStream(Encoding.UTF8.GetBytes(start))
    {
        private readonly byte[] _endless = Encoding.UTF8.GetBytes(endless);
        private readonly TaskCompletionSource _isEndless = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _at;

        public Task IsEndless => _isEndless.Task;

        public override int Read(Span<byte> buffer)
        {
            if (base.Read(buffer) is > 0 and var read)
            {
                return read;
            }

            _isEndless.TrySetResult();
            for (var i = 0; i < buffer.Length; i++)
            {
                buffer[i] = _endless[_at++ % _endless.Length];
            }

            return buffer.Length;
        }
    }

    /// <summary>Holds the reader in the middle until it is released.</summary>
    private sealed class HeldStream(byte[] content, ManualResetEventSlim released) : MemoryStream(content)
    {
        private readonly TaskCompletionSource _isHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task IsHeld => _isHeld.Task;

        public override int Read(Span<byte> buffer)
        {
            var half = Length / 2;
            if (Position < half)
            {
                return base.Read(buffer[..(int)Math.Min(buffer.Length, half - Position)]);
            }

            _isHeld.TrySetResult();
            released.Wait();
            return base.Read(buffer);
        }
    }
}
