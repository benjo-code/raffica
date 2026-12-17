using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Viewing;

/// <summary>The clocks and the dispatcher of a <see cref="WordCountRunner"/>, so that a test drives or watches it. Every member left null is the app's own.</summary>
internal sealed class WordCountSeams
{
    /// <summary>The one timer of the runner (the pause after an edit and the wait for a save).</summary>
    public IFieldClock? Timers { get; init; }

    /// <summary>The time in milliseconds, for the budget of a turn.</summary>
    public Func<double>? Milliseconds { get; init; }

    /// <summary>Runs an action on the UI thread below the input.</summary>
    public Action<Action>? Post { get; init; }
}

/// <summary>
/// The word count of one tab: the words of the body, its tables and block content controls included (notes, headers, footers and comments are not counted), kept per top-level block and added up.
/// </summary>
/// <remarks>
/// It works in dispatcher turns on the UI thread below the input, each inside <see cref="TurnBudgetMs"/>. An edit only says which blocks to count again (<see cref="BodyEditReader"/>) and starts the one timer over (<see cref="Debounce"/>);
/// the next pass counts those blocks and takes the others from the last one. A change nobody can place, a changed style (it may hide text anywhere) and a new model count everything. Nothing is read before <see cref="Start"/>, for a document that is open only as a prefix, while a
/// save or a print reads the model, or after the layout failed; a paragraph the layout has not reached is waited for, because its hidden text is not known yet. A failure is counted, retried and never shown.
/// A paragraph is read whole, so a very large one is one turn over the budget (the known limit of the spell check, too).
/// </remarks>
internal sealed class WordCountRunner : IDisposable
{
    /// <summary>The time one turn may take.</summary>
    public const double TurnBudgetMs = 4;

    // A turn takes no new paragraph after this time, so the one in hand and a small garbage collection still fit into the budget.
    private const double StopAfterMs = 2;

    private const int MaxRetries = 3;

    /// <summary>How long editing must pause before the changed blocks are counted.</summary>
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);

    // How often a save or a print is asked whether it is over.
    private static readonly TimeSpan SaveWait = TimeSpan.FromMilliseconds(250);

    private readonly WriteTab _tab;
    private readonly IFieldClock _timers;
    private readonly Func<double> _milliseconds;
    private readonly Action<Action> _post;

    // Weak, so a block that leaves the document takes its counts with it.
    private readonly ConditionalWeakTable<Block, BlockCounts> _counts = [];
    private BodyEditReader? _edits;

    // The styles the counts were made with. An operation that changes a style also reports the blocks it touched, so the blocks alone do not tell.
    private Style[] _styles = [];
    private IEnumerator<bool>? _pass;
    private TextCounts _passTotal;
    private IFieldTimer? _timer;
    private int _epoch;
    private int _nestedEpoch;
    private bool _done;
    private bool _quiet;
    private bool _turnPosted;
    private bool _started;
    private bool _disposed;

    /// <summary>Makes a runner that does nothing until <see cref="Start"/>. UI thread: the turns run on <paramref name="dispatcher"/>, which is captured here.</summary>
    public WordCountRunner(WriteTab tab, Dispatcher dispatcher, WordCountSeams? seams = null)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _tab = tab;
        _timers = seams?.Timers ?? new DispatcherFieldClock();
        _milliseconds = seams?.Milliseconds ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        _post = seams?.Post ?? (action => dispatcher.Post(action, DispatcherPriority.Background));
    }

    /// <summary>The counts of the last complete pass; null until the first one is complete. They stay while a changed document is counted again.</summary>
    public TextCounts? Current { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="Current"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Whether <see cref="Current"/> is the count of the document as it is now.</summary>
    public bool IsComplete => !_disposed && _done && _edits is { HasMoved: false } edits && ReferenceEquals(edits.Model, _tab.Docx.Model);

    /// <summary>How many blocks were counted in all (tests: an edit counts the blocks it changed).</summary>
    internal int BlocksCounted { get; private set; }

    /// <summary>How many passes ended with an error.</summary>
    internal int Failures { get; private set; }

    /// <summary>Begins to count and to follow the edits of the tab (once; later calls do nothing). UI thread.</summary>
    public void Start()
    {
        if (_started || _disposed || _tab.IsDisposed)
        {
            return;
        }

        _started = true;
        _tab.Disposing += Dispose;
        _tab.ModelEdited += OnModelEdited;
        _tab.Runner.Changed += OnLayoutChanged;
        RequestTurn();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_started)
        {
            _tab.Disposing -= Dispose;
            _tab.ModelEdited -= OnModelEdited;
            _tab.Runner.Changed -= OnLayoutChanged;
        }

        _timer?.Dispose();
        DropPass();
        _edits = null;
    }

    // Every edit, undo, redo and field refresh, and also a change of the selection alone. What changed is taken at once (a few references, no text is read), so that two edits of one burst cannot hide each other.
    private void OnModelEdited()
    {
        if (_edits is not { HasMoved: true })
        {
            return;
        }

        TakeChanges(_edits);
        _quiet = true;
        Arm(Debounce);
    }

    // More of the document is laid out, or the whole model arrived: a pass that waited for that goes on.
    private void OnLayoutChanged()
    {
        if (!IsComplete)
        {
            RequestTurn();
        }
    }

    private void Arm(TimeSpan delay)
    {
        _timer ??= _timers.CreateTimer(OnTimer);
        _timer.Restart(delay);
    }

    private void OnTimer()
    {
        _quiet = false;
        RequestTurn();
    }

    private void RequestTurn()
    {
        if (_disposed || _turnPosted || _quiet)
        {
            return;
        }

        _turnPosted = true;
        _post(Turn);
    }

    private void Turn()
    {
        _turnPosted = false;
        if (_disposed || _quiet || !CanWork())
        {
            return;
        }

        var finished = false;
        try
        {
            var started = _milliseconds();
            FollowModel(_tab.Docx.Model);
            if (_done)
            {
                return;
            }

            _pass ??= CountBody(_tab.Docx.Model);
            var more = false;
            while (!more)
            {
                if (!_pass.MoveNext())
                {
                    finished = true;
                    break;
                }

                if (!_pass.Current)
                {
                    // The layout has not reached the paragraph: the pass goes on there when it has moved on.
                    return;
                }

                more = _milliseconds() - started >= StopAfterMs;
            }

            if (more)
            {
                RequestTurn();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A count must never take the app down: the pass is lost and starts over a few times.
            Failures++;
            DropPass();
            if (Failures <= MaxRetries)
            {
                RequestTurn();
            }
        }

        if (finished)
        {
            Finish();
        }
    }

    private void Finish()
    {
        DropPass();
        _done = true;
        if (Current != _passTotal)
        {
            Current = _passTotal;
            Changed?.Invoke();
        }
    }

    // Whether the model may be read now. A save or a print is asked again by the timer; a prefix or a failed layout only when the layout moves.
    private bool CanWork()
    {
        var runner = _tab.Runner;
        if (_tab.IsDisposed || _tab.Docx.IsPrefix || !runner.FullModelReady || runner.IsFaulted)
        {
            return false;
        }

        if (_tab.Editor is { IsReadingModel: true })
        {
            Arm(SaveWait);
            return false;
        }

        return true;
    }

    private void FollowModel(WordDocument model)
    {
        if (_edits is null || !ReferenceEquals(_edits.Model, model))
        {
            _edits = new BodyEditReader(model);
            NoteStyles(model);
            CountEverything();
        }
        else if (_edits.HasMoved)
        {
            TakeChanges(_edits);
        }
    }

    // Every change asks for a new pass, also one that names no block of the body: a block that was only removed is in no list, and a change of a note in the same operation would hide it. A pass over known blocks costs next to nothing.
    private void TakeChanges(BodyEditReader edits)
    {
        var placed = edits.TryTake(out var changes);
        if (NoteStyles(edits.Model) || !placed)
        {
            CountEverything();
            return;
        }

        foreach (var block in changes.Dirty)
        {
            _counts.Remove(block);
        }

        if (changes.NestedChanged)
        {
            // Which table or control holds the changed list is not told: every block that is not a paragraph is counted again.
            _nestedEpoch++;
        }

        _done = false;
        DropPass();
    }

    // Remembers the styles of the model; true when they are not the ones of the last time (a style that changed is another object).
    private bool NoteStyles(WordDocument model)
    {
        var styles = model.Styles?.Styles ?? [];
        var same = styles.Count == _styles.Length;
        for (var i = 0; same && i < _styles.Length; i++)
        {
            same = ReferenceEquals(styles[i], _styles[i]);
        }

        if (!same)
        {
            _styles = [.. styles];
        }

        return !same;
    }

    private void CountEverything()
    {
        _epoch++;
        _done = false;
        DropPass();
    }

    private void DropPass()
    {
        _pass?.Dispose();
        _pass = null;
    }

    // One pass over the body, a step at a time: true after a paragraph was read or a known block was added, false while a paragraph waits for the layout (the next step asks again).
    private IEnumerator<bool> CountBody(WordDocument model)
    {
        _passTotal = default;
        var blocks = model.Body.Blocks;
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (_counts.TryGetValue(block, out var known) && known.Epoch == _epoch && (block is Paragraph || known.NestedEpoch == _nestedEpoch))
            {
                _passTotal += known.Counts;
                yield return true;
                continue;
            }

            var counts = default(TextCounts);
            foreach (var paragraph in WordCount.ParagraphsOf(block))
            {
                IProjectionHost? host;
                while ((host = HostOf(paragraph)) is null)
                {
                    yield return false;
                }

                counts += WordCount.OfParagraph(paragraph, host);
                yield return true;
            }

            _counts.AddOrUpdate(block, new BlockCounts(counts, _epoch, _nestedEpoch));
            _passTotal += counts;
            BlocksCounted++;
        }
    }

    // The host of the layout that follows the edits (the strips while the pages are stale), or null while that layout has not reached the paragraph.
    private IProjectionHost? HostOf(Paragraph paragraph)
    {
        var runner = _tab.Runner;
        if ((runner.PageLayoutIsStale ? runner.FlowLayout : runner.PageLayout) is not { } layout)
        {
            return null;
        }

        // Asked first: a layout that completes in between would turn the answer "not reached yet" into "no host".
        var complete = layout.IsComplete;
        var host = layout.ProjectionHost(StoryRef.Body, paragraph);
        return ReferenceEquals(host, ProjectionHost.Plain) && !complete ? null : host;
    }

    // The counts of a block and the epochs they were made in: a change nobody can place starts a new epoch, a change inside some table or control a new nested one.
    private sealed record BlockCounts(TextCounts Counts, int Epoch, int NestedEpoch);
}
