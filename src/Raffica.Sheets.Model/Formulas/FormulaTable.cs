namespace Raffica.Sheets.Model;

/// <summary>
/// The formulas of a sheet; a cell holds the id of one. Ids count up from 0 and never change, a formula no cell refers to any more stays until <see cref="Release"/>; only
/// those of an edit that is taken back are given again.
/// </summary>
public sealed class FormulaTable
{
    internal const int Shift = 10;
    internal const int ChunkSize = 1 << Shift;

    /// <summary>How many ids there are: whole chunks, so that no number of a chunk or of an id is beyond an <see cref="int"/>.</summary>
    internal const int MaxCount = int.MaxValue & ~(ChunkSize - 1);

    // A sheet may have a million formulas, nearly all of them normal: an entry holds the little these need, in chunks that are never copied to grow.
    // Null for a chunk that was let go of.
    private readonly List<FormulaEntry[]?> _chunks = [];
    private readonly List<int> _ranged = [];

    // Of each chunk whether a snapshot or a frozen table has it too. Then a write copies it first, a new formula included: the other table can take one in the same place.
    private readonly List<bool> _isHeld = [];
    private FormulaSnapshot? _lastSnapshot;
    private int _dropped;

    internal FormulaTable()
    {
    }

    /// <summary>One past the last id.</summary>
    public int Count { get; private set; }

    /// <summary>A formula by its id, made anew by each call.</summary>
    public CellFormula this[int id]
    {
        get
        {
            ref readonly var entry = ref At(id);
            return entry.More is { } more
                ? new CellFormula(more.Kind, entry.Text, entry.Anchor, more.Range, more.OtherAttributes)
                : new CellFormula(FormulaKind.Normal, entry.Text, entry.Anchor, null, []);
        }
    }

    /// <summary>The ids of the array and data table formulas, whose ranges hold results of another cell.</summary>
    internal IReadOnlyList<int> Ranged => _ranged;

    /// <summary>Adds a formula and gives its id. The sheet changes only when a cell gets the id.</summary>
    /// <exception cref="InvalidOperationException">There is no id left: those of formulas that were let go of are not given again.</exception>
    public int Add(CellFormula formula)
    {
        ArgumentNullException.ThrowIfNull(formula);
        return Add(formula.Kind, formula.Text, formula.Anchor, formula.Range, formula.OtherAttributes);
    }

    /// <summary>The text of a formula as the cell <paramref name="at"/> reads it: a shared formula is shifted from its anchor.</summary>
    public string TextAt(int id, CellRef at) => At(id).TextAt(at);

    /// <summary>The formulas as they are now, for other threads. Copies the list of chunks only; without a write since the last snapshot it is the same one.</summary>
    public FormulaSnapshot Snapshot()
    {
        if (_lastSnapshot is null)
        {
            _lastSnapshot = new FormulaSnapshot([.. _chunks], Count);
            HoldAll();
        }

        return _lastSnapshot;
    }

    /// <summary>The same table for a frozen workbook. Each of the two copies a chunk before it writes to it.</summary>
    internal FormulaTable Freeze()
    {
        HoldAll();
        var frozen = new FormulaTable { Count = Count, _dropped = _dropped };
        frozen._chunks.AddRange(_chunks);
        frozen._isHeld.AddRange(_isHeld);
        frozen._ranged.AddRange(_ranged);
        return frozen;
    }

    internal int Add(FormulaKind kind, string text, CellRef anchor, CellRange? range, IReadOnlyList<RawAttr> otherAttributes)
    {
        var id = Count;
        if (id == MaxCount)
        {
            throw new NoFormulaIdException();
        }

        if (id >> Shift == _chunks.Count)
        {
            _chunks.Add(new FormulaEntry[ChunkSize]);
            _isHeld.Add(false);
        }

        var isPlain = kind == FormulaKind.Normal && range is null && otherAttributes.Count == 0;
        Writable(id >> Shift)[id & (ChunkSize - 1)] = new FormulaEntry(text, anchor, isPlain ? null : new FormulaMore(kind, range, otherAttributes));
        if (kind is FormulaKind.Array or FormulaKind.DataTable)
        {
            _ranged.Add(id);
        }

        Count++;
        return id;
    }

    /// <summary>For tests: goes on with the ids as if so many had been given and nothing referred to those in between any more, as after many shifts of cells.</summary>
    internal void SkipTo(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MaxCount);
        while (_chunks.Count < count >> Shift)
        {
            _chunks.Add(null);
            _isHeld.Add(false);
        }

        if ((count & (ChunkSize - 1)) != 0 && _chunks.Count == count >> Shift)
        {
            _chunks.Add(new FormulaEntry[ChunkSize]);
            _isHeld.Add(false);
        }

        (_lastSnapshot, Count) = (null, count);
    }

    /// <summary>Says where the cell of a normal formula is now. Its text is the one that this cell reads.</summary>
    internal void SetAnchor(int id, CellRef anchor)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
        ref readonly var entry = ref At(id);
        if (entry.Anchor != anchor && (entry.More?.Kind ?? FormulaKind.Normal) == FormulaKind.Normal)
        {
            Writable(id >> Shift)[id & (ChunkSize - 1)] = entry with { Anchor = anchor };
        }
    }

    /// <summary>Gives an array or data table formula another range.</summary>
    internal void SetRange(int id, CellRange range)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
        ref readonly var entry = ref At(id);
        var more = entry.More is { Kind: FormulaKind.Array or FormulaKind.DataTable } ranged
            ? ranged
            : throw new InvalidOperationException("Only an array or data table formula has a range that can be changed.");
        Writable(id >> Shift)[id & (ChunkSize - 1)] = entry with { More = more with { Range = range } };
    }

    /// <summary>
    /// Lets go of the texts of all normal formulas so far, for a reader that is done with their cells. The others stay, because a cell to come can belong to one.
    /// </summary>
    internal void DropPlain()
    {
        for (; _dropped < Count; _dropped++)
        {
            if (_chunks[_dropped >> Shift] is null)
            {
                continue;
            }

            ref var entry = ref Writable(_dropped >> Shift)[_dropped & (ChunkSize - 1)];
            entry = entry.More is null ? default : entry;
        }
    }

    /// <summary>Lets go of the formulas from an id on. Nothing may refer to one of them.</summary>
    internal void TrimTo(int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)count, (uint)Count, nameof(count));
        if (count == Count)
        {
            return;
        }

        var chunks = (count + ChunkSize - 1) >> Shift;
        _chunks.RemoveRange(chunks, _chunks.Count - chunks);
        _isHeld.RemoveRange(chunks, _isHeld.Count - chunks);
        _lastSnapshot = null;
        if ((count & (ChunkSize - 1)) is not 0 and var used)
        {
            Array.Clear(Writable(chunks - 1), used, ChunkSize - used);
        }

        _ranged.RemoveAll(id => id >= count);
        (Count, _dropped) = (count, Math.Min(_dropped, count));
    }

    /// <summary>
    /// Lets go of formulas that nothing refers to any more, a whole chunk at a time, and gives their number. The ids of the others stay the same, and none is given again. A
    /// snapshot or a frozen table goes on to have all of them: nothing is written to a chunk.
    /// </summary>
    /// <param name="isInUse">
    /// Whether anything can still ask for the formula of an id: a cell, an undo step, or whoever looks at <see cref="Ranged"/>. To ask for one that was let go of is an
    /// <see cref="InvalidOperationException"/>.
    /// </param>
    internal long Release(Func<int, bool> isInUse)
    {
        ArgumentNullException.ThrowIfNull(isInUse);

        // The chunk that is not full yet takes the next ones. All are asked for before the first one goes, so that a failing question leaves the table as it was.
        var unused = new List<int>();
        for (var chunk = 0; chunk < Count >> Shift; chunk++)
        {
            if (_chunks[chunk] is not null && !IsInUse(chunk))
            {
                unused.Add(chunk);
            }
        }

        if (unused.Count > 0)
        {
            unused.ForEach(chunk => (_chunks[chunk], _isHeld[chunk]) = (null, false));
            _lastSnapshot = null;
            _ranged.RemoveAll(id => _chunks[id >> Shift] is null);
        }

        return (long)unused.Count << Shift;

        bool IsInUse(int chunk)
        {
            for (var id = chunk << Shift; id < (chunk + 1) << Shift; id++)
            {
                if (isInUse(id))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>A formula as it is stored, for reading many without an object for each.</summary>
    internal ref readonly FormulaEntry At(int id)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
        return ref (_chunks[id >> Shift] ?? throw Gone())[id & (ChunkSize - 1)];
    }

    private static InvalidOperationException Gone() => new("The formula was let go of, although something refers to it.");

    private void HoldAll()
    {
        for (var i = 0; i < _isHeld.Count; i++)
        {
            _isHeld[i] = true;
        }
    }

    // A chunk that nobody else has.
    private FormulaEntry[] Writable(int chunk)
    {
        var entries = _chunks[chunk] ?? throw Gone();
        _lastSnapshot = null;
        if (_isHeld[chunk])
        {
            _chunks[chunk] = entries = (FormulaEntry[])entries.Clone();
            _isHeld[chunk] = false;
        }

        return entries;
    }
}

/// <summary>A sheet has had as many formulas as there are ids. A save and a new open begin anew.</summary>
internal sealed class NoFormulaIdException() : InvalidOperationException("The sheet has had more formulas than there are ids.");

/// <summary>A formula of a table. <paramref name="More"/> is null for a normal one without attributes.</summary>
internal readonly record struct FormulaEntry(string Text, CellRef Anchor, FormulaMore? More)
{
    /// <summary>The text as a cell reads it: a shared formula is shifted from its anchor.</summary>
    public string TextAt(CellRef at) => More?.Kind == FormulaKind.Shared ? FormulaShift.Shift(Text, at.Row - Anchor.Row, at.Col - Anchor.Col) : Text;
}

/// <summary>What nearly every formula does not have.</summary>
internal sealed record FormulaMore(FormulaKind Kind, CellRange? Range, IReadOnlyList<RawAttr> OtherAttributes);
