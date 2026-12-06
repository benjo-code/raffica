using System.Runtime.Versioning;
using Raffica.Hosting.Printing.Cups;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Hosting.Tests.Printing;

/// <summary>
/// Streams PDFs to a real CUPS queue; runs only where <c>RAFFICA_TEST_CUPS_PRINTER</c> names one (Linux and macOS; CI's <c>build-linux</c> sets up a <c>cups-pdf</c> queue). When
/// <c>RAFFICA_TEST_CUPS_OUTPUT</c> names the folder that queue writes to, the cancel test also looks there.
/// </summary>
public sealed class CupsLiveTests
{
    private const string PrinterVariable = "RAFFICA_TEST_CUPS_PRINTER";
    private const string OutputVariable = "RAFFICA_TEST_CUPS_OUTPUT";

    // The IPP job states a job that never printed ends in: canceled and aborted (completed is 9).
    private const int Canceled = 7;
    private const int Aborted = 8;

    // A title of letters only, so cups-pdf names its file after it unchanged.
    private const string ProbeTitle = "rafficacancelprobe";

    [Fact]
    public async Task StreamsAPdfToARealQueue()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "CUPS needs Linux or macOS.");
        var printer = Environment.GetEnvironmentVariable(PrinterVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(printer), $"{PrinterVariable} names no queue.");

        await using var stream = File.OpenRead(TestData.Pdf("print-mixed.pdf"));
        var job = await CupsSubmission.SubmitAsync(printer!, "print-mixed.pdf", [], stream, TestContext.Current.CancellationToken);

        Assert.True(job > 0);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    public async Task ACancelBetweenTwoChunksCancelsTheJobOfARealQueue()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "CUPS needs Linux or macOS.");
        var printer = Environment.GetEnvironmentVariable(PrinterVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(printer), $"{PrinterVariable} names no queue.");
        var output = Environment.GetEnvironmentVariable(OutputVariable);

        var file = TestData.Pdf("text-dense.pdf");
        Assert.True(new FileInfo(file).Length > 2 * CupsSubmission.ChunkSize, "the document takes more than one chunk");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var api = new CancelAfterFirstWrite(new NativeCupsJobApi(), cancel);
        await using var stream = File.OpenRead(file);

        // The real libcups calls: the job is created, its document started, one chunk written, then the token is cancelled before the next chunk.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CupsSubmission.SubmitAsync(printer!, ProbeTitle, [], stream, cancel.Token, api));

        Assert.True(api.Job > 0, "the job was created");
        Assert.Equal(1, api.Writes);
        Assert.Equal(0, api.Finishes);
        Assert.Equal(1, api.Cancels);

        // The server ends the job as cancelled (or aborted), never as completed; it stays in no active list (a server without job history lists it nowhere).
        var deadline = DateTime.UtcNow.AddSeconds(20);
        var state = CupsNative.JobState(printer!, api.Job);
        while (state is not (null or >= Canceled) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(250, TestContext.Current.CancellationToken);
            state = CupsNative.JobState(printer!, api.Job);
        }

        Assert.True(state is null or Canceled or Aborted, $"the cancelled job {api.Job} is in IPP state {state} (7 canceled and 8 aborted are expected, 9 is completed)");

        // And the cups-pdf queue writes no file for it.
        if (!string.IsNullOrEmpty(output))
        {
            await Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var written = Directory.Exists(output)
                ? Directory.EnumerateFiles(output).Where(path => Path.GetFileName(path).Contains(ProbeTitle, StringComparison.OrdinalIgnoreCase)).ToList()
                : [];
            Assert.Empty(written);
        }
    }

    // The libcups calls, with the token cancelled right after the first chunk was written.
    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("macos")]
    private sealed class CancelAfterFirstWrite(NativeCupsJobApi inner, CancellationTokenSource cancel) : ICupsJobApi
    {
        public int Job { get; private set; }

        public int Writes { get; private set; }

        public int Finishes { get; private set; }

        public int Cancels { get; private set; }

        public int CreateJob(string printer, string title, IReadOnlyList<(string Name, string Value)> options) => Job = inner.CreateJob(printer, title, options);

        public bool StartDocument(string printer, int job, string name) => inner.StartDocument(printer, job, name);

        public bool Write(ReadOnlySpan<byte> chunk)
        {
            var written = inner.Write(chunk);
            if (++Writes == 1)
            {
                cancel.Cancel();
            }

            return written;
        }

        public bool Finish(string printer)
        {
            Finishes++;
            return inner.Finish(printer);
        }

        public void Cancel(string printer, int job)
        {
            Cancels++;
            inner.Cancel(printer, job);
        }
    }
}
