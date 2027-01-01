using System.Diagnostics;
using System.Globalization;
using Raffica.Hosting.Recovery;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;
using Raffica.Sheets.Tests.Support;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Documents;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.SheetsApp.Tests.Recovery;

/// <summary>
/// Another process edits a workbook with the real session, autosave and store, and is killed. What it leaves is opened as the next start does it and compared with a workbook in which
/// this process made the same edits. Nothing is skipped: without that program the tests fail and say how to build it.
/// </summary>
public sealed class KilledProcessTests : IDisposable
{
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(60);
    private readonly TempFolder _folder = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RecoveryStore Store => new(Path.Combine(_folder.Path, "recovery"), ".xlsx");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task RecoveryAfterAKilledProcessRestoresTheWorkbook()
    {
        const int Steps = 43;
        using var harness = Harness.Start(Store.Folder, steps: Steps, stepMs: 5, intervalMs: 40);
        await harness.UntilAsync(line => line == $"COPY {Steps}");
        harness.Kill();
        var entry = Assert.Single(Store.List().Entries);
        Assert.Equal((harness.Id, false), (entry.OwnerProcessId, RecoveryLiveness.IsLive(entry, Environment.ProcessId, new SystemProcessProbe())));

        using var twin = await WorkbookSession.NewAsync("Sheet1", letter: false, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25));
        await StepAsync(twin, 1, Steps);
        using var expected = await RestoredAsync(await CopyOfAsync(twin));
        using var restored = await RestoredAsync(Store.CopyPathOf(entry.Id));
        Assert.Empty(WorkbookComparer.Differences(expected.Workbook, restored.Workbook));

        // The comparison is worth something only when the edits are there: the last number, a text that ten rows were inserted above, and a formula that was moved with what it reads.
        var sheet = restored.Workbook.Sheets[0];
        Assert.Equal((41, "step 2"), (Get(sheet, "D1").Number, Get(sheet, "B13").Text));
        Assert.Equal("SUM(D1:D13)+3", sheet.Formulas.TextAt(sheet.Cells.Formula(13, 4), new CellRef(13, 4)));
        Assert.Equal(44, Get(sheet, "E14").Number);
    }

    // The kill comes while a copy of a large workbook is being written, early and late: the one before it is there, or the new one.
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(60)]
    [InlineData(150)]
    public async Task AKillDuringACopyLeavesAWholeOne(int afterMs)
    {
        var file = Path.Combine(_folder.Path, "large.xlsx");
        await File.WriteAllBytesAsync(file, SampleFiles.Workbook(60_000, 60_000), Token);
        using var harness = Harness.Start(Store.Folder, steps: 1_000, stepMs: 20, intervalMs: 50, file);
        await harness.UntilAsync(static line => line.StartsWith("COPY ", StringComparison.Ordinal));
        var writes = harness.Count("WRITING");
        await harness.UntilAsync(_ => harness.Count("WRITING") > writes);
        await Task.Delay(afterMs, Token);
        harness.Kill();
        var entry = Assert.Single(Store.List().Entries);
        using var restored = await RestoredAsync(Store.CopyPathOf(entry.Id));
        var marked = (int)Get(restored.Workbook.Sheets[0], "D1").Number;
        Assert.True(marked + 3 >= harness.LastCopy, $"the copy of step {harness.LastCopy} was printed, and the file has step {marked}");

        // It is the workbook as it was behind one of the steps, to the last cell of the last sheet.
        using var twin = await WorkbookSession.OpenAsync(file, isCsv: false, null, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), Token);
        twin.ReleaseRead();
        await UntilIdleAsync(twin);
        await StepAsync(twin, 1, marked);
        IReadOnlyList<string> differences = [];
        for (var step = marked; step < marked + 4; step++)
        {
            if (step > marked)
            {
                await StepAsync(twin, step, step);
            }

            using var expected = await RestoredAsync(await CopyOfAsync(twin));
            differences = WorkbookComparer.Differences(expected.Workbook, restored.Workbook);
            if (differences.Count == 0)
            {
                Assert.Equal(60_000, Get(restored.Workbook.Sheets[1], "A60000").Number);
                return;
            }
        }

        Assert.Empty(differences);
    }

    private static CellValue Get(Worksheet sheet, string cell) => sheet.Cells.Get(SheetKit.Cell(cell).Row, SheetKit.Cell(cell).Col);

    private static async Task StepAsync(WorkbookSession session, int from, int to)
    {
        for (var step = from; step <= to; step++)
        {
            var number = step;
            Assert.Equal(EditRefusal.None, (await session.EditAsync(Nth(0), editor => RecoverySteps.Do(editor, number)).WaitAsync(s_patience, Token)).Outcome.Refusal);
        }
    }

    private async Task<string> CopyOfAsync(WorkbookSession session)
    {
        await UntilIdleAsync(session);
        var path = Path.Combine(_folder.Path, Guid.NewGuid().ToString("N") + ".xlsx");
        Assert.Null((await session.WriteCopyAsync(path, Token).WaitAsync(s_patience, Token)).Skipped);
        return path;
    }

    // As the app opens a copy. Written again once it is calculated, because the process can have been killed before its formulas were.
    private async Task<XlsxFile> RestoredAsync(string copy)
    {
        using var session = await WorkbookSession.RestoreAsync(copy, CultureInfo.InvariantCulture, new DateOnly(2026, 12, 25), Token);
        session.ReleaseRead();
        await UntilIdleAsync(session);
        Assert.Equal((null, 0), (session.Failure, session.Faults));
        var file = XlsxFile.Open(await CopyOfAsync(session));
        file.ReadAll(Token);
        return file;
    }

    private static async Task UntilIdleAsync(WorkbookSession session)
    {
        var from = Stopwatch.GetTimestamp();
        while (!session.IsIdle)
        {
            Assert.True(Stopwatch.GetElapsedTime(from) < s_patience, "the worker has something to do for ever");
            await Task.Delay(1, Token);
        }
    }

    /// <summary>The other process, and what it printed.</summary>
    private sealed class Harness : IDisposable
    {
        private readonly Process _process;
        private readonly List<string> _lines = [];

        private Harness(Process process) => _process = process;

        public int Id => _process.Id;

        /// <summary>The steps of the last copy that was said to be done.</summary>
        public int LastCopy => Lines().Where(static line => line.StartsWith("COPY ", StringComparison.Ordinal)).Select(static line => int.Parse(line[5..], CultureInfo.InvariantCulture)).LastOrDefault();

        public static Harness Start(string folder, int steps, int stepMs, int intervalMs, string? file = null)
        {
            // The same configuration and framework as those of this assembly.
            var output = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
            const string Name = "Raffica.Sheets.RecoveryHarness";
            var program = Path.Combine(TestData.Root, "tests", Name, "bin", output.Parent!.Name, output.Name, Name + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
            Assert.True(File.Exists(program), $"{program} is not there. Run `dotnet build Raffica.slnx -c Release` first.");
            string[] numbers = [.. new[] { steps, stepMs, intervalMs }.Select(static n => n.ToString(CultureInfo.InvariantCulture))];
            var start = new ProcessStartInfo(program, ["--folder", folder, "--steps", numbers[0], "--step-ms", numbers[1], "--interval-ms", numbers[2], .. file is null ? [] : new[] { "--file", file }])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            var harness = new Harness(new Process { StartInfo = start });
            harness._process.OutputDataReceived += harness.Hear;
            harness._process.ErrorDataReceived += harness.Hear;
            harness._process.Start();
            harness._process.BeginOutputReadLine();
            harness._process.BeginErrorReadLine();
            return harness;
        }

        public int Count(string line) => Lines().Count(l => l == line);

        /// <summary>Ends when a line like this was printed.</summary>
        public async Task UntilAsync(Func<string, bool> isIt)
        {
            var from = Stopwatch.GetTimestamp();
            while (!Lines().Any(isIt))
            {
                Assert.True(Stopwatch.GetElapsedTime(from) < s_patience && !_process.HasExited, $"The line did not come. What came:\n{string.Join('\n', Lines().TakeLast(20))}");
                await Task.Delay(1, Token);
            }
        }

        /// <summary>Ends when the process is gone and all it printed was read.</summary>
        public void Kill()
        {
            _process.Kill();
            Assert.True(_process.WaitForExit(s_patience));
            _process.WaitForExit();
        }

        public void Dispose()
        {
            if (!_process.HasExited)
            {
                Kill();
            }

            _process.Dispose();
        }

        private void Hear(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is { } line)
            {
                lock (_lines)
                {
                    _lines.Add(line);
                }
            }
        }

        private List<string> Lines()
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }
}
