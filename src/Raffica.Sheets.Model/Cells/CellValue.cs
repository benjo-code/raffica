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

/// <summary>The value of a cell. The default is an empty cell; a logical value is 1 or 0 in <see cref="Number"/>.</summary>
public readonly record struct CellValue(CellKind Kind, double Number, string? Text, CellError Error)
{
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

    internal static double Finite(double number, string parameter) =>
        double.IsFinite(number) ? number : throw new ArgumentOutOfRangeException(parameter, "A number of a cell must be finite.");
}
