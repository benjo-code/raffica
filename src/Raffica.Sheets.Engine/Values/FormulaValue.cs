using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Values;

internal enum FormulaValueKind : byte
{
    Scalar,
    Reference,
    Array,
    Omitted,
}

/// <summary>
/// What an evaluation passes around: a single value, a reference to a range of a sheet, an array, or an argument that was left out. Making one allocates
/// nothing. The default is an empty value. Asking for the content of another kind throws.
/// </summary>
internal readonly struct FormulaValue
{
    private readonly CellValue _scalar;
    private readonly ValueArray? _array;
    private readonly CellRange _range;
    private readonly int _sheet;

    private FormulaValue(FormulaValueKind kind, CellValue scalar = default, ValueArray? array = null, int sheet = 0, CellRange range = default)
    {
        Kind = kind;
        (_scalar, _array, _sheet, _range) = (scalar, array, sheet, range);
    }

    public static FormulaValue Omitted => new(FormulaValueKind.Omitted);

    public FormulaValueKind Kind { get; }

    /// <summary>
    /// Whether nothing is given where a function wants an array: an argument that was left out, or the empty value that is left of an empty cell (<c>+A1</c>). A
    /// reference to an empty cell is an array of one value.
    /// </summary>
    public bool IsNothing => Kind == FormulaValueKind.Omitted || (Kind == FormulaValueKind.Scalar && _scalar.Kind == CellKind.Empty);

    public CellValue Scalar => Kind == FormulaValueKind.Scalar ? _scalar : throw WrongKind();

    public ValueArray Array => Kind == FormulaValueKind.Array ? _array! : throw WrongKind();

    /// <summary>The index of the sheet of a reference in <see cref="Workbook.Sheets"/>.</summary>
    public int Sheet => Kind == FormulaValueKind.Reference ? _sheet : throw WrongKind();

    public CellRange Range => Kind == FormulaValueKind.Reference ? _range : throw WrongKind();

    public static FormulaValue Of(in CellValue scalar) => new(FormulaValueKind.Scalar, scalar);

    public static FormulaValue Of(ValueArray array)
    {
        ArgumentNullException.ThrowIfNull(array);
        return new(FormulaValueKind.Array, array: array);
    }

    public static FormulaValue OfReference(int sheet, CellRange range) => new(FormulaValueKind.Reference, sheet: sheet, range: range);

    public static FormulaValue Error(CellError error) => Of(CellValue.Err(error));

    private InvalidOperationException WrongKind() => new($"The value is of the kind {Kind}.");
}
