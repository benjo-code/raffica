namespace Raffica.Sheets.Model;

/// <summary>What a cell holds.</summary>
public enum CellKind : byte
{
    Empty,
    Number,
    Text,
    Bool,
    Error,
}

/// <summary>The error values of a cell (#NULL!, #DIV/0!, #VALUE!, #REF!, #NAME?, #NUM!, #N/A, #SPILL!, #CALC!).</summary>
public enum CellError : byte
{
    None,
    Null,
    Div0,
    Value,
    Ref,
    Name,
    Num,
    NA,
    Spill,
    Calc,
}

internal static class CellErrors
{
    /// <summary>
    /// Whether an error is newer than the file format. Excel refuses a file that names it: it writes #VALUE! with a record of its own beside it, and so does Sheets
    /// without the record.
    /// </summary>
    public static bool IsWithoutName(this CellError error) => error is CellError.Spill or CellError.Calc;
}

/// <summary>
/// The value of a cell. The default is an empty cell; a logical value is 1 or 0 in <see cref="Number"/>. A text that was read from a cell stays in the pool of its
/// workbook until <see cref="Text"/> is asked for, so reading many cells makes no string.
/// </summary>
public readonly record struct CellValue
{
    // The string of a text, or the pool that holds it; then the number is its id.
    private readonly object? _text;
    private readonly double _number;

    public CellValue(CellKind kind, double number, string? text, CellError error)
    {
        (Kind, Error) = (kind, error);
        (_text, _number) = (text, number);
    }

    private CellValue(StringPool pool, int id)
    {
        Kind = CellKind.Text;
        (_text, _number) = (pool, id);
    }

    public CellKind Kind { get; }

    public double Number => _text is StringPool ? 0 : _number;

    /// <summary>The text, null for a value of another kind. For one read from a cell this is <see cref="StringPool.TextOf"/>, with what it says about instances.</summary>
    public string? Text => _text is StringPool pool ? pool.TextOf((int)_number) : (string?)_text;

    /// <summary>The number of characters of <see cref="Text"/>, without making a string of a text that was read from a cell; 0 for a value of another kind.</summary>
    public int TextLength => Characters.Length;

    public CellError Error { get; }

    private ReadOnlySpan<char> Characters => _text is StringPool pool ? pool.SpanOf((int)_number) : (string?)_text;

    /// <summary>A number, which must be finite: a file has no form for another one, and a formula gives an error instead.</summary>
    public static CellValue Num(double number) => new(CellKind.Number, Finite(number, nameof(number)), null, CellError.None);

    public static CellValue Str(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(CellKind.Text, 0, text, CellError.None);
    }

    public static CellValue Bool(bool value) => new(CellKind.Bool, value ? 1 : 0, null, CellError.None);

    /// <summary>An error value; <see cref="CellError.None"/> is no error and throws.</summary>
    public static CellValue Err(CellError error) => error == CellError.None
        ? throw new ArgumentException("An error value needs an error.", nameof(error))
        : new(CellKind.Error, 0, null, error);

    /// <summary>The text of an entry of a pool.</summary>
    internal static CellValue Pooled(StringPool pool, int id) => new(pool, id);

    public bool Equals(CellValue other) => Kind == other.Kind && Error == other.Error && Number.Equals(other.Number)
        && (_text is null) == (other._text is null) && Characters.SequenceEqual(other.Characters);

    public override int GetHashCode() => HashCode.Combine(Kind, Number, Error, string.GetHashCode(Characters));

    internal static double Finite(double number, string parameter) =>
        double.IsFinite(number) ? number : throw new ArgumentOutOfRangeException(parameter, "A number of a cell must be finite.");
}
