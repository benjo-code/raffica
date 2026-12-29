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
    /// <param name="restyled">Rows and columns: the style of each cell that is there, or was, counts, whether it is the same now or not. Null for none.</param>
    internal List<CellPatch> PatchesTo(CellSnapshot before, Func<CellRef, int, int, bool> isSame, IReadOnlyList<CellRange> emptied, RestyledLines? restyled)
    {
        var patches = new List<CellPatch>();
        var maker = new PatchMaker(isSame);
        for (var col = 0; col < ColumnCount; col++)
        {
            var old = before.ColumnAt(col);
            maker.Emptied = [.. emptied.Where(range => range.First.Col <= col && range.Last.Col >= col)];

            // A column that was not written has something to say only where a row or itself looks different now.
            var isWhole = old != _columns[col] || maker.Emptied.Count > 0 || restyled?.HasColumn(col) == true;
            foreach (var i in isWhole ? Enumerable.Range(0, Math.Max(old?.Blocks.Length ?? 0, _columns[col]?.Blocks.Length ?? 0)) : restyled?.RowBlocks ?? [])
            {
                var (was, now) = (old?.BlockAt(i), _columns[col]?.BlockAt(i));
                maker.Restyled = restyled?.RowsIn(col, i);
                if (was == now && (was is null || maker.Restyled is null) && !maker.IsEmptiedIn(i << CellBlock.Shift))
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

    /// <summary>Puts the values and formulas of a patch into its cells. The styles come later: <see cref="Worksheet.Restore"/>.</summary>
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

    /// <summary>The cells that are there in some rows and columns, but for those whose style is among the patches.</summary>
    internal List<CellRef> CellsBeside(IReadOnlyList<CellPatch> patches, RestyledLines lines)
    {
        var known = patches.Where(patch => patch.Styles is not null).ToDictionary(patch => (patch.Col, patch.Top), patch => patch.Styles!);
        var found = new List<CellRef>();
        for (var col = 0; col < ColumnCount; col++)
        {
            foreach (var i in lines.HasColumn(col) ? Enumerable.Range(0, _columns[col]?.Blocks.Length ?? 0) : lines.RowBlocks)
            {
                var top = i << CellBlock.Shift;
                if (_columns[col]?.BlockAt(i) is not { } block || lines.RowsIn(col, i) is not { } rows)
                {
                    continue;
                }

                var styles = known.GetValueOrDefault((col, top));
                for (var index = 0; index < CellBlock.Rows && styles?.Count != CellBlock.Rows; index++)
                {
                    if (rows[index] && block.IsUsed(index) && !(styles?.IndexOf(index) >= 0))
                    {
                        found.Add(new CellRef(top + index, col));
                    }
                }
            }
        }

        return found;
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

    /// <summary>What stands for the value of a cell in a patch: the bits of a number, the pool id of a text or the code of an error.</summary>
    internal static long BitsOf(CellBlock? block, int index) => (CellKind)(block?.Kinds[index] ?? 0) switch
    {
        CellKind.Empty => 0,
        CellKind.Number or CellKind.Bool => BitConverter.DoubleToInt64Bits(block!.Numbers![index]),
        _ => block!.Codes![index],
    };

    /// <summary>Compares blocks, with the same memory for all of them.</summary>
    private sealed class PatchMaker(Func<CellRef, int, int, bool> isSame)
    {
        private readonly ushort[] _rows = new ushort[CellBlock.Rows];
        private readonly byte[] _kinds = new byte[CellBlock.Rows];
        private readonly long[] _bits = new long[CellBlock.Rows];
        private readonly int[] _ids = new int[CellBlock.Rows];

        /// <summary>The ranges of the column that are emptied.</summary>
        public List<CellRange> Emptied { get; set; } = [];

        /// <summary>The rows of the block whose cells look different around them now, null for none.</summary>
        public bool[]? Restyled { get; set; }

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
            var styles = CompareStyles(was, now, top, hasEmptied);
            var formulas = CompareFormulas(was?.Formulas, now?.Formulas);
            return values is null && styles is null && formulas is null ? null : new CellPatch(col, top, values, numbers, styles, formulas);
        }

        // A result that is calculated later must not stay with another formula or none, so the value of such a cell counts even if it is the same now.
        private bool HasOtherResults(int was, int now, CellRef at) => was != now && (was < 0 || now < 0 || !isSame(at, was, now));

        // The style of a cell counts too when it is the same now, but another one would show without it: when the cell came or went, so that a result that is calculated later
        // has the style of its row or column; when its row or column has another style now; and when it is emptied, because it then gets a style of its own.
        private PatchRows<int>? CompareStyles(CellBlock? was, CellBlock? now, int top, bool hasEmptied)
        {
            var count = 0;
            for (var i = 0; i < CellBlock.Rows; i++)
            {
                var (wasThere, isThere) = (was?.IsUsed(i) == true, now?.IsUsed(i) == true);
                if (wasThere != isThere
                    || (wasThere && (was!.Styles?[i] ?? 0) != (now!.Styles?[i] ?? 0))
                    || (wasThere && Restyled?[i] == true)
                    || (hasEmptied && now?.Kinds[i] > 0 && Emptied.Exists(range => range.First.Row <= top + i && range.Last.Row >= top + i)))
                {
                    (_rows[count], _ids[count++]) = ((ushort)i, wasThere ? was!.Styles?[i] ?? 0 : CellPatch.NoCell);
                }
            }

            return count == 0 ? null : new PatchRows<int>(_rows.AsSpan(0, count), _ids.AsSpan(0, count));
        }

        private PatchRows<int>? CompareFormulas(int[]? was, int[]? now)
        {
            if (was == now)
            {
                return null;
            }

            var count = 0;
            for (var i = 0; i < CellBlock.Rows; i++)
            {
                if ((was?[i] ?? 0) != (now?[i] ?? 0))
                {
                    (_rows[count], _ids[count++]) = ((ushort)i, was?[i] ?? 0);
                }
            }

            return count == 0 ? null : new PatchRows<int>(_rows.AsSpan(0, count), _ids.AsSpan(0, count));
        }
    }
}
