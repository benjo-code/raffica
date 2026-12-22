using Engine.Common;
using Engine.CSharp.Store;

namespace ReadBench.Shared;

/// <summary>
/// Writes the cells of one sheet straight into <see cref="ColumnStore"/>'s blocks (its <c>Block</c> arrays are public), so a
/// reader pays no per-cell interning or block look-up: texts arrive as string-pool ids, numbers as doubles. ColumnStore itself
/// is used unchanged: its column creation is private, so a column is made by one ordinary <c>Set</c> of a placeholder in row 0
/// that is cleared at once, and <see cref="Finish"/> sets one real cell again so that the store's row and column counts cover
/// what was written. Different columns may be written from different threads once <see cref="Prepare"/> made them.
/// </summary>
public sealed class BulkSheet(ColumnStore store, int sheet)
{
    public readonly ColumnStore Store = store;
    public readonly int Sheet = sheet;
    ColumnStore.Column?[] _cols = new ColumnStore.Column?[16];

    /// <summary>Makes the columns 0 .. count-1 (single-threaded), so that later writes to them may run in parallel per column.</summary>
    public void Prepare(int count)
    {
        for (int c = 0; c < count; c++) Column(c);
    }

    public ColumnStore.Column Column(int col)
    {
        if (col < _cols.Length && _cols[col] is { } c) return c;
        var existing = Store.ColumnAt(Sheet, col);
        if (existing is null)
        {
            bool hadNothing = Store.RawKind(Sheet, 0, col) == 0;
            Store.Set(Sheet, 0, col, CellValue.Err(ErrorKind.None));
            existing = Store.ColumnAt(Sheet, col)!;
            if (hadNothing) existing.Blocks[0]!.Kinds[0] = 0;   // the placeholder: row 0 stays empty
        }
        if (col >= _cols.Length) Array.Resize(ref _cols, Math.Max(col + 1, _cols.Length * 2));
        _cols[col] = existing;
        return existing;
    }

    public ColumnStore.Block Block(int row, int col) => Column(col).Ensure(row >> ColumnStore.Shift);

    public static void Number(ColumnStore.Block b, int i, double v)
    {
        (b.Numbers ??= new double[ColumnStore.BlockSize])[i] = v;
        b.Kinds[i] = (byte)CellKind.Number;
    }

    public static void Bool(ColumnStore.Block b, int i, bool v)
    {
        (b.Numbers ??= new double[ColumnStore.BlockSize])[i] = v ? 1 : 0;
        b.Kinds[i] = (byte)CellKind.Bool;
    }

    public static void Text(ColumnStore.Block b, int i, int poolId)
    {
        (b.Ints ??= new int[ColumnStore.BlockSize])[i] = poolId;
        b.Kinds[i] = (byte)CellKind.Text;
    }

    public static void Error(ColumnStore.Block b, int i, ErrorKind e)
    {
        (b.Ints ??= new int[ColumnStore.BlockSize])[i] = (int)e;
        b.Kinds[i] = (byte)CellKind.Error;
    }

    public static void Formula(ColumnStore.Block b, int i, int id) => (b.Formulas ??= new int[ColumnStore.BlockSize])[i] = id + 1;

    /// <summary>
    /// Makes the store's row and column counts cover <paramref name="rows"/> and <paramref name="cols"/>: one non-empty cell of the
    /// last row and of the last column is set again to its own value (ColumnStore updates its counts only in <c>Set</c>).
    /// </summary>
    public void Finish(int rows, int cols)
    {
        if (rows > 0)
            for (int c = cols - 1; c >= 0; c--)
                if (Touch(rows - 1, c)) break;
        for (int c = cols - 1; c >= 0; c--)
        {
            var column = Store.ColumnAt(Sheet, c);
            if (column is null) continue;
            bool done = false;
            for (int bi = column.Blocks.Length - 1; bi >= 0 && !done; bi--)
            {
                var b = column.Blocks[bi];
                if (b is null) continue;
                for (int i = ColumnStore.BlockSize - 1; i >= 0; i--)
                    if ((b.Kinds[i] & ColumnStore.KindMask) != 0) { done = Touch((bi << ColumnStore.Shift) + i, c); break; }
            }
            if (done) break;
        }
    }

    bool Touch(int row, int col)
    {
        var v = Store.Get(Sheet, row, col);
        if (v.IsEmpty) return false;
        Store.Set(Sheet, row, col, v);
        return true;
    }
}

/// <summary>A cell's style index (the <c>s</c> attribute), in blocks of the store's size allocated only where a style is not 0.</summary>
public sealed class StyleColumns
{
    ushort[]?[]?[] _cols = new ushort[]?[]?[16];

    public void Set(int row, int col, int style)
    {
        if (style == 0 && Get(row, col) == 0) return;
        if (col >= _cols.Length) Array.Resize(ref _cols, Math.Max(col + 1, _cols.Length * 2));
        var blocks = _cols[col] ??= new ushort[]?[16];
        int bi = row >> ColumnStore.Shift;
        if (bi >= blocks.Length) { Array.Resize(ref blocks, Math.Max(bi + 1, blocks.Length * 2)); _cols[col] = blocks; }
        (blocks[bi] ??= new ushort[ColumnStore.BlockSize])[row & ColumnStore.Mask] = (ushort)style;
    }

    public int Get(int row, int col)
    {
        if (col >= _cols.Length || _cols[col] is not { } blocks) return 0;
        int bi = row >> ColumnStore.Shift;
        return bi < blocks.Length && blocks[bi] is { } b ? b[row & ColumnStore.Mask] : 0;
    }
}
