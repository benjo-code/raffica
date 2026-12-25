using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Xunit;

namespace Raffica.Hosting.Tests;

/// <summary>The measurement run every app shares: the lines <c>bench/shell-probe/measure.cs</c> reads, the watchdog, and where a run of one app goes its own way.</summary>
public sealed class MeasurementRunTests : IDisposable
{
    private readonly Window _window = new() { Width = 400, Height = 300 };
    private readonly FakeWindow _measured = new();
    private readonly StringWriter _output = new() { NewLine = "\n" };
    private readonly StringWriter _error = new() { NewLine = "\n" };
    private readonly List<int> _finished = [];

    public void Dispose()
    {
        _output.Dispose();
        _error.Dispose();
    }

    /// <summary>A window with one document of <see cref="Length"/> wheel steps.</summary>
    private sealed class FakeWindow : IMeasuredWindow
    {
        public event Action? FirstPageDrawn;

        public event Action? HandoverArrived;

        public bool HasDocument { get; set; } = true;

        public int Length { get; init; } = 5;

        public int Position { get; private set; }

        public List<double> Notches { get; } = [];

        public List<string> Opened { get; } = [];

        public Exception? OpenError { get; init; }

        /// <summary>What an open waits for.</summary>
        public Task Opening { get; init; } = Task.CompletedTask;

        public bool HasListeners => FirstPageDrawn is not null || HandoverArrived is not null;

        public void DrawFirstPage() => FirstPageDrawn?.Invoke();

        public void ReceiveHandover() => HandoverArrived?.Invoke();

        public Task OpenAsync(string path)
        {
            Opened.Add(path);
            return OpenError is null ? Opening : Task.FromException(OpenError);
        }

        public bool ScrollByWheel(double notches)
        {
            Notches.Add(notches);
            var next = Position - (int)notches;
            if (next < 0 || next > Length)
            {
                return false;
            }

            Position = next;
            return true;
        }
    }

    /// <summary>A window that takes no file of a later launch: it has the members it must have and no more.</summary>
    private sealed class PlainWindow : IMeasuredWindow
    {
        public event Action? FirstPageDrawn;

        public bool HasDocument => true;

        public void DrawFirstPage() => FirstPageDrawn?.Invoke();

        public Task OpenAsync(string path) => Task.CompletedTask;

        public bool ScrollByWheel(double notches) => true;
    }

    /// <summary>A run that does work of its own after the first page, as the typing runs of Raffica Write do.</summary>
    private sealed class OwnRun(Window window, IMeasuredWindow measured, TextWriter output, Action<int> finish) : MeasurementRun(window, measured, output, finish, Timeout.InfiniteTimeSpan)
    {
        public bool FinishedAtTheEnd { get; private set; }

        protected override void AfterFirstPage() => _ = WorkAsync();

        private async Task WorkAsync()
        {
            await AfterTwoFramesAsync();
            Write("own line");
            Finish(Success);
            FinishedAtTheEnd = IsFinished;
        }
    }

    /// <summary>A run whose app finds out that something went wrong.</summary>
    private sealed class FailingRun(Window window, IMeasuredWindow measured, TextWriter output, Action<int> finish, TextWriter error)
        : MeasurementRun(window, measured, output, finish, Timeout.InfiniteTimeSpan, error: error)
    {
        public void Break(string message) => Fail(message);
    }

    private sealed class HookedWriter(Action onLine) : StringWriter
    {
        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            onLine();
        }
    }

    private MeasurementRun Start(MeasurementKind kind, string? secondFile = null, int scrollSteps = MeasurementRun.ScrollSteps)
    {
        _window.Show();
        var run = new MeasurementRun(_window, _measured, _output, _finished.Add, Timeout.InfiniteTimeSpan, scrollSteps, _error);
        run.Start(kind, secondFile);
        return run;
    }

    private string[] Lines => _output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(25, TestContext.Current.CancellationToken);
            Pump();
        }

        Assert.True(condition(), "the condition was not met in time");
    }

    // Time for a line that must not come.
    private static async Task PassAsync()
    {
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Pump();
    }

    [AvaloniaFact]
    public async Task TheStartupLineIsWhatTheMeasureToolReads()
    {
        using var run = Start(MeasurementKind.Startup);
        await PassAsync();
        Assert.Empty(Lines);

        _measured.DrawFirstPage();
        Assert.Empty(Lines);
        await WaitAsync(() => _finished.Count == 1);

        // The first page of a further file writes no second line.
        _measured.DrawFirstPage();
        await PassAsync();

        Assert.Equal("first-page\n", _output.ToString());
        Assert.Equal([MeasurementRun.Success], _finished);
        Assert.Empty(_error.ToString());
        Assert.False(_measured.HasListeners);
    }

    [AvaloniaFact]
    public void TheWatchdogEndsTheRunWithThree()
    {
        var exits = new List<int>();
        using var exited = new ManualResetEventSlim();
        using var run = new MeasurementRun(_window, _measured, _output, _finished.Add, TimeSpan.FromMilliseconds(100), error: _error, exitProcess: code =>
        {
            exits.Add(code);
            exited.Set();
        });
        run.Start(MeasurementKind.Startup, null);

        // The UI thread is blocked here, as in a run that hangs: the watchdog must not need it.
        Assert.True(exited.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Equal([3], exits);
        Assert.Equal(3, MeasurementRun.TimedOut);
        Assert.Equal("error: no result within 0.1 s\n", _error.ToString());
        Assert.Empty(Lines);
    }

    [AvaloniaFact]
    public void TheWatchdogMessageIsInvariant()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            // The timer runs in the culture of the thread that starts the run.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using var exited = new ManualResetEventSlim();
            using var run = new MeasurementRun(_window, _measured, _output, _finished.Add, TimeSpan.FromMilliseconds(250), error: _error, exitProcess: _ => exited.Set());
            run.Start(MeasurementKind.Startup, null);

            Assert.True(exited.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
            Assert.Equal("error: no result within 0.25 s\n", _error.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [AvaloniaFact]
    public async Task ScrollReportsOneLineAfterItsSteps()
    {
        using var run = Start(MeasurementKind.Scroll, scrollSteps: 12);

        _measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        Assert.Equal(2, Lines.Length);
        Assert.Equal("first-page", Lines[0]);
        Assert.Matches(@"^scroll p99-ms=\d+\.\d\d max-ms=\d+\.\d\d$", Lines[1]);
        Assert.Equal([MeasurementRun.Success], _finished);

        // Five steps down, refused at the end and up again, five more, refused at the start and down again: twelve steps that moved.
        double[] expected = [-1, -1, -1, -1, -1, -1, 1, 1, 1, 1, 1, 1, -1, -1];
        Assert.Equal(expected, _measured.Notches);
    }

    [AvaloniaFact]
    public async Task AScrollRunWithoutADocumentFailsInsteadOfWritingAPerfectResult()
    {
        using var run = Start(MeasurementKind.Scroll, scrollSteps: 12);
        _measured.HasDocument = false;

        _measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        Assert.Equal(["first-page"], Lines);
        Assert.Equal([MeasurementRun.Failed], _finished);
        Assert.Equal("error: no document is shown, nothing to scroll\n", _error.ToString());
        Assert.Empty(_measured.Notches);
    }

    [AvaloniaFact]
    public async Task ASecondFileOfALaterLaunchIsTimedFromItsArrival()
    {
        using var run = Start(MeasurementKind.Second);

        // A hand-over before the first page is not the one of the run.
        _measured.ReceiveHandover();
        _measured.DrawFirstPage();
        await WaitAsync(() => Lines.Length == 1);
        _measured.DrawFirstPage();
        await PassAsync();
        Assert.Equal(["first-page"], Lines);
        Assert.Empty(_finished);
        Assert.Empty(_measured.Opened);

        _measured.ReceiveHandover();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        _measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        AssertSecondLine(atLeast: 45);
    }

    [AvaloniaFact]
    public async Task ASecondFileOfTheCommandLineIsOpenedByTheRun()
    {
        using var run = Start(MeasurementKind.Second, "second.csv");
        Assert.Empty(_measured.Opened);

        _measured.DrawFirstPage();
        await WaitAsync(() => _measured.Opened.Count == 1);
        Assert.Equal(["second.csv"], _measured.Opened);
        Assert.Equal(["first-page"], Lines);
        Assert.Empty(_finished);

        await Task.Delay(50, TestContext.Current.CancellationToken);
        _measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        AssertSecondLine(atLeast: 45);
        Assert.Single(_measured.Opened);
    }

    private void AssertSecondLine(double atLeast)
    {
        Assert.Equal(2, Lines.Length);
        Assert.Matches(@"^second-page ms=\d+\.\d\d$", Lines[1]);
        Assert.True(double.Parse(Lines[1]["second-page ms=".Length..], CultureInfo.InvariantCulture) >= atLeast, Lines[1]);
        Assert.Equal([MeasurementRun.Success], _finished);
    }

    [AvaloniaFact]
    public async Task ASecondFileThatCannotBeOpenedFailsWithoutItsNameOrMessage()
    {
        var measured = new FakeWindow { OpenError = new InvalidOperationException("cell text") };
        _window.Show();
        using var run = new MeasurementRun(_window, measured, _output, _finished.Add, Timeout.InfiniteTimeSpan, error: _error);
        run.Start(MeasurementKind.Second, "second.csv");

        measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        Assert.Equal([MeasurementRun.Failed], _finished);
        Assert.Equal("error: the second file could not be opened (InvalidOperationException)\n", _error.ToString());
    }

    [AvaloniaFact]
    public async Task APageCountsTwoFramesAfterItWasDrawn()
    {
        _window.Show();
        var frames = 0;
        var framesAtTheLine = -1;
        using var output = new HookedWriter(() => framesAtTheLine = frames);
        using var run = new MeasurementRun(_window, _measured, output, _finished.Add, Timeout.InfiniteTimeSpan, error: _error);
        run.Start(MeasurementKind.Startup, null);
        await PassAsync();

        // Asked for in the same turn and ahead of the run, so each frame is counted before the run sees it.
        _window.RequestAnimationFrame(Count);
        _measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);
        Assert.Equal(2, framesAtTheLine);

        void Count(TimeSpan time)
        {
            frames++;
            _window.RequestAnimationFrame(Count);
        }
    }

    [AvaloniaFact]
    public async Task AFinishedRunStopsItsWatchdog()
    {
        var exits = new List<int>();
        _window.Show();
        using var run = new MeasurementRun(_window, _measured, _output, _finished.Add, TimeSpan.FromSeconds(3), error: _error, exitProcess: exits.Add);
        run.Start(MeasurementKind.Startup, null);
        _measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        await Task.Delay(3300, TestContext.Current.CancellationToken);
        Assert.Empty(exits);
        Assert.Empty(_error.ToString());
    }

    [AvaloniaFact]
    public async Task NothingIsWrittenAfterTheEnd()
    {
        var opened = new TaskCompletionSource();
        var measured = new FakeWindow { Opening = opened.Task };
        _window.Show();
        using var run = new FailingRun(_window, measured, _output, _finished.Add, _error);
        run.Start(MeasurementKind.Second, "second.csv");
        measured.DrawFirstPage();
        await WaitAsync(() => measured.Opened.Count == 1);

        run.Break("first");
        run.Break("second");
        opened.SetException(new InvalidOperationException());
        await PassAsync();

        Assert.Equal([MeasurementRun.Failed], _finished);
        Assert.Equal("error: first\n", _error.ToString());
        Assert.Equal(["first-page"], Lines);
    }

    [AvaloniaTheory]
    [InlineData(MeasurementKind.Scroll)]
    [InlineData(MeasurementKind.Memory)]
    public async Task ARunThatFailedOnItsWayWritesNoFigure(object kind)
    {
        _window.Show();
        using var run = new FailingRun(_window, _measured, _output, _finished.Add, _error);
        run.Start((MeasurementKind)kind, null);
        _measured.DrawFirstPage();
        await WaitAsync(() => Lines.Length == 1);
        run.Break("lost");
        var notches = _measured.Notches.Count;

        await Task.Delay(2300, TestContext.Current.CancellationToken);
        Pump();
        Assert.Equal(["first-page"], Lines);
        Assert.Equal([MeasurementRun.Failed], _finished);
        Assert.Equal(notches, _measured.Notches.Count);
    }

    [AvaloniaFact]
    public async Task ADocumentThatNeverScrollsFailsInsteadOfWritingAPerfectResult()
    {
        var measured = new FakeWindow { Length = 0 };
        _window.Show();
        using var run = new MeasurementRun(_window, measured, _output, _finished.Add, Timeout.InfiniteTimeSpan, 12, _error);
        run.Start(MeasurementKind.Scroll, null);
        measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        Assert.Equal(["first-page"], Lines);
        Assert.Equal([MeasurementRun.Failed], _finished);
        Assert.Equal("error: the document is too short to scroll\n", _error.ToString());
    }

    [AvaloniaFact]
    public async Task AWindowThatTakesNoHandoverCanBeMeasured()
    {
        var measured = new PlainWindow();
        _window.Show();
        using var run = new MeasurementRun(_window, measured, _output, _finished.Add, Timeout.InfiniteTimeSpan);
        run.Start(MeasurementKind.Startup, null);

        measured.DrawFirstPage();
        await WaitAsync(() => _finished.Count == 1);

        Assert.Equal(["first-page"], Lines);
    }

    [AvaloniaFact]
    public async Task ARunOfAnAppGoesOnAfterTheFirstPage()
    {
        _window.Show();
        using var run = new OwnRun(_window, _measured, _output, _finished.Add);
        run.Start(MeasurementKind.Startup, null);

        _measured.DrawFirstPage();
        await WaitAsync(() => run.FinishedAtTheEnd);

        Assert.Equal(["first-page", "own line"], Lines);
        Assert.Equal([MeasurementRun.Success], _finished);
    }

    [AvaloniaTheory]
    [InlineData("--measure-startup", MeasurementKind.Startup)]
    [InlineData("--measure-second", MeasurementKind.Second)]
    [InlineData("--measure-scroll", MeasurementKind.Scroll)]
    [InlineData("--measure-memory", MeasurementKind.Memory)]
    [InlineData("--measure-typing", MeasurementKind.Startup)]
    [InlineData(null, MeasurementKind.Startup)]
    public void TheSwitchNamesTheKind(string? measureSwitch, object kind) => Assert.Equal(kind, MeasurementRun.KindOf(measureSwitch));
}
