namespace Raffica.Sheets.Model;

/// <summary>1,024 rows of a column. The arrays exist only once a cell of the block needs them.</summary>
internal sealed class CellBlock(long generation)
{
    public const int Shift = 10;
    public const int Rows = 1 << Shift;
    public const int Mask = Rows - 1;

    /// <summary>The style in <see cref="Styles"/> of a cell that is there with the default style, though it may have no value.</summary>
    public const int BlankStyle = -1;

    /// <summary>The generation of the store that made this block. A block of an older generation belongs to a snapshot and is never written again.</summary>
    public readonly long Generation = generation;

    public byte[] Kinds = new byte[Rows];

    /// <summary>Numbers, and logical values as 1 or 0.</summary>
    public double[]? Numbers;

    /// <summary>The pool id of a text, the code of an error.</summary>
    public int[]? Codes;

    /// <summary>The style index; 0 is the default style, or no cell at all where nothing else is stored; <see cref="BlankStyle"/> says that the cell is there.</summary>
    public int[]? Styles;

    /// <summary>The formula id plus 1; 0 is none.</summary>
    public int[]? Formulas;

    public CellBlock Clone(long generation) => new(generation)
    {
        Kinds = (byte[])Kinds.Clone(),
        Numbers = (double[]?)Numbers?.Clone(),
        Codes = (int[]?)Codes?.Clone(),
        Styles = (int[]?)Styles?.Clone(),
        Formulas = (int[]?)Formulas?.Clone(),
    };

    public bool IsUsed(int index) => Kinds[index] != 0 || (Styles is not null && Styles[index] != 0) || FormulaAt(index) >= 0;

    /// <summary>The number of cells that are there.</summary>
    public int CountUsed()
    {
        if (Styles is null && Formulas is null)
        {
            return Rows - Kinds.AsSpan().Count((byte)0);
        }

        var count = 0;
        for (var i = 0; i < Rows; i++)
        {
            count += IsUsed(i) ? 1 : 0;
        }

        return count;
    }

    public int StyleAt(int index) => Styles is null ? 0 : Math.Max(0, Styles[index]);

    public int FormulaAt(int index) => Formulas is null ? -1 : Formulas[index] - 1;

    public CellValue ValueAt(int index, StringPool strings) => (CellKind)Kinds[index] switch
    {
        CellKind.Number => CellValue.Num(Numbers![index]),
        CellKind.Text => CellValue.Pooled(strings, Codes![index]),
        CellKind.Bool => CellValue.Bool(Numbers![index] != 0),
        CellKind.Error => CellValue.Err((CellError)Codes![index]),
        _ => default,
    };
}

/// <summary>The blocks of one column, copied on write like a block.</summary>
internal sealed class CellColumn(long generation, CellBlock?[] blocks)
{
    public readonly long Generation = generation;
    public CellBlock?[] Blocks = blocks;

    public CellBlock? BlockAt(int index) => index < Blocks.Length ? Blocks[index] : null;
}
