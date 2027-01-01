using System.Diagnostics;
using System.Globalization;
using Raffica.Hosting;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;

namespace Raffica.Sheets;

/// <summary>
/// The measurement switches of the Sheets app. <c>--measure-startup</c>, <c>--measure-second</c> and <c>--measure-memory</c> are the runs every app has, with the lines and exit codes of
/// <see cref="MeasurementRun"/>; <c>--measure-second</c> writes <c>second-cells ms=...</c> too, the time to the end of the painting that first showed cells of the second file, without the two
/// animation frames <c>second-page</c> ends with. The first page is the first picture with cells of the file, so Start, an empty grid and the word that a sheet is loading are none; the second file is one that a
/// second launch hands over; the memory is that of a file that was read to its end. <c>--measure-scroll</c> and <c>--measure-jump</c> tell what a frame of the grid costs (see
/// <c>Measurement.Grid.cs</c>), <c>--measure-edit</c> and <c>--measure-edit-early</c> what an entry costs (<c>Measurement.Edit.cs</c>), and
/// <c>--measure-work</c> how long the user waits for what takes long, and for a key meanwhile (<c>Measurement.Work.cs</c>). A file that does not open or cannot be read to its end ends the run with <see cref="MeasurementRun.Failed"/>; a sheet without cells has no first page, and the
/// watchdog ends the run. A normal run makes none of this.
/// </summary>
internal sealed partial class Measurement : MeasurementRun
{
    private const string ScrollSwitch = "--measure-scroll";
    private const string JumpSwitch = "--measure-jump";

    private readonly SheetsOptions _options;
    private readonly SheetsWindow _window;
    private readonly int _scrollSteps;

    /// <param name="options">The command line.</param>
    /// <param name="window">The window of the run, not yet shown.</param>
    /// <param name="output">Where the result lines go.</param>
    /// <param name="finish">Ends the app with the exit code.</param>
    /// <param name="timeout">How long the run may take; null: what the switch needs (<see cref="TimeoutOf"/>); <see cref="Timeout.InfiniteTimeSpan"/>: no watchdog (tests).</param>
    /// <param name="scrollSteps">The number of wheel steps of the scroll run (tests use fewer).</param>
    /// <param name="error">Where the error messages go (null: the standard error of the app).</param>
    public Measurement(SheetsOptions options, SheetsWindow window, TextWriter output, Action<int> finish, TimeSpan? timeout = null, int scrollSteps = ScrollSteps, TextWriter? error = null)
        : base(window, new MeasuredWindow(window), output, finish, timeout ?? TimeoutOf(options), scrollSteps, error)
    {
        _options = options;
        _window = window;
        _scrollSteps = scrollSteps;
    }

    /// <summary>How long a run may take: 30 s for the first page alone, 150 s for one that waits for a large file.</summary>
    internal static TimeSpan TimeoutOf(SheetsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return TimeSpan.FromSeconds(options.MeasureSwitch == "--measure-startup" ? 30 : 150);
    }

    /// <summary>The line <c>second-cells ms=...</c>.</summary>
    internal static string SecondCellsLine(double milliseconds) => string.Create(CultureInfo.InvariantCulture, $"second-cells ms={milliseconds:0.00}");

    /// <summary>Starts the run the command line asks for.</summary>
    public void Start()
    {
        _window.FileFailed += OnFileFailed;
        var kind = KindOf(_options.MeasureSwitch);
        if (kind == MeasurementKind.Second)
        {
            _window.Workspace.Selected += OnOpenFileSelected;
        }

        Start(kind, secondFile: null);
    }

    public override void Dispose()
    {
        _window.FileFailed -= OnFileFailed;
        _window.Workspace.Selected -= OnOpenFileSelected;
        _step?.Dispose();
        _keys?.Dispose();
        _ = _editedCells?.FrameMeasured = null;
        base.Dispose();
    }

    protected override void AfterFirstPage()
    {
        switch (_options.MeasureSwitch)
        {
            case ScrollSwitch:
                ScrollOnceThereAreRows();
                break;
            case JumpSwitch:
                OnceAllIsRead(StartJumps);
                break;
            case EditSwitch:
                OnceAllIsRead(_ => StartEdits());
                break;
            case EarlyEditSwitch:
                StartEdits();
                break;
            case WorkSwitch:
                OnceAllIsRead(_ => StartWork());
                break;
            case "--measure-memory":
                OnceAllIsRead(_ => base.AfterFirstPage());
                break;
            default:
                base.AfterFirstPage();
                break;
        }
    }

    protected override void AfterSecondPage(long from)
    {
        if (_window.Workspace.Active is { } tab)
        {
            Write(SecondCellsLine(Stopwatch.GetElapsedTime(from, tab.View.Cells.CellsDrawnAt).TotalMilliseconds));
        }
    }

    // Only the reason: the file has a name, and a message could hold what is in it.
    private void OnFileFailed(OpenError error) => Fail($"the file could not be opened ({error})");

    // A file that is open already is shown again and draws no first page, so a run that waits for the one of a second file would wait until its watchdog.
    private void OnOpenFileSelected() => Fail("the second file is open already");

    // Every sheet is there, the last one is on its way to the screen or on it, and the worker has nothing left to do. A sheet that cannot be read ends the run (OnFileFailed).
    private void OnceAllIsRead(Action<GridView> run)
    {
        if (IsFinished)
        {
            return;
        }

        if (_window.Workspace.Active is not { } tab)
        {
            Fail("no document is shown");
        }
        else if (!tab.IsReading && tab.Session.HasReadAll && tab.Session.IsIdle)
        {
            run(tab.View.Cells);
        }
        else
        {
            _window.RequestAnimationFrame(_ => OnceAllIsRead(run));
        }
    }

    /// <summary>The window as the run sees it.</summary>
    private sealed class MeasuredWindow(SheetsWindow window) : IMeasuredWindow
    {
        public event Action? FirstPageDrawn
        {
            add => window.FirstCellsDrawn += value;
            remove => window.FirstCellsDrawn -= value;
        }

        public event Action? HandoverArrived
        {
            add => window.HandoverArrived += value;
            remove => window.HandoverArrived -= value;
        }

        public bool HasDocument => window.Workspace.Active is not null;

        // The second file always comes from a later launch.
        public Task OpenAsync(string path) => throw new NotSupportedException();

        public bool ScrollByWheel(double notches) => window.Workspace.Active?.View.Cells.ScrollByWheel(notches) == true;
    }
}
