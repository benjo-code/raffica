using System.Diagnostics;
using System.Globalization;

namespace WriteCorpus.Fuzz;

/// <summary>One finding: its kind, the case and what to print. Never text of a document.</summary>
internal sealed record FuzzFinding(string Kind, string CorpusId, ulong Seed, string Kinds, string Detail)
{
    public string Line => $"finding {Kind} {CorpusId} {Journal.Hex(Seed)} {Kinds} {Detail}".TrimEnd();
}

/// <summary>
/// Runs one case at a time under a watchdog: a case over <see cref="CaseBound"/> or over <see cref="HeapBound"/> bytes of growth is reported by the watchdog thread (a hung layout cannot be asked to stop), which in the tool
/// ends the process with exit code 1 after the journal has the line.
/// </summary>
internal sealed class FuzzRunner : IDisposable
{
    private readonly Journal _journal;
    private readonly Action<FuzzFinding> _onStuck;
    private readonly Thread _watchdog;
    private readonly object _gate = new();
    private Mutant? _current;
    private long _startTicks;
    private long _baseline;
    private bool _reported;
    private FuzzFinding? _reportedFinding;
    private volatile bool _stopped;

    public FuzzRunner(Journal journal, TimeSpan caseBound, long heapBound, Action<FuzzFinding> onStuck)
    {
        _journal = journal;
        CaseBound = caseBound;
        HeapBound = heapBound;
        _onStuck = onStuck;
        _watchdog = new Thread(Watch) { IsBackground = true, Name = "fuzz-watchdog" };
        _watchdog.Start();
    }

    /// <summary>Cases that ran through, and cases refused with a typed exception while opening and while saving.</summary>
    public long Ran { get; private set; }

    public long RefusedAtOpen { get; private set; }

    public long RefusedAtSave { get; private set; }

    public TimeSpan CaseBound { get; }

    public long HeapBound { get; }

    /// <summary>Runs <paramref name="body"/> on the mutant, judges how it ended and returns the finding (null: fine).</summary>
    public FuzzFinding? RunCase(long index, Mutant mutant, Func<Mutant, bool> body, Func<string?>? leftovers = null)
    {
        _journal.BeforeCase(index, mutant);

        // The baseline is what is alive, not what is allocated: the garbage of the case before (not collected yet) would otherwise be counted into it and hide that much of a real growth, because the
        // watchdog compares it with the heap after a collection. The collection runs before the case starts, so it costs the case's time bound nothing.
        var baseline = GC.GetTotalMemory(true);
        lock (_gate)
        {
            _baseline = baseline;
            _startTicks = Stopwatch.GetTimestamp();
            _reported = false;
            _reportedFinding = null;
            _current = mutant;
        }

        FuzzVerdict verdict;
        try
        {
            verdict = body(mutant) ? FuzzVerdict.Ok : FuzzVerdict.RefusedAtOpen;
        }
        catch (Exception ex)
        {
            verdict = FuzzVerdict.Judge(ex, mutant.Kinds);
        }

        // A refusal changes nothing: whatever the case left in its scratch folder (a temporary or target file) is a finding of its own.
        if (leftovers?.Invoke() is { } left && !verdict.IsFinding)
        {
            verdict = new FuzzVerdict(true, "leak", left);
        }

        if (verdict.Kind == "ok")
        {
            Ran++;
        }
        else if (verdict.Kind == "refused-open")
        {
            RefusedAtOpen++;
        }
        else if (verdict.Kind == "refused-save")
        {
            RefusedAtSave++;
        }

        FuzzFinding? stuck;
        lock (_gate)
        {
            _current = null;
            stuck = _reportedFinding;
        }

        var elapsed = Stopwatch.GetElapsedTime(_startTicks);
        if (stuck is not null)
        {
            return stuck;
        }

        if (elapsed > CaseBound)
        {
            return Finding(mutant, "slow", string.Create(CultureInfo.InvariantCulture, $"{elapsed.TotalSeconds:0.0}s"));
        }

        return verdict.IsFinding ? Finding(mutant, verdict.Kind, verdict.Detail) : null;
    }

    public void Dispose()
    {
        _stopped = true;
        _watchdog.Join();
    }

    private static FuzzFinding Finding(Mutant mutant, string kind, string detail) => new(kind, mutant.CorpusId, mutant.Seed, mutant.KindList, detail);

    private void Watch()
    {
        while (!_stopped)
        {
            Thread.Sleep(20);
            Mutant? mutant;
            long start;
            long baseline;
            lock (_gate)
            {
                (mutant, start, baseline) = (_reported ? null : _current, _startTicks, _baseline);
            }

            if (mutant is null)
            {
                continue;
            }

            string? kind = null;
            var detail = string.Empty;
            if (Stopwatch.GetElapsedTime(start) > CaseBound)
            {
                kind = "slow";
                detail = string.Create(CultureInfo.InvariantCulture, $"over {CaseBound.TotalSeconds:0.#}s");
            }
            else if (GC.GetTotalMemory(false) - baseline > HeapBound)
            {
                // Garbage that is not collected yet is no growth: ask for a collection before judging.
                GC.Collect();
                if (GC.GetTotalMemory(true) - baseline > HeapBound)
                {
                    kind = "memory";
                    detail = "over the heap bound";
                }
            }

            if (kind is null)
            {
                continue;
            }

            lock (_gate)
            {
                if (!ReferenceEquals(_current, mutant) || _reported)
                {
                    continue;
                }

                _reported = true;
            }

            var finding = Finding(mutant, kind, detail);
            lock (_gate)
            {
                _reportedFinding = finding;
            }

            _onStuck(finding);
        }
    }
}
