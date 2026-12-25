using Raffica.Hosting;
using Raffica.Write.Documents;

namespace Raffica.Write;

/// <summary>
/// The measurement switches of the Write app. <c>--measure-startup</c>, <c>--measure-memory</c>, <c>--measure-scroll</c> and <c>--measure-second</c> are the runs every app has, with the
/// lines and exit codes of <see cref="MeasurementRun"/>. The first page is page 1 as the page view draws it first; the background layout of the rest of the file runs during the scroll
/// run, as it does for a reader; the second file is one that a second launch hands over. The runs below begin when <c>first-page</c> is written.
/// <c>--measure-typing</c> types at eight places of the document in both views and writes one row per case and view (see <c>Measurement.Typing.cs</c>;
/// its watchdog is 240 s); <c>--measure-typing-pane</c> is the same run with the formatting pane open (the subscribers of the display refresh are in place) and <c>--measure-typing-snapshot</c> is the typing run while a loop writes recovery copies of the tab back to back (also one <c>snapshot n=... lease-median-ms=... total-median-ms=...</c> row); <c>--measure-format</c> formats at the same places (bold on one word, the alignment of one paragraph; rows <c>format case=&lt;kind&gt;/&lt;place&gt; view=...</c>). <c>--measure-structure</c> runs the structure commands of milestone 4.4a (see <c>Measurement.Structure.cs</c>; rows <c>structure case=&lt;case&gt; view=page ...</c>, <c>structure-refresh ...</c>). <c>--measure-sections</c> runs the section commands of milestone 4.4b (see <c>Measurement.Sections.cs</c>; rows <c>sections case=&lt;case&gt; view=page ...</c>, <c>sections-full ...</c>, <c>sections-refresh ...</c>) and <c>--measure-typing-sections-pane</c> is the typing run with the Sections pane open instead of the formatting pane. <c>--measure-objects</c> runs the table, picture and note commands of milestone 4.5a (see <c>Measurement.Objects.cs</c>; rows <c>objects case=&lt;case&gt; view=page ...</c>, <c>objects-refresh ...</c>), <c>--measure-gesture</c> the pointer moves of each drag kind (rows <c>gesture case=&lt;kind&gt; view=page ...</c>) and <c>--measure-typing-objects</c> the typing run in a paragraph that holds a picture and in a table cell. <c>--measure-fields</c> runs the field commands and the field refresh of milestone 4.5b (see <c>Measurement.Fields.cs</c>; rows <c>fields-open ...</c>, <c>fields case=&lt;case&gt; view=page ...</c>, <c>fields-settle ...</c>) and <c>--measure-typing-fields</c> the typing run in a document with a table of contents, with the refresh between the keys (rows <c>typing ...</c>, <c>fields-refresh ...</c>). <c>--measure-find</c> runs search, replace and a link of milestone 4.5c (see <c>Measurement.Find.cs</c>; rows <c>find case=&lt;case&gt; view=page ...</c>, <c>find-link-first ...</c>, <c>find-turns ...</c>) and <c>--measure-typing-find</c> the typing run with the find bar open while the search works (rows <c>typing ...</c>, <c>find-turns ...</c>). <c>--measure-review</c> runs the Review commands of milestone 4.6a on the thesis with 200 tracked changes (see <c>Measurement.Review.cs</c>; rows <c>review case=&lt;case&gt; view=page ...</c>, <c>review-refresh ...</c>) and <c>--measure-typing-review</c> the typing run with the revisions pane open (rows <c>typing ...</c>, <c>typing-refresh ...</c>). <c>--measure-typing-outline</c> is the same run with the Outline pane open (see <c>Measurement.Outline.cs</c>). The switches need <c>--settings-file</c> and a file (see <see cref="WriteOptions"/>), so a measurement never reads or
/// writes the settings, the recent files or the instance pipe of the user. Nothing of this class exists in a normal run: <c>App</c> makes it only
/// when a switch is given.
/// </summary>
internal sealed partial class Measurement : MeasurementRun
{
    private const string SpellSwitch = "--measure-spell";

    private readonly WriteOptions _options;
    private readonly WriteWindow _window;

    /// <param name="options">The command line (the measurement switch).</param>
    /// <param name="window">The window of the run.</param>
    /// <param name="output">Where the result lines go (the standard output of the app; tests give their own).</param>
    /// <param name="finish">Ends the run with the exit code once it is complete.</param>
    /// <param name="timeout">How long the run may take before the process ends with exit code 3; null: 30 s; <see cref="Timeout.InfiniteTimeSpan"/>: no watchdog (tests).</param>
    /// <param name="scrollSteps">The number of wheel steps of the scroll run (tests use fewer).</param>
    /// <param name="error">Where the error messages go (null: the standard error of the app; tests give their own).</param>
    /// <param name="exitProcess">What the watchdog calls to end the process (null: <see cref="Environment.Exit(int)"/>; tests record the code).</param>
    /// <param name="typingKeys">The keys typed per case and view by the typing run (tests use fewer).</param>
    public Measurement(WriteOptions options, WriteWindow window, TextWriter output, Action<int> finish, TimeSpan? timeout = null, int scrollSteps = ScrollSteps, TextWriter? error = null, Action<int>? exitProcess = null, int typingKeys = TypingKeys)
        : base(window, new MeasuredWindow(window), output, finish, TimeoutOf(options, timeout), scrollSteps, error, exitProcess)
    {
        _options = options;
        _window = window;
        _typingKeys = typingKeys;
        _background = options.MeasureSwitch == "--measure-typing-background";
        _formatRun = options.MeasureSwitch == "--measure-format";
        _structureRun = options.MeasureSwitch == "--measure-structure";
        _sectionsRun = options.MeasureSwitch == "--measure-sections";
        _sectionsPaneRun = options.MeasureSwitch == "--measure-typing-sections-pane";
        _objectsRun = options.MeasureSwitch == "--measure-objects";
        _gestureRun = options.MeasureSwitch == "--measure-gesture";
        _typingObjectsRun = options.MeasureSwitch == "--measure-typing-objects";
        _fieldsRun = options.MeasureSwitch == "--measure-fields";
        _typingFieldsRun = options.MeasureSwitch == "--measure-typing-fields";
        _findRun = options.MeasureSwitch == "--measure-find";
        _typingFindRun = options.MeasureSwitch == "--measure-typing-find";
        _reviewRun = options.MeasureSwitch == "--measure-review";
        _typingReviewRun = options.MeasureSwitch == "--measure-typing-review";
        _typingOutlineRun = options.MeasureSwitch == "--measure-typing-outline";
        _commentsRun = options.MeasureSwitch == "--measure-comments";
        _typingCommentsRun = options.MeasureSwitch == "--measure-typing-comments";
        _spellRun = options.MeasureSwitch == SpellSwitch;
        _typingSpellRun = options.MeasureSwitch == "--measure-typing-spell";
        _paneRun = options.MeasureSwitch is "--measure-typing-pane" or "--measure-typing-sections-pane" or "--measure-typing-review" or "--measure-typing-outline" or "--measure-typing-comments";
        _snapshotRun = options.MeasureSwitch == "--measure-typing-snapshot";
    }

    /// <summary>Starts the run the command line asks for.</summary>
    public void Start() => Start(KindOf(_options.MeasureSwitch), secondFile: null);

    public override void Dispose()
    {
        _snapshotCancel?.Cancel();
        base.Dispose();
    }

    /// <summary>The runs only Write has; the others are the common ones.</summary>
    protected override void AfterFirstPage()
    {
        if (TypesOrRunsCommands(_options.MeasureSwitch))
        {
            StartTyping();
        }
        else if (_options.MeasureSwitch == SpellSwitch)
        {
            StartSpell();
        }
        else
        {
            base.AfterFirstPage();
        }
    }

    // The runs only Write has take minutes, not seconds; null is the 30 s of the common ones.
    private static TimeSpan? TimeoutOf(WriteOptions options, TimeSpan? timeout)
    {
        ArgumentNullException.ThrowIfNull(options);
        return timeout ?? (TypesOrRunsCommands(options.MeasureSwitch) || options.MeasureSwitch == SpellSwitch ? s_typingTimeout : null);
    }

    private static bool TypesOrRunsCommands(string? measureSwitch) => measureSwitch is "--measure-typing" or "--measure-typing-background" or "--measure-typing-pane" or "--measure-format" or "--measure-structure" or "--measure-sections" or "--measure-objects" or "--measure-gesture" or "--measure-typing-objects" or "--measure-typing-sections-pane" or "--measure-typing-snapshot" or "--measure-fields" or "--measure-typing-fields" or "--measure-find" or "--measure-typing-find" or "--measure-review" or "--measure-typing-review" or "--measure-typing-outline" or "--measure-comments" or "--measure-typing-comments" or "--measure-typing-spell";

    /// <summary>The Write window as the run sees it.</summary>
    private sealed class MeasuredWindow(WriteWindow window) : IMeasuredWindow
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

        public bool ScrollByWheel(double notches) => window.ActiveView is { } view && view.ScrollByWheel(notches);

        private void OnFirstSharpPageDrawn(WriteTab tab) => _firstPageDrawn?.Invoke();
    }
}
