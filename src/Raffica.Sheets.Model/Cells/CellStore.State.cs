namespace Raffica.Sheets.Model;

// What the undo of an edit needs of the cells: what has changed since a snapshot, and the way back.
public sealed partial class CellStore
{
    /// <summary>What the store is now, for <see cref="PatchesTo"/> and <see cref="Revert"/>.</summary>
    internal CellMarks Mark() => new(Snapshot(), RowCount, Revision, FormulaRevision);

    /// <summary>Makes the store what it was, revisions included.</summary>
    internal void Revert(CellMarks marks)
    {
        _columns = new CellColumn?[Math.Max(16, marks.Snapshot.ColumnCount)];
        BlockCount = 0;
        for (var col = 0; col < marks.Snapshot.ColumnCount; col++)
        {
            _columns[col] = marks.Snapshot.ColumnAt(col);
            BlockCount += _columns[col]?.Blocks.Count(block => block is not null) ?? 0;
        }

        (RowCount, ColumnCount, Revision, FormulaRevision) = (marks.RowCount, marks.Snapshot.ColumnCount, marks.Revision, marks.FormulaRevision);
        _lastSnapshot = marks.Snapshot;
    }

    /// <summary>
    /// What leads from the cells as they are to those of an older snapshot. Only blocks that were written since then are looked at; those of them that have no cell any
    /// more are let go.
    /// </summary>
    /// <param name="before">The older snapshot.</param>
    /// <param name="isSame">Whether two formulas, by their ids, say the same in a cell, so that its value is the result of both.</param>
    /// <param name="emptied">
    /// Ranges that are emptied before the patches are applied: the value and the style of each of their cells count, whether they are the same now or not.
    /// </param>
    /// <param name="restyled">Rows and columns: the style of each cell that is there, or was, counts, whether it is the same now or not.</param>
    internal List<CellPatch> PatchesTo(CellSnapshot before, Func<CellRef, int, int, bool> isSame, IReadOnlyList<CellRange> emptied, RestyledLines? restyled)
    {
        var patches = new List<CellPatch>();
        var maker = new PatchMaker(isSame, restyled);
        for (var col = 0; col < ColumnCount; col++)
        {
            var old = before.ColumnAt(col);
            maker.Emptied = [.. emptied.Where(range => range.First.Col <= col && range.Last.Col >= col)];
            var isRestyled = restyled?.MayMeet(col) == true;
            if (old == _columns[col] && maker.Emptied.Count == 0 && !isRestyled)
            {
                continue;
            }

            for (var i = 0; i < Math.Max(old?.Blocks.Length ?? 0, _columns[col]?.Blocks.Length ?? 0); i++)
            {
                var (was, now) = (old?.BlockAt(i), _columns[col]?.BlockAt(i));
                if (was == now && !isRestyled && !maker.IsEmptiedIn(i << CellBlock.Shift))
                {
                    continue;
                }

                if (maker.Compare(was, now, col, i << CellBlock.Shift) is { } patch)
                {
                    patches.Add(patch);
                }

                if (now?.CountUsed() == 0)
                {
                    Release(col, i);
                }
            }
        }

        return patches;
    }

    /// <summary>Puts the values, styles and formulas of a patch into its cells.</summary>
    internal void Apply(CellPatch patch)
    {
        for (var i = 0; i < patch.Values?.Count; i++)
        {
            var (row, kind, bits) = (patch.Top + patch.Values.RowAt(i), (CellKind)patch.Values[i], patch.Bits![i]);
            switch (kind)
            {
                case CellKind.Empty:
                    Set(row, patch.Col, default);
                    break;
                case CellKind.Number or CellKind.Bool:
                    SetNumber(row, patch.Col, kind, BitConverter.Int64BitsToDouble(bits));
                    break;
                default:
                    SetCode(row, patch.Col, kind, (int)bits);
                    break;
            }
        }

        for (var i = 0; i < patch.Styles?.Count; i++)
        {
            PutStyle(patch.Top + patch.Styles.RowAt(i), patch.Col, patch.Styles[i]);
        }

        for (var i = 0; i < patch.Formulas?.Count; i++)
        {
            SetFormula(patch.Top + patch.Formulas.RowAt(i), patch.Col, patch.Formulas[i] - 1);
        }
    }

    /// <summary>Sets the style of a cell as a block has it: <see cref="CellBlock.BlankStyle"/> keeps an empty cell there, 0 does not.</summary>
    internal void PutStyle(int row, int col, int style)
    {
        if ((BlockAt(row, col)?.Styles?[row & CellBlock.Mask] ?? 0) != style)
        {
            (WritableBlock(row, col).Styles ??= new int[CellBlock.Rows])[row & CellBlock.Mask] = style;
        }
    }

    /// <summary>How many blocks a range has.</summary>
    internal long BlocksIn(CellRange range)
    {
        var count = 0L;
        for (var col = range.First.Col; col <= Math.Min(range.Last.Col, ColumnCount - 1); col++)
        {
            for (var i = range.First.Row >> CellBlock.Shift; i <= range.Last.Row >> CellBlock.Shift && i < _columns[col]?.Blocks.Length; i++)
            {
                count += _columns[col]!.Blocks[i] is null ? 0 : 1;
            }
        }

        return count;
    }

    /// <summary>Compares blocks, with the same memory for all of them.</summary>
    private sealed class PatchMaker(Func<CellRef, int, int, bool> isSame, RestyledLines? restyled)
    {
        private readonly ushort[] _rows = new ushort[CellBlock.Rows];
        private readonly byte[] _kinds = new byte[CellBlock.Rows];
        private readonly long[] _bits = new long[CellBlock.Rows];
        private readonly int[] _ids = new int[CellBlock.Rows];

        /// <summary>The ranges of the column that are emptied.</summary>
        public List<CellRange> Emptied { get; set; } = [];

        public bool IsEmptiedIn(int top) => Emptied.Exists(range => range.First.Row <= top + CellBlock.Mask && range.Last.Row >= top);

        public CellPatch? Compare(CellBlock? was, CellBlock? now, int col, int top)
        {
            var count = 0;
            var hasEmptied = Emptied.Count > 0 && IsEmptiedIn(top);
            for (var i = 0; i < CellBlock.Rows; i++)
            {
                var (kind, bits) = (was?.Kinds[i] ?? 0, BitsOf(was, i));
                if (kind != (now?.Kinds[i] ?? 0) || bits != BitsOf(now, i) || HasOtherResults(was?.FormulaAt(i) ?? -1, now?.FormulaAt(i) ?? -1, new CellRef(top + i, col))
                    || (hasEmptied && kind != 0 && Emptied.Exists(range => range.First.Row <= top + i && range.Last.Row >= top + i)))
                {
                    (_rows[count], _kinds[count], _bits[count++]) = ((ushort)i, kind, bits);
                }
            }

            var values = count == 0 ? null : new PatchRows<byte>(_rows.AsSpan(0, count), _kinds.AsSpan(0, count));
            var numbers = count == 0 ? null : new PatchRows<long>(_rows.AsSpan(0, count), _bits.AsSpan(0, count));
            var isRestyled = restyled?.MayMeet(col) == true;
            var styles = CompareIds(
                was?.Styles,
                now?.Styles,
                !hasEmptied && !isRestyled ? null : i => (hasEmptied && now?.Kinds[i] > 0 && Emptied.Exists(range => range.First.Row <= top + i && range.Last.Row >= top + i))
                    || (isRestyled && (was?.IsUsed(i) == true || now?.IsUsed(i) == true) && restyled!.Contains(top + i, col)));
            var formulas = CompareIds(was?.Formulas, now?.Formulas, null);
            return values is null && styles is null && formulas is null ? null : new CellPatch(col, top, values, numbers, styles, formulas);
        }

        // A result that is calculated later must not stay with another formula or none, so the value of such a cell counts even if it is the same now.
        private bool HasOtherResults(int was, int now, CellRef at) => was != now && (was < 0 || now < 0 || !isSame(at, was, now));

        private static long BitsOf(CellBlock? block, int index) => (CellKind)(block?.Kinds[index] ?? 0) switch
        {
            CellKind.Empty => 0,
            CellKind.Number or CellKind.Bool => BitConverter.DoubleToInt64Bits(block!.Numbers![index]),
            _ => block!.Codes![index],
        };

        // A cell that is emptied goes on to show its style, with one of its own where its row has another. So the style of such a cell counts even if it is the same now.
        private PatchRows<int>? CompareIds(int[]? was, int[]? now, Func<int, bool>? counts)
        {
            if (was == now && counts is null)
            {
                return null;
            }

            var count = 0;
            for (var i = 0; i < CellBlock.Rows; i++)
            {
                if ((was?[i] ?? 0) != (now?[i] ?? 0) || counts?.Invoke(i) == true)
                {
                    (_rows[count], _ids[count++]) = ((ushort)i, was?[i] ?? 0);
                }
            }

            return count == 0 ? null : new PatchRows<int>(_rows.AsSpan(0, count), _ids.AsSpan(0, count));
        }
    }
}
