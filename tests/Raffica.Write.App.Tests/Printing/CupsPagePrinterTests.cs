using Raffica.Core.Pdf;
using Raffica.Core.Printing;
using Raffica.Hosting.Printing.Cups;
using Raffica.Write.Printing;
using Xunit;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>Write prints through CUPS (milestone 4.7, task 8): the chosen pages become a PDF in memory and are streamed to the queue; copies and collation are job options.</summary>
public sealed class CupsPagePrinterTests : IClassFixture<PrintedThesis>
{
    private readonly PrintedThesis _thesis;

    public CupsPagePrinterTests(PrintedThesis thesis) => _thesis = thesis;

    private sealed class FakeApi : ICupsJobApi
    {
        private readonly List<byte> _bytes = [];

        public Action<int>? OnWrite { get; set; }

        public int Writes { get; private set; }

        public string? Printer { get; private set; }

        public string? Title { get; private set; }

        public IReadOnlyList<(string Name, string Value)> Options { get; private set; } = [];

        public List<int> Cancelled { get; } = [];

        public bool Finished { get; private set; }

        public byte[] Bytes => [.. _bytes];

        public int CreateJob(string printer, string title, IReadOnlyList<(string Name, string Value)> options)
        {
            Printer = printer;
            Title = title;
            Options = options;
            return 7;
        }

        public bool StartDocument(string printer, int job, string name) => true;

        public bool Write(ReadOnlySpan<byte> chunk)
        {
            _bytes.AddRange(chunk);
            Writes++;
            OnWrite?.Invoke(Writes);
            return true;
        }

        public bool Finish(string printer)
        {
            Finished = true;
            return true;
        }

        public void Cancel(string printer, int job) => Cancelled.Add(job);
    }

    private sealed class Reports : IProgress<PrintProgress>
    {
        public List<PrintProgress> All { get; } = [];

        public void Report(PrintProgress value)
        {
            lock (All)
            {
                All.Add(value);
            }
        }
    }

    private static string Letters(string text) => new([.. text.Where(char.IsLetterOrDigit)]);

    private static string Value(FakeApi api, string name) => api.Options.Single(option => option.Name == name).Value;

    [Fact]
    public async Task OnlyTheChosenPagesAreInTheDocument()
    {
        var api = new FakeApi();
        var reports = new Reports();
        using var ticket = new PrintTicket(new PrintSettings { Printer = "office", Pages = PrintPageChoice.Range, Range = "2-3" });

        await CupsPagePrinter.PrintAsync(ticket, _thesis.Print, reports, TestContext.Current.CancellationToken, api);

        Assert.True(api.Finished);
        Assert.Equal("office", api.Printer);
        Assert.Equal("thesis.docx", api.Title);
        Assert.DoesNotContain(api.Options, option => option.Name == "page-ranges");
        var file = Path.Combine(Directory.CreateTempSubdirectory("raffica-cupsprint-").FullName, "sent.pdf");
        try
        {
            await File.WriteAllBytesAsync(file, api.Bytes, TestContext.Current.CancellationToken);
            await using var sent = await new PdfEngine().OpenAsync(file, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(2, sent.PageCount);
            for (var i = 0; i < 2; i++)
            {
                var text = await sent.GetTextAsync(i, TestContext.Current.CancellationToken);
                Assert.Equal(Letters(_thesis.Pages[i + 1].Text), Letters(text));
            }
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }

        Assert.Equal(new PrintProgress(0, 2, []), reports.All[0]);
        Assert.Equal(new PrintProgress(2, 2, []), reports.All[^1]);
    }

    [Fact]
    public async Task CopiesAndCollationGoToCupsAndNoPageRanges()
    {
        var api = new FakeApi();
        using var ticket = new PrintTicket(new PrintSettings { Printer = "office", Pages = PrintPageChoice.Range, Range = "1-2", Copies = 3, Collate = false });

        await CupsPagePrinter.PrintAsync(ticket, _thesis.Print, new Reports(), TestContext.Current.CancellationToken, api);

        Assert.Equal("3", Value(api, "copies"));
        Assert.Equal("separate-documents-uncollated-copies", Value(api, "multiple-document-handling"));
        Assert.DoesNotContain(api.Options, option => option.Name == "page-ranges");
    }

    [Fact]
    public async Task CancellingDuringTheSubmitCancelsTheCupsJob()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var api = new FakeApi { OnWrite = _ => cancel.Cancel() };
        using var ticket = new PrintTicket(new PrintSettings { Printer = "office", Pages = PrintPageChoice.Range, Range = "1-3" });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CupsPagePrinter.PrintAsync(ticket, _thesis.Print, new Reports(), cancel.Token, api));

        Assert.Equal([7], api.Cancelled);
        Assert.False(api.Finished);
    }
}
