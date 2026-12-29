namespace Raffica.Sheets.Model;

/// <summary>The formulas of a sheet; a cell holds the id of one. Ids count up from 0 and never change, a formula no cell refers to any more stays; only those of an edit that is taken back are given again.</summary>
public sealed class FormulaTable
{
    private const int Shift = 10;
    private const int ChunkSize = 1 << Shift;

    // A sheet may have a million formulas, nearly all of them normal: an entry holds the little these need, in chunks that are never copied to grow.
    private readonly List<FormulaEntry[]> _chunks = [];
    private readonly List<int> _ranged = [];
    private int _dropped;

    internal FormulaTable()
    {
    }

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
    public int Add(CellFormula formula)
    {
        ArgumentNullException.ThrowIfNull(formula);
        return Add(formula.Kind, formula.Text, formula.Anchor, formula.Range, formula.OtherAttributes);
    }

    /// <summary>The text of a formula as the cell <paramref name="at"/> reads it: a shared formula is shifted from its anchor.</summary>
    public string TextAt(int id, CellRef at)
    {
        ref readonly var entry = ref At(id);
        return entry.More?.Kind == FormulaKind.Shared
            ? FormulaShift.Shift(entry.Text, at.Row - entry.Anchor.Row, at.Col - entry.Anchor.Col)
            : entry.Text;
    }

    internal int Add(FormulaKind kind, string text, CellRef anchor, CellRange? range, IReadOnlyList<RawAttr> otherAttributes)
    {
        var id = Count;
        if (id >> Shift == _chunks.Count)
        {
            _chunks.Add(new FormulaEntry[ChunkSize]);
        }

        var isPlain = kind == FormulaKind.Normal && range is null && otherAttributes.Count == 0;
        _chunks[id >> Shift][id & (ChunkSize - 1)] = new FormulaEntry(text, anchor, isPlain ? null : new FormulaMore(kind, range, otherAttributes));
        if (kind is FormulaKind.Array or FormulaKind.DataTable)
        {
            _ranged.Add(id);
        }

        Count++;
        return id;
    }

    /// <summary>Says where the cell of a normal formula is now. Its text is the one that this cell reads.</summary>
    internal void SetAnchor(int id, CellRef anchor)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
        ref var entry = ref _chunks[id >> Shift][id & (ChunkSize - 1)];
        if ((entry.More?.Kind ?? FormulaKind.Normal) == FormulaKind.Normal)
        {
            entry = entry with { Anchor = anchor };
        }
    }

    /// <summary>Gives an array or data table formula another range.</summary>
    internal void SetRange(int id, CellRange range)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
        ref var entry = ref _chunks[id >> Shift][id & (ChunkSize - 1)];
        var more = entry.More is { Kind: FormulaKind.Array or FormulaKind.DataTable } ranged
            ? ranged
            : throw new InvalidOperationException("Only an array or data table formula has a range that can be changed.");
        entry = entry with { More = more with { Range = range } };
    }

    /// <summary>
    /// Lets go of the texts of all normal formulas so far, for a reader that is done with their cells. The others stay, because a cell to come can belong to one.
    /// </summary>
    internal void DropPlain()
    {
        for (; _dropped < Count; _dropped++)
        {
            ref var entry = ref _chunks[_dropped >> Shift][_dropped & (ChunkSize - 1)];
            entry = entry.More is null ? default : entry;
        }
    }

    /// <summary>Lets go of the formulas from an id on. Nothing may refer to one of them.</summary>
    internal void TrimTo(int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)count, (uint)Count, nameof(count));
        var chunks = (count + ChunkSize - 1) >> Shift;
        _chunks.RemoveRange(chunks, _chunks.Count - chunks);
        if ((count & (ChunkSize - 1)) is not 0 and var used)
        {
            Array.Clear(_chunks[^1], used, ChunkSize - used);
        }

        _ranged.RemoveAll(id => id >= count);
        (Count, _dropped) = (count, Math.Min(_dropped, count));
    }

    /// <summary>A formula as it is stored, for reading many without an object for each.</summary>
    internal ref readonly FormulaEntry At(int id)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)Count, nameof(id));
        return ref _chunks[id >> Shift][id & (ChunkSize - 1)];
    }
}

/// <summary>A formula of a table. <paramref name="More"/> is null for a normal one without attributes.</summary>
internal readonly record struct FormulaEntry(string Text, CellRef Anchor, FormulaMore? More);

/// <summary>What nearly every formula does not have.</summary>
internal sealed record FormulaMore(FormulaKind Kind, CellRange? Range, IReadOnlyList<RawAttr> OtherAttributes);
