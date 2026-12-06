using Raffica.Core.Printing;
using Raffica.Hosting.Printing.Cups;
using Raffica.Shell.Localization;
using Xunit;

namespace Raffica.Hosting.Tests.Printing;

public sealed class CupsSubmissionTests
{
    private static readonly IReadOnlyList<(string Name, string Value)> NoOptions = [];

    [Fact]
    public async Task ADocumentIsSentInChunksOf64KiBAndFinished()
    {
        var api = new FakeApi();
        using var stream = new MemoryStream(new byte[204_800]);

        var job = await CupsSubmission.SubmitAsync("office", "report.pdf", NoOptions, stream, TestContext.Current.CancellationToken, api);

        Assert.Equal(api.JobId, job);
        Assert.Equal([65_536, 65_536, 65_536, 8_192], api.Writes);
        Assert.Equal(["create", "start", "write", "write", "write", "write", "finish"], api.Calls);
        Assert.Empty(api.Cancelled);
    }

    [Fact]
    public async Task CancellingBeforeTheLastChunkCancelsTheCreatedJob()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var api = new FakeApi();
        api.OnWrite = count =>
        {
            if (count == 2)
            {
                cancel.Cancel();
            }

            return true;
        };
        using var stream = new MemoryStream(new byte[204_800]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CupsSubmission.SubmitAsync("office", "report.pdf", NoOptions, stream, cancel.Token, api));

        Assert.Equal([(("office"), api.JobId)], api.Cancelled);
        Assert.DoesNotContain("finish", api.Calls);
    }

    [Fact]
    public async Task AFailedWriteCancelsTheJobAndThrowsAPrintException()
    {
        var api = new FakeApi { OnWrite = _ => false };
        using var stream = new MemoryStream(new byte[100]);

        var error = await Assert.ThrowsAsync<PrintException>(
            () => CupsSubmission.SubmitAsync("office", "report.pdf", NoOptions, stream, TestContext.Current.CancellationToken, api));

        Assert.Equal(ShellStrings.PrintErrorStart, error.Message);
        Assert.Single(api.Cancelled);
        Assert.DoesNotContain("finish", api.Calls);
    }

    [Fact]
    public async Task AFailedCreateThrowsAPrintExceptionAndCancelsNothing()
    {
        var api = new FakeApi { JobId = 0 };
        using var stream = new MemoryStream(new byte[100]);

        var error = await Assert.ThrowsAsync<PrintException>(
            () => CupsSubmission.SubmitAsync("office", "report.pdf", NoOptions, stream, TestContext.Current.CancellationToken, api));

        Assert.Equal(ShellStrings.PrintErrorStart, error.Message);
        Assert.Empty(api.Cancelled);
    }

    [Fact]
    public async Task AFailedStartOrFinishCancelsTheJob()
    {
        var start = new FakeApi { StartResult = false };
        await Assert.ThrowsAsync<PrintException>(
            () => CupsSubmission.SubmitAsync("office", "t", NoOptions, new MemoryStream(new byte[10]), TestContext.Current.CancellationToken, start));
        Assert.Single(start.Cancelled);

        var finish = new FakeApi { FinishResult = false };
        await Assert.ThrowsAsync<PrintException>(
            () => CupsSubmission.SubmitAsync("office", "t", NoOptions, new MemoryStream(new byte[10]), TestContext.Current.CancellationToken, finish));
        Assert.Single(finish.Cancelled);
    }

    [Fact]
    public async Task NoJobIsCreatedWhenCancelledBeforeTheStart()
    {
        var api = new FakeApi();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CupsSubmission.SubmitAsync("office", "report.pdf", NoOptions, new MemoryStream(new byte[10]), cancel.Token, api));

        Assert.Empty(api.Calls);
    }

    private sealed class FakeApi : ICupsJobApi
    {
        private int _writes;

        public int JobId { get; set; } = 42;

        public bool StartResult { get; set; } = true;

        public bool FinishResult { get; set; } = true;

        public Func<int, bool>? OnWrite { get; set; }

        public List<string> Calls { get; } = [];

        public List<int> Writes { get; } = [];

        public List<(string Printer, int Job)> Cancelled { get; } = [];

        public int CreateJob(string printer, string title, IReadOnlyList<(string Name, string Value)> options)
        {
            Calls.Add("create");
            return JobId;
        }

        public bool StartDocument(string printer, int job, string name)
        {
            Calls.Add("start");
            return StartResult;
        }

        public bool Write(ReadOnlySpan<byte> chunk)
        {
            Calls.Add("write");
            Writes.Add(chunk.Length);
            _writes++;
            return OnWrite?.Invoke(_writes) ?? true;
        }

        public bool Finish(string printer)
        {
            Calls.Add("finish");
            return FinishResult;
        }

        public void Cancel(string printer, int job) => Cancelled.Add((printer, job));
    }
}
