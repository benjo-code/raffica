using Raffica.Hosting;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;

namespace Raffica.Sheets;

/// <summary>
/// The measurement switches of the Sheets app: <c>--measure-startup</c>, <c>--measure-second &lt;file&gt;</c>, <c>--measure-scroll</c> and <c>--measure-memory</c>, with the lines and exit codes of
/// <see cref="MeasurementRun"/>. The first page is the first picture with cells of the file, so Start, an empty grid and the word that a sheet is loading are none. The run opens the second file
/// itself. A file that does not open ends it with <see cref="MeasurementRun.Failed"/>; a sheet without cells has no first page, and the watchdog ends the run. A normal run makes none of this.
/// </summary>
internal sealed class Measurement : MeasurementRun
{
    private readonly SheetsOptions _options;
    private readonly SheetsWindow _window;
    private readonly double _scroll;

    /// <param name="options">The command line.</param>
    /// <param name="window">The window of the run, not yet shown.</param>
    /// <param name="output">Where the result lines go.</param>
    /// <param name="finish">Ends the app with the exit code.</param>
    /// <param name="timeout">How long the run may take; null: 30 s; <see cref="Timeout.InfiniteTimeSpan"/>: no watchdog (tests).</param>
    /// <param name="scrollSteps">The number of wheel steps of the scroll run (tests use fewer).</param>
    /// <param name="error">Where the error messages go (null: the standard error of the app).</param>
    public Measurement(SheetsOptions options, SheetsWindow window, TextWriter output, Action<int> finish, TimeSpan? timeout = null, int scrollSteps = ScrollSteps, TextWriter? error = null)
        : base(window, new MeasuredWindow(window), output, finish, timeout, scrollSteps, error)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _window = window;
        _scroll = GridView.ScrollOf(scrollSteps);
    }

    /// <summary>Starts the run the command line asks for.</summary>
    public void Start()
    {
        _window.FileFailed += OnFileFailed;
        Start(KindOf(_options.MeasureSwitch), _options.SecondFile);
    }

    public override void Dispose()
    {
        _window.FileFailed -= OnFileFailed;
        base.Dispose();
    }

    protected override void AfterFirstPage()
    {
        if (KindOf(_options.MeasureSwitch) == MeasurementKind.Scroll)
        {
            ScrollOnceThereAreRows();
        }
        else
        {
            base.AfterFirstPage();
        }
    }

    // Only the reason: the file has a name, and a message could hold what is in it.
    private void OnFileFailed(OpenError error) => Fail($"the file could not be opened ({error})");

    // Every step is to go down over cells. The first rows are too few for that, so the run waits for as many as it needs; the rest of the file is still read while it scrolls.
    private void ScrollOnceThereAreRows()
    {
        if (IsFinished)
        {
            return;
        }

        if (_window.Workspace.Active is not { } tab || tab.View.Cells.ScrollRoomBelow >= _scroll)
        {
            base.AfterFirstPage();
        }
        else if (tab.View.Cells.Scene?.Sheet.IsComplete == false)
        {
            _window.RequestAnimationFrame(_ => ScrollOnceThereAreRows());
        }
        else
        {
            Fail("the sheet has too few rows to scroll through");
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

        public bool HasDocument => window.Workspace.Active is not null;

        public async Task OpenAsync(string path)
        {
            var before = window.Workspace.Tabs.Count;
            await window.OpenFilesAsync([path]);
            if (window.Workspace.Tabs.Count == before)
            {
                // Most reasons were told by then (FileFailed), but not that the file is open already.
                throw new InvalidOperationException("The file was not opened.");
            }
        }

        public bool ScrollByWheel(double notches) => window.Workspace.Active?.View.Cells.ScrollByWheel(notches) == true;
    }
}
