using Raffica.Hosting;
using Raffica.Pdf.Documents;

namespace Raffica.Pdf;

/// <summary>
/// The measurement switches of the PDF app: <c>--measure-startup</c>, <c>--measure-memory</c>, <c>--measure-scroll</c> and <c>--measure-second</c>. The run, its lines and its exit codes
/// are the ones of <see cref="MeasurementRun"/>. The first page is the first sharp tile of page 1 (the tile is in the cache and was drawn once); the second file is one that a second
/// launch hands over. The switches need <c>--settings-file</c> (see <see cref="PdfOptions"/>), so a measurement never reads or writes the settings, the recent files or the instance pipe
/// of the user.
/// </summary>
/// <param name="options">The command line (the measurement switch).</param>
/// <param name="window">The window of the run.</param>
/// <param name="output">Where the result lines go (the standard output of the app; tests give their own).</param>
/// <param name="finish">Ends the run with the exit code once it is complete.</param>
/// <param name="timeout">How long the run may take before the process ends with exit code 3; null: 30 s; <see cref="Timeout.InfiniteTimeSpan"/>: no watchdog (tests).</param>
/// <param name="scrollSteps">The number of wheel steps of the scroll run (tests use fewer).</param>
/// <param name="error">Where the error messages go (null: the standard error of the app; tests give their own).</param>
internal sealed class Measurement(PdfOptions options, PdfWindow window, TextWriter output, Action<int> finish, TimeSpan? timeout = null, int scrollSteps = MeasurementRun.ScrollSteps, TextWriter? error = null)
    : MeasurementRun(window, new MeasuredWindow(window), output, finish, timeout, scrollSteps, error)
{
    private readonly PdfOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <summary>Starts the run the command line asks for.</summary>
    public void Start() => Start(KindOf(_options.MeasureSwitch), secondFile: null);

    /// <summary>The PDF window as the run sees it.</summary>
    private sealed class MeasuredWindow(PdfWindow window) : IMeasuredWindow
    {
        private Action? _firstPageDrawn;

        public event Action? FirstPageDrawn
        {
            add
            {
                if (_firstPageDrawn is null)
                {
                    window.FirstSharpPageDrawn += OnFirstSharpPageDrawn;
                }

                _firstPageDrawn += value;
            }
            remove
            {
                _firstPageDrawn -= value;
                if (_firstPageDrawn is null)
                {
                    window.FirstSharpPageDrawn -= OnFirstSharpPageDrawn;
                }
            }
        }

        public event Action? HandoverArrived
        {
            add => window.HandoverArrived += value;
            remove => window.HandoverArrived -= value;
        }

        public bool HasDocument => window.ActiveView is not null;

        // The window reports a file that does not open on a card, which nobody answers in a run.
        public async Task OpenAsync(string path)
        {
            var before = window.Workspace.Tabs.Count;
            await window.OpenFilesAsync([path]);
            if (window.Workspace.Tabs.Count == before)
            {
                throw new InvalidOperationException("The file was not opened.");
            }
        }

        public bool ScrollByWheel(double notches) => window.ActiveView is { } view && view.ScrollByWheel(0, notches);

        private void OnFirstSharpPageDrawn(PdfTab tab) => _firstPageDrawn?.Invoke();
    }
}
