using Engine.Common;

namespace Engine.CSharp.Functions;

/// <summary>A rectangle of cells on one sheet, zero-based and inclusive. Dynamic: made at run time (OFFSET, INDIRECT, a spill, ':' of two results), so its formula cells may not be calculated yet.</summary>
public readonly record struct Area(int Sheet, int R1, int C1, int R2, int C2, bool Dynamic = false)
{
    public int Rows => R2 - R1 + 1;
    public int Cols => C2 - C1 + 1;
    public bool IsSingle => R1 == R2 && C1 == C2;
    public bool Intersects(in Area o) => o.Sheet == Sheet && o.R1 <= R2 && o.R2 >= R1 && o.C1 <= C2 && o.C2 >= C1;
    public bool Contains(int sheet, int row, int col) => sheet == Sheet && row >= R1 && row <= R2 && col >= C1 && col <= C2;
}

/// <summary>A calculated array (rows by columns, row-major).</summary>
public sealed class ArrayVal(int rows, int cols, CellValue[] items)
{
    public readonly int Rows = rows, Cols = cols;
    public readonly CellValue[] Items = items;
    public CellValue this[int r, int c] => Items[r * Cols + c];
    public static ArrayVal Of(int rows, int cols) => new(rows, cols, new CellValue[rows * cols]);
}

public enum VTag : byte { Scalar, Array, Ref, Missing }

/// <summary>What an expression evaluates to: a scalar, an array, a reference, or a missing argument.</summary>
public readonly struct Val
{
    public readonly VTag Tag;
    public readonly CellValue S;
    public readonly ArrayVal? A;
    public readonly Area R;

    Val(VTag tag, CellValue s, ArrayVal? a, Area r) { Tag = tag; S = s; A = a; R = r; }

    public static Val Of(in CellValue v) => new(VTag.Scalar, v, null, default);
    public static Val Num(double d) => new(VTag.Scalar, CellValue.Num(d), null, default);
    public static Val Str(string s) => new(VTag.Scalar, CellValue.Str(s), null, default);
    public static Val Bool(bool b) => new(VTag.Scalar, CellValue.Bool(b), null, default);
    public static Val Err(ErrorKind e) => new(VTag.Scalar, CellValue.Err(e), null, default);
    public static Val Arr(ArrayVal a) => new(VTag.Array, default, a, default);
    public static Val Ref(in Area r) => new(VTag.Ref, default, null, r);
    public static readonly Val Missing = new(VTag.Missing, default, null, default);
    public static readonly Val Empty = new(VTag.Scalar, default, null, default);

    public bool IsError => Tag == VTag.Scalar && S.Kind == CellKind.Error;
    public bool IsMissing => Tag == VTag.Missing;
}

/// <summary>Where a formula is evaluated, and the slots of its LET names.</summary>
public readonly struct Ctx(int sheet, int row, int col, Val[]? locals)
{
    public readonly int Sheet = sheet, Row = row, Col = col;
    public readonly Val[]? Locals = locals;
}
