using Engine.Common;

namespace Engine.CSharp.Store;

/// <summary>
/// The column-block cell store: per sheet and column, blocks of 1,024 rows with typed arrays allocated only when a block
/// holds that kind (numbers and logicals as doubles, texts as shared-string ids, errors as codes) and an optional formula
/// id per cell (opaque to the store). A flag marks a value written by a spill. Free of any formula-engine type, so the
/// reading and grid spikes reuse it as it is.
/// </summary>
public sealed class ColumnStore
{
    public const int Shift = 10, BlockSize = 1 << Shift, Mask = BlockSize - 1;
    public const byte KindMask = 0x0F, SpillFlag = 0x80;

    public sealed class Block
    {
        public readonly byte[] Kinds = new byte[BlockSize];
        public double[]? Numbers;   // Number, and Bool as 0 or 1
        public int[]? Ints;         // Text: shared-string id; Error: ErrorKind
        public int[]? Formulas;     // formula id + 1, 0 = none
    }

    public sealed class Column
    {
        public Block?[] Blocks = new Block?[4];

        public Block? BlockAt(int index) => index < Blocks.Length ? Blocks[index] : null;

        public Block Ensure(int index)
        {
            if (index >= Blocks.Length) Array.Resize(ref Blocks, Math.Max(index + 1, Blocks.Length * 2));
            return Blocks[index] ??= new Block();
        }
    }

    sealed class Sheet(string name)
    {
        public readonly string Name = name;
        public Column?[] Columns = new Column?[16];
        public int Rows, Cols;
    }

    readonly List<Sheet> _sheets = [];

    public StringPool Strings { get; } = new();

    public int SheetCount => _sheets.Count;

    public int AddSheet(string name) { _sheets.Add(new Sheet(name)); return _sheets.Count - 1; }

    public string SheetName(int sheet) => _sheets[sheet].Name;

    public int FindSheet(string name)
    {
        for (int i = 0; i < _sheets.Count; i++) if (string.Equals(_sheets[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>One past the last used row and column of a sheet.</summary>
    public int RowCount(int sheet) => _sheets[sheet].Rows;
    public int ColCount(int sheet) => _sheets[sheet].Cols;

    public Column? ColumnAt(int sheet, int col)
    {
        var cols = _sheets[sheet].Columns;
        return col < cols.Length ? cols[col] : null;
    }

    public Block? BlockAt(int sheet, int col, int blockIndex) => ColumnAt(sheet, col)?.BlockAt(blockIndex);

    Block Ensure(int sheet, int row, int col)
    {
        var sh = _sheets[sheet];
        if (col >= sh.Columns.Length) Array.Resize(ref sh.Columns, Math.Max(col + 1, sh.Columns.Length * 2));
        var c = sh.Columns[col] ??= new Column();
        if (row >= sh.Rows) sh.Rows = row + 1;
        if (col >= sh.Cols) sh.Cols = col + 1;
        return c.Ensure(row >> Shift);
    }

    public CellValue Get(int sheet, int row, int col)
    {
        var b = BlockAt(sheet, col, row >> Shift);
        return b is null ? default : Read(b, row & Mask);
    }

    /// <summary>The value at index <paramref name="i"/> of a block.</summary>
    public CellValue Read(Block b, int i)
    {
        switch ((CellKind)(b.Kinds[i] & KindMask))
        {
            case CellKind.Number: return new CellValue(CellKind.Number, b.Numbers![i], null, ErrorKind.None);
            case CellKind.Text: return new CellValue(CellKind.Text, 0, Strings[b.Ints![i]], ErrorKind.None);
            case CellKind.Bool: return new CellValue(CellKind.Bool, b.Numbers![i], null, ErrorKind.None);
            case CellKind.Error: return new CellValue(CellKind.Error, 0, null, (ErrorKind)b.Ints![i]);
            default: return default;
        }
    }

    public byte RawKind(int sheet, int row, int col)
    {
        var b = BlockAt(sheet, col, row >> Shift);
        return b is null ? (byte)0 : b.Kinds[row & Mask];
    }

    public void Set(int sheet, int row, int col, in CellValue v, bool spilled = false)
    {
        Block b;
        if (v.Kind == CellKind.Empty)
        {
            var existing = BlockAt(sheet, col, row >> Shift);
            if (existing is null) return;
            b = existing;
        }
        else b = Ensure(sheet, row, col);
        Write(b, row & Mask, v, spilled);
    }

    public void Write(Block b, int i, in CellValue v, bool spilled)
    {
        byte flag = spilled ? SpillFlag : (byte)0;
        switch (v.Kind)
        {
            case CellKind.Number:
            case CellKind.Bool:
                (b.Numbers ??= new double[BlockSize])[i] = v.Kind == CellKind.Bool ? (v.Number != 0 ? 1 : 0) : v.Number;
                break;
            case CellKind.Text:
                (b.Ints ??= new int[BlockSize])[i] = Strings.Intern(v.Text ?? "");
                break;
            case CellKind.Error:
                (b.Ints ??= new int[BlockSize])[i] = (int)v.Error;
                break;
        }
        b.Kinds[i] = (byte)((byte)v.Kind | flag);
    }

    /// <summary>The formula id of a cell, -1 for none.</summary>
    public int FormulaAt(int sheet, int row, int col)
    {
        var f = BlockAt(sheet, col, row >> Shift)?.Formulas;
        return f is null ? -1 : f[row & Mask] - 1;
    }

    public void SetFormula(int sheet, int row, int col, int id)
    {
        if (id < 0)
        {
            var f = BlockAt(sheet, col, row >> Shift)?.Formulas;
            if (f is not null) f[row & Mask] = 0;
            return;
        }
        var b = Ensure(sheet, row, col);
        (b.Formulas ??= new int[BlockSize])[row & Mask] = id + 1;
    }

    /// <summary>A rectangle, row-major, into <paramref name="into"/>; outside the used cells everything is empty.</summary>
    public void ReadRange(int sheet, int row, int col, int rows, int cols, Span<CellValue> into)
    {
        if (into.Length < rows * cols) throw new ArgumentException("buffer too small");
        for (int c = 0; c < cols; c++)
        {
            var column = ColumnAt(sheet, col + c);
            if (column is null) { for (int r = 0; r < rows; r++) into[r * cols + c] = default; continue; }
            int r0 = 0;
            while (r0 < rows)
            {
                int abs = row + r0, bi = abs >> Shift, off = abs & Mask;
                int n = Math.Min(rows - r0, BlockSize - off);
                var b = column.BlockAt(bi);
                if (b is null) for (int k = 0; k < n; k++) into[(r0 + k) * cols + c] = default;
                else for (int k = 0; k < n; k++) into[(r0 + k) * cols + c] = Read(b, off + k);
                r0 += n;
            }
        }
    }
}
