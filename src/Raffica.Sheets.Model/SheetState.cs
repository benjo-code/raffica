using System.Runtime.CompilerServices;

namespace Raffica.Sheets.Model;

/// <summary>
/// What an edit has replaced in a sheet, for its undo. It is made by <see cref="Worksheet.Capture"/> before the edit and holds, once <see cref="Shrink"/> was called
/// after it, only what is different now: the former values, styles and formulas of cells, each kind of them on its own, so that a result that was calculated since
/// then is not put back with a style; rows, extras of cells, ranges of array formulas; whole lists; and the view, which changes when frozen rows or columns come or go.
/// </summary>
internal sealed class SheetState
{
    private readonly Worksheet _sheet;
    private readonly Dictionary<int, RowInfo?> _rows = [];
    private readonly Dictionary<CellRef, CellExtra?> _extras = [];
    private readonly Dictionary<int, CellRange> _arrays = [];
    private SheetMarks? _marks;

    internal SheetState(Worksheet sheet, SheetMarks marks) => (_sheet, _marks) = (sheet, marks);

    /// <summary>The place of the sheet in the workbook.</summary>
    public int Sheet => _sheet.Index;

    public IReadOnlyList<CellPatch> Cells { get; private set; } = [];

    /// <summary>What rows had of their own, null for nothing.</summary>
    public IReadOnlyDictionary<int, RowInfo?> Rows => _rows;

    /// <summary>What cells had besides value, style and formula, null for nothing.</summary>
    public IReadOnlyDictionary<CellRef, CellExtra?> Extras => _extras;

    /// <summary>The ranges of array formulas, by the id of the formula.</summary>
    public IReadOnlyDictionary<int, CellRange> Arrays => _arrays;

    public IReadOnlyList<ListState> Lists { get; private set; } = [];

    /// <summary>The view before and after the edit, null when it is the same one. What the user did with the view since then is not taken back.</summary>
    public (SheetView Before, SheetView After)? View { get; private set; }

    /// <summary>The rows and columns that had another style of their own, null for none.</summary>
    public RestyledLines? Restyled { get; private set; }

    /// <summary>Whether cells went to other places, and the normal formulas with them, which know where they are.</summary>
    public bool HasMoved { get; private set; }

    /// <summary>About the memory this takes.</summary>
    public long Bytes { get; private set; }

    public bool IsEmpty => Cells.Count + _rows.Count + _extras.Count + _arrays.Count + Lists.Count == 0 && View is null;

    /// <summary>Whether a value or a formula is among it.</summary>
    public bool HasContents => Cells.Any(patch => patch.Values is not null || patch.Formulas is not null);

    /// <summary>Whether formulas can read something of it.</summary>
    public bool IsReadByFormulas { get; private set; }

    /// <summary>What the sheet was before the edit. Not known any more after <see cref="Keep"/>.</summary>
    internal SheetMarks Marks => _marks ?? throw new InvalidOperationException("The edit was accepted.");

    // The first state of each counts.

    public void KeepRow(int row, RowInfo? info) => _rows.TryAdd(row, info);

    public void KeepExtra(CellRef at, CellExtra? extra) => _extras.TryAdd(at, extra);

    public void KeepArray(int formula, CellRange range) => _arrays.TryAdd(formula, range);

    public void KeepMove() => HasMoved = true;

    /// <summary>Ends the edit: lets go of all that is the same as before.</summary>
    public void Shrink()
    {
        Lists = _sheet.EndCapture(this);
        foreach (var (row, info) in _rows.ToList())
        {
            if (Equals(info, _sheet.RowInfos.GetValueOrDefault(row)))
            {
                _rows.Remove(row);
            }
        }

        foreach (var (at, extra) in _extras.ToList())
        {
            if (Equals(extra, _sheet.ExtraItems.GetValueOrDefault(at)))
            {
                _extras.Remove(at);
            }
        }

        var emptied = EmptiedByRestore();
        foreach (var (formula, range) in _arrays.ToList())
        {
            if (_sheet.Formulas.At(formula).More?.Range == range)
            {
                _arrays.Remove(formula);
            }
        }

        View = _sheet.View == Marks.View ? null : (Marks.View, _sheet.View);
        Restyled = _sheet.RestyledSince(Lists.Select(list => list.Items).OfType<ColumnInfo[]>().SingleOrDefault(), _rows);
        Cells = _sheet.Cells.PatchesTo(Marks.Cells.Snapshot, HasSameText, emptied, Restyled);
        IsReadByFormulas = HasContents || _arrays.Count > 0 || Lists.Any(list => list.IsReadByFormulas)
            || _rows.Any(row => row.Value is { Hidden: true } != _sheet.RowInfos.GetValueOrDefault(row.Key) is { Hidden: true });

        // What has only gone to another place takes no memory of its own.
        var kept = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (HasMoved)
        {
            kept.UnionWith(_sheet.RowInfos.Values);
            kept.UnionWith(_sheet.ExtraItems.Values);
        }

        Bytes = 512 + Cells.Sum(patch => patch.Bytes) + Lists.Sum(list => list.Bytes) + (_arrays.Count * 64L)
            + _rows.Values.Sum(row => 64 + (row is null || kept.Contains(row) ? 0 : SizeOf(row))) + _extras.Values.Sum(extra => 64 + (extra is null || kept.Contains(extra) ? 0 : SizeOf(extra)))
            + (Restyled?.Bytes ?? 0) + (View is { } view ? 256 + SizeOf(view.Before.Xml) + SizeOf(view.After.Xml) : 0);
    }

    /// <summary>Takes the edit back at once, as if it had not been made: revisions too. Nothing else may have changed the sheet since <see cref="Worksheet.Capture"/>.</summary>
    public void Revert() => _sheet.Revert(this);

    /// <summary>Accepts the edit: it can be undone with <see cref="Worksheet.Restore"/> only.</summary>
    public void Keep() => _marks = null;

    /// <summary>The formula a cell had, -1 for none; null when it is not among this.</summary>
    public int? FormulaOf(CellRef at)
    {
        foreach (var patch in Cells)
        {
            if (patch.Col == at.Col && patch.Top == (at.Row & ~CellBlock.Mask) && patch.Formulas is { } formulas && formulas.IndexOf(at.Row & CellBlock.Mask) is >= 0 and var i)
            {
                return formulas[i] - 1;
            }
        }

        return null;
    }

    /// <summary>Whether the value or formula of a cell of a range is among this.</summary>
    public bool HasContentsIn(CellRange range)
    {
        foreach (var patch in Cells)
        {
            if (patch.Col < range.First.Col || patch.Col > range.Last.Col || patch.Top > range.Last.Row || patch.Top + CellBlock.Mask < range.First.Row)
            {
                continue;
            }

            var (first, last) = (range.First.Row - patch.Top, range.Last.Row - patch.Top);
            if (patch.Values?.HasIn(first, last) == true || patch.Formulas?.HasIn(first, last) == true)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The ranges that <see cref="Worksheet.Restore"/> empties before it puts the values back: those of array formulas that come, go or get another range.
    /// </summary>
    private List<CellRange> EmptiedByRestore()
    {
        var ranges = new List<CellRange>();
        foreach (var id in _sheet.Formulas.Ranged)
        {
            ref readonly var formula = ref _sheet.Formulas.At(id);
            var (anchor, now) = (formula.Anchor, formula.More!.Range ?? new CellRange(formula.Anchor, formula.Anchor));
            var before = _arrays.GetValueOrDefault(id, now);
            var (wasLive, isLive) = (id < Marks.Formulas && Marks.Cells.Snapshot.Formula(anchor.Row, anchor.Col) == id, _sheet.Cells.Formula(anchor.Row, anchor.Col) == id);
            if (wasLive == isLive && (before == now || !isLive))
            {
                continue;
            }

            if (wasLive && before.First != before.Last)
            {
                ranges.Add(before);
            }

            if (isLive && now.First != now.Last)
            {
                ranges.Add(now);
            }
        }

        return ranges;
    }

    /// <summary>
    /// Whether two formulas of single cells read the same in a cell: a shared one, and the one that a cell got instead when the first of the group went. After a move the
    /// other one is the formula of another cell, which an undo needs there.
    /// </summary>
    private bool HasSameText(CellRef at, int a, int b) =>
        !HasMoved && _sheet.Formulas[a].Kind is FormulaKind.Normal or FormulaKind.Shared && _sheet.Formulas[b].Kind is FormulaKind.Normal or FormulaKind.Shared
        && string.Equals(_sheet.Formulas.TextAt(a, at), _sheet.Formulas.TextAt(b, at), StringComparison.Ordinal);

    /// <summary>About the memory of something a list, a row or a cell has.</summary>
    internal static long SizeOf(object? item) => item switch
    {
        null => 0,
        string text => 24 + (2L * text.Length),
        RowInfo row => 80 + SizeOf(row.ChildXml) + SizeOf(row.OtherAttributes),
        CellExtra extra => 64 + SizeOf(extra.CellMetadata) + SizeOf(extra.ValueMetadata) + SizeOf(extra.RawType) + SizeOf(extra.RawValue) + SizeOf(extra.ChildXml),
        ColumnInfo column => 72 + SizeOf(column.OtherAttributes),
        ConditionalFormat format => 64 + (16L * format.Ranges.Count) + format.Rules.Sum(SizeOf) + SizeOf(format.OtherAttributes) + SizeOf(format.ChildXml),
        ConditionalRule rule => 96 + SizeOf(rule.Type) + SizeOf(rule.Operator) + rule.Formulas.Sum(SizeOf) + SizeOf(rule.OtherAttributes) + SizeOf(rule.ChildXml),
        DataValidation validation => 96 + (16L * validation.Ranges.Count) + SizeOf(validation.Type) + SizeOf(validation.Formula1) + SizeOf(validation.Formula2)
            + SizeOf(validation.OtherAttributes) + SizeOf(validation.ChildXml),
        Hyperlink link => 80 + SizeOf(link.Target) + SizeOf(link.Location) + SizeOf(link.Display) + SizeOf(link.Tooltip) + SizeOf(link.OtherAttributes),
        SheetTable table => 96 + SizeOf(table.Name) + table.Columns.Sum(SizeOf) + SizeOf(table.StyleName) + SizeOf(table.Xml),
        UnknownElement element => 40 + SizeOf(element.LocalName) + SizeOf(element.Xml),
        DefinedName name => 72 + SizeOf(name.Name) + SizeOf(name.Formula) + SizeOf(name.OtherAttributes),
        IReadOnlyList<RawAttr> attributes => attributes.Sum(a => 32 + SizeOf(a.Value)),
        _ => 64,
    };
}

/// <summary>Some rows and columns.</summary>
internal sealed class RestyledLines
{
    private static readonly bool[] s_all = [.. Enumerable.Repeat(true, CellBlock.Rows)];
    private readonly HashSet<int> _columns;
    private readonly SortedDictionary<int, bool[]> _rows = [];

    public RestyledLines(IEnumerable<int> rows, IEnumerable<int> columns)
    {
        _columns = [.. columns];
        foreach (var row in rows)
        {
            if (!_rows.TryGetValue(row >> CellBlock.Shift, out var some))
            {
                _rows.Add(row >> CellBlock.Shift, some = new bool[CellBlock.Rows]);
            }

            some[row & CellBlock.Mask] = true;
        }
    }

    public bool IsEmpty => _columns.Count + _rows.Count == 0;

    public long Bytes => 256 + (40L * _columns.Count) + ((CellBlock.Rows + 96L) * _rows.Count);

    /// <summary>The numbers of the blocks that have some of the rows, in ascending order.</summary>
    public IReadOnlyCollection<int> RowBlocks => _rows.Keys;

    public bool HasColumn(int col) => _columns.Contains(col);

    /// <summary>Which rows of a block of cells are among them; null for none.</summary>
    /// <param name="col">The column of the block.</param>
    /// <param name="block">Its number.</param>
    public bool[]? RowsIn(int col, int block) => _columns.Contains(col) ? s_all : _rows.GetValueOrDefault(block);
}

/// <summary>What a sheet and its workbook said of themselves before an edit.</summary>
internal sealed record SheetMarks(CellMarks Cells, int Formulas, SheetView View, long Revision, bool ResultsChanged, bool ChangedCells, bool ChangedInputs);

/// <summary>What a cell store was before an edit.</summary>
internal sealed record CellMarks(CellSnapshot Snapshot, int RowCount, long Revision, long FormulaRevision);

/// <summary>The former items of a list.</summary>
internal abstract class ListState
{
    public long Bytes { get; protected init; }

    /// <summary>The items, an array of their type.</summary>
    public abstract object Items { get; }

    public abstract bool IsReadByFormulas { get; }

    /// <summary>Puts the items back as a change of the list.</summary>
    public abstract void Restore();

    /// <summary>Puts the items back as if nothing had been.</summary>
    public abstract void Revert();
}

/// <summary>What was in the cells of some rows of a block, one array for all three kinds of it that is null for a kind that has not changed.</summary>
/// <param name="Col">The column.</param>
/// <param name="Top">The first row of the block.</param>
/// <param name="Values">The kinds of the values, with what stands for them in <paramref name="Bits"/>.</param>
/// <param name="Bits">The bits of a number, the pool id of a text or the code of an error, for each of <paramref name="Values"/>.</param>
/// <param name="Styles">The styles as a block has them, <see cref="CellBlock.BlankStyle"/> among them, and <see cref="NoCell"/> for a cell that was not there.</param>
/// <param name="Formulas">The formulas as a block has them: the id plus 1, 0 for none.</param>
internal sealed record CellPatch(int Col, int Top, PatchRows<byte>? Values, PatchRows<long>? Bits, PatchRows<int>? Styles, PatchRows<int>? Formulas)
{
    /// <summary>The style in <see cref="Styles"/> of a cell that was not there. It looked as its row or column does.</summary>
    public const int NoCell = -2;

    public long Bytes => 64 + (Values?.Bytes ?? 0) + (Bits?.Bytes ?? 0) + (Styles?.Bytes ?? 0) + (Formulas?.Bytes ?? 0);
}

/// <summary>One thing of some rows of a block. Rows that follow each other need no list, and one item stands for all when they are the same.</summary>
internal sealed class PatchRows<T>
    where T : unmanaged, IEquatable<T>
{
    private readonly ushort[]? _rows;
    private readonly int _first;
    private readonly T[] _items;

    /// <param name="rows">The rows in the block, in ascending order.</param>
    /// <param name="items">What each of them has.</param>
    public PatchRows(ReadOnlySpan<ushort> rows, ReadOnlySpan<T> items)
    {
        (Count, _first) = (rows.Length, rows[0]);
        _rows = rows[^1] - rows[0] + 1 == rows.Length ? null : rows.ToArray();
        _items = items.ContainsAnyExcept(items[0]) ? items.ToArray() : [items[0]];
    }

    public int Count { get; }

    public long Bytes => 48 + (_rows is null ? 0 : 24 + (2L * _rows.Length)) + 24 + ((long)Unsafe.SizeOf<T>() * _items.Length);

    public T this[int i] => _items.Length == 1 ? _items[0] : _items[i];

    public int RowAt(int i) => _rows is null ? _first + i : _rows[i];

    /// <summary>The place of a row, negative when it is not among them.</summary>
    public int IndexOf(int row) => _rows is not null ? Array.BinarySearch(_rows, (ushort)row) : row >= _first && row < _first + Count ? row - _first : -1;

    /// <summary>Whether one of the rows is between two others, both included. These may be outside the block.</summary>
    public bool HasIn(int first, int last)
    {
        if (_rows is null)
        {
            return first < _first + Count && last >= _first;
        }

        var i = Array.BinarySearch(_rows, (ushort)Math.Clamp(first, 0, CellBlock.Mask));
        i = i < 0 ? ~i : i;
        return i < _rows.Length && _rows[i] <= last;
    }
}
