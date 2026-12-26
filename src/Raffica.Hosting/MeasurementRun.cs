using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Raffica.Hosting;

/// <summary>What a <see cref="MeasurementRun"/> measures.</summary>
internal enum MeasurementKind
{
    /// <summary><c>--measure-startup</c>: the first page and nothing more. A run that goes on in its own way (<see cref="MeasurementRun.AfterFirstPage"/>) has this kind too.</summary>
    Startup,

    /// <summary><c>--measure-second</c>: also the time to the first page of a second file.</summary>
    Second,

    /// <summary><c>--measure-scroll</c>: also the gaps between the frames while the document scrolls.</summary>
    Scroll,

    /// <summary><c>--measure-memory</c>: also the memory two seconds after the first page.</summary>
    Memory,
}

/// <summary>What a <see cref="MeasurementRun"/> needs of the window it measures. Everything is called and raised on the UI thread.</summary>
internal interface IMeasuredWindow
{
    /// <summary>Raised for every opened file when its first page is drawn; the app says what that means. The second one ends a <see cref="MeasurementKind.Second"/> run.</summary>
    event Action? FirstPageDrawn;

    /// <summary>
    /// Raised when the files of a later launch arrive, before anything is checked or opened: the start of the time of a second file that the run does not open itself. A window that
    /// raises nothing here is measured with a second file of its own command line.
    /// </summary>
    event Action? HandoverArrived
    {
        add { }
        remove { }
    }

    /// <summary>True while a document is shown. A scroll run without one fails: a line of zeros would pass for a perfect result.</summary>
    bool HasDocument { get; }

    /// <summary>
    /// Opens the second file of a <see cref="MeasurementKind.Second"/> run that was given one. It must throw when no tab was made for the file (it is missing, damaged, refused or open already):
    /// no first page comes then, and the run would wait for it until its watchdog. The message of the exception is never shown.
    /// </summary>
    Task OpenAsync(string path);

    /// <summary>Scrolls the document by wheel notches (positive is up). False at the end, where nothing moves: the run turns round.</summary>
    bool ScrollByWheel(double notches);
}

/// <summary>
/// The measurement switches every app has, with the protocol of <c>bench/shell-probe/measure.cs</c>. Every run writes <c>first-page</c> in the second animation frame after the window
/// raised its first <see cref="IMeasuredWindow.FirstPageDrawn"/> (the page was drawn once and the frame after it was presented). Then, by <see cref="MeasurementKind"/>:
/// <c>Startup</c> ends; <c>Memory</c> writes <c>memory-bytes &lt;n&gt;</c> two seconds later (private bytes on Windows, working set elsewhere); <c>Scroll</c> takes 600 wheel steps, one per
/// animation frame, and writes <c>scroll p99-ms=... max-ms=...</c> from the gaps between the frame callbacks; <c>Second</c> writes <c>second-page ms=...</c>, measured in this process from
/// the arrival of a file that a second launch hands over (or, with a second file given to <see cref="Start"/>, from the moment the run opens it) to the second animation frame after the
/// first page of that file. Every line uses the invariant culture and ASCII keys (they are not localized). A run that does not finish ends the process with exit code 3 after 30 s (the message
/// names the real timeout); a scroll run with no document, or with one that never scrolls, ends with exit code 1. An app derives from this class for runs of its own. A normal run of an app makes none of this.
/// </summary>
/// <param name="window">The window of the run: its animation frames are the clock of the run.</param>
/// <param name="measured">What the run needs of the app.</param>
/// <param name="output">Where the result lines go (the standard output of the app; tests give their own).</param>
/// <param name="finish">Ends the run with the exit code once it is complete.</param>
/// <param name="timeout">How long the run may take before the process ends with exit code 3; null: 30 s; <see cref="Timeout.InfiniteTimeSpan"/>: no watchdog (tests).</param>
/// <param name="scrollSteps">The number of wheel steps of the scroll run (tests use fewer).</param>
/// <param name="error">Where the error messages go (null: the standard error of the app; tests give their own).</param>
/// <param name="exitProcess">What the watchdog calls to end the process (null: <see cref="Environment.Exit(int)"/>; tests record the code).</param>
internal class MeasurementRun(Window window, IMeasuredWindow measured, TextWriter output, Action<int> finish, TimeSpan? timeout = null, int scrollSteps = MeasurementRun.ScrollSteps, TextWriter? error = null, Action<int>? exitProcess = null) : IDisposable
{
    public const int Success = 0;

    /// <summary>The run could not measure what it was asked to (for example, no document to scroll).</summary>
    public const int Failed = 1;
    public const int TimedOut = 3;

    /// <summary>The number of wheel steps of the scroll run.</summary>
    public const int ScrollSteps = 600;

    private static readonly TimeSpan s_defaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_memoryDelay = TimeSpan.FromSeconds(2);

    private readonly Window _window = window ?? throw new ArgumentNullException(nameof(window));
    private readonly IMeasuredWindow _measured = measured ?? throw new ArgumentNullException(nameof(measured));
    private readonly TextWriter _output = output ?? throw new ArgumentNullException(nameof(output));
    private readonly Action<int> _finish = finish ?? throw new ArgumentNullException(nameof(finish));
    private readonly TimeSpan _timeout = timeout ?? s_defaultTimeout;
    private readonly int _scrollSteps = scrollSteps;
    private readonly Action<int> _exitProcess = exitProcess ?? Environment.Exit;
    private readonly List<double> _gaps = [];
    private MeasurementKind _kind;
    private string? _secondFile;
    private Timer? _watchdog;
    private bool _firstPageSeen;
    private bool _firstPageWritten;
    private long _secondFrom;
    private bool _secondPending;
    private long _lastFrame;
    private int _steps;
    private bool _hasScrolled;
    private double _direction = -1;

    /// <summary>Where the error messages go. They never hold text of a document or a path.</summary>
    protected TextWriter Error { get; } = error ?? Console.Error;

    /// <summary>True once the run has ended: whatever an app still has under way stops.</summary>
    protected bool IsFinished { get; private set; }

    /// <summary>The kind a measurement switch asks for; <see cref="MeasurementKind.Startup"/> for every switch that is not one of the common four.</summary>
    public static MeasurementKind KindOf(string? measureSwitch) => measureSwitch switch
    {
        "--measure-second" => MeasurementKind.Second,
        "--measure-scroll" => MeasurementKind.Scroll,
        "--measure-memory" => MeasurementKind.Memory,
        _ => MeasurementKind.Startup,
    };

    /// <summary>The line <c>scroll p99-ms=... max-ms=...</c> for the gaps between animation frames in milliseconds (nearest-rank 99th percentile).</summary>
    public static string ScrollLine(IReadOnlyList<double> gaps)
    {
        var sorted = gaps.Order().ToArray();
        var p99 = sorted[(int)Math.Ceiling(0.99 * sorted.Length) - 1];
        return string.Create(CultureInfo.InvariantCulture, $"scroll p99-ms={p99:0.00} max-ms={sorted[^1]:0.00}");
    }

    /// <summary>The line <c>second-page ms=...</c>.</summary>
    public static string SecondLine(double milliseconds) => string.Create(CultureInfo.InvariantCulture, $"second-page ms={milliseconds:0.00}");

    /// <summary>The line <c>memory-bytes &lt;n&gt;</c>.</summary>
    public static string MemoryLine(long bytes) => string.Create(CultureInfo.InvariantCulture, $"memory-bytes {bytes}");

    /// <summary>Starts the watchdog and listens for the first page.</summary>
    /// <param name="kind">What is measured.</param>
    /// <param name="secondFile">The file a <see cref="MeasurementKind.Second"/> run opens itself after the first page; null: it waits for the file of a later launch.</param>
    public void Start(MeasurementKind kind, string? secondFile)
    {
        _kind = kind;
        _secondFile = secondFile;
        if (_timeout != Timeout.InfiniteTimeSpan)
        {
            // A hanging UI thread cannot post a timeout, so the watchdog lives on a timer thread.
            _watchdog = new Timer(
                _ =>
                {
                    Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"error: no result within {_timeout.TotalSeconds:0.##} s"));
                    _exitProcess(TimedOut);
                },
                null,
                _timeout,
                Timeout.InfiniteTimeSpan);
        }

        _measured.FirstPageDrawn += OnFirstPageDrawn;
        _measured.HandoverArrived += OnHandoverArrived;
    }

    public virtual void Dispose()
    {
        _watchdog?.Dispose();
        _measured.FirstPageDrawn -= OnFirstPageDrawn;
        _measured.HandoverArrived -= OnHandoverArrived;
    }

    /// <summary>What the run does once <c>first-page</c> is written (in the same animation frame). An app overrides it for the switches only it has.</summary>
    protected virtual void AfterFirstPage()
    {
        switch (_kind)
        {
            case MeasurementKind.Memory:
                DispatcherTimer.RunOnce(WriteMemory, s_memoryDelay);
                break;
            case MeasurementKind.Scroll:
                _lastFrame = 0;
                _window.RequestAnimationFrame(_ => ScrollFrame());
                break;
            case MeasurementKind.Second:
                // Without a file of its own the run stays open for the one of the second launch.
                if (_secondFile is { } path)
                {
                    _ = OpenSecondAsync(path);
                }

                break;
            default:
                Finish(Success);
                break;
        }
    }

    /// <summary>Called when <c>second-page</c> is written, before the run ends. An app overrides it for a line that only it has.</summary>
    /// <param name="from">The start of the time of the second file, as <see cref="Stopwatch.GetTimestamp"/> gives it.</param>
    internal static Action? MemoryWritten;

    protected virtual void AfterSecondPage(long from)
    {
    }

    /// <summary>Writes a result line; nothing once the run has ended.</summary>
    protected void Write(string line)
    {
        if (IsFinished)
        {
            return;
        }

        _output.WriteLine(line);
        _output.Flush();
    }

    /// <summary>Ends the run with the exit code; only the first call counts.</summary>
    protected void Finish(int code)
    {
        if (IsFinished)
        {
            return;
        }

        IsFinished = true;
        Dispose();
        _finish(code);
    }

    /// <summary>Ends the run with a line on the error output and <see cref="Failed"/>; nothing once the run has ended. The message never holds a path or a text of the document.</summary>
    protected void Fail(string message)
    {
        if (!IsFinished)
        {
            Error.WriteLine($"error: {message}");
            Finish(Failed);
        }
    }

    /// <summary>
    /// Completes in the second animation frame from now: what was drawn before is on the screen. For the work of an app between its measurements; the times of this class are taken in
    /// the frame callback itself, because an await may cost a turn of the dispatcher.
    /// </summary>
    protected Task AfterTwoFramesAsync()
    {
        var reached = new TaskCompletionSource();
        AfterTwoFrames(reached.SetResult);
        return reached.Task;
    }

    private void AfterTwoFrames(Action action) =>
        _window.RequestAnimationFrame(_ => _window.RequestAnimationFrame(_ => action()));

    private void OnHandoverArrived()
    {
        if (_kind == MeasurementKind.Second && _firstPageWritten && !_secondPending)
        {
            StartSecond();
        }
    }

    private void StartSecond()
    {
        _secondFrom = Stopwatch.GetTimestamp();
        _secondPending = true;
    }

    private async Task OpenSecondAsync(string path)
    {
        StartSecond();
        try
        {
            await _measured.OpenAsync(path);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Only the type: the message of an exception may name a path or a value of the document.
            Fail($"the second file could not be opened ({ex.GetType().Name})");
        }
    }

    private void OnFirstPageDrawn()
    {
        if (!_firstPageSeen)
        {
            _firstPageSeen = true;
            AfterTwoFrames(OnFirstPage);
        }
        else if (_secondPending)
        {
            _secondPending = false;
            var from = _secondFrom;
            AfterTwoFrames(() =>
            {
                Write(SecondLine(Stopwatch.GetElapsedTime(from).TotalMilliseconds));
                AfterSecondPage(from);
                Finish(Success);
            });
        }
    }

    private void OnFirstPage()
    {
        if (_firstPageWritten || IsFinished)
        {
            return;
        }

        _firstPageWritten = true;
        Write("first-page");
        AfterFirstPage();
    }

    private void WriteMemory()
    {
        if (IsFinished)
        {
            return;
        }

        using var process = Process.GetCurrentProcess();
        process.Refresh();
        Write(MemoryLine(OperatingSystem.IsWindows() ? process.PrivateMemorySize64 : process.WorkingSet64));
        MemoryWritten?.Invoke();
        Finish(Success);
    }

    /// <summary>One animation frame of the scroll run: the gap to the frame before, then one wheel step (down; at the end of the file, up again).</summary>
    private void ScrollFrame()
    {
        if (IsFinished)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (_lastFrame != 0)
        {
            _gaps.Add(Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds);
        }

        _lastFrame = now;
        if (!_measured.HasDocument)
        {
            // Nothing to scroll: a line of zeros would pass for a perfect result.
            Fail("no document is shown, nothing to scroll");
            return;
        }

        if (_steps >= _scrollSteps)
        {
            if (!_hasScrolled)
            {
                // The same: frames of a picture that never moves.
                Fail("the document is too short to scroll");
                return;
            }

            Write(_gaps.Count > 0 ? ScrollLine(_gaps) : ScrollLine([0]));
            Finish(Success);
            return;
        }

        var isMoved = _measured.ScrollByWheel(_direction);
        if (!isMoved)
        {
            _direction = -_direction;
            isMoved = _measured.ScrollByWheel(_direction);
        }

        _hasScrolled |= isMoved;
        _steps++;
        _window.RequestAnimationFrame(_ => ScrollFrame());
    }
}
