using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

internal enum TokenKind : byte
{
    End,
    Number,
    Text,
    Logical,
    Error,
    Reference,
    Name,

    /// <summary>A word with "(" right behind it.</summary>
    Function,

    /// <summary>A whole external reference, structured reference or sheet span.</summary>
    Unsupported,
    Operator,
    Open,
    Close,
    Comma,
    Semicolon,
    OpenBrace,
    CloseBrace,
}

/// <summary>A row, column or cell as written; -1 for the part that a column or row does not have.</summary>
internal readonly record struct RefPart(int Row, int Col, bool FixedRow, bool FixedColumn);

/// <summary>A token with its place in the text.</summary>
internal readonly record struct Token
{
    public required TokenKind Kind { get; init; }

    public required int Start { get; init; }

    public required int Length { get; init; }

    public bool SpaceBefore { get; init; }

    /// <summary>The word of a name or function, the content of a text constant, or the operator.</summary>
    public string Text { get; init; }

    /// <summary>The sheet in front of a reference or name, without quotes. What stands in front of anything else is only in the text.</summary>
    public string? Sheet { get; init; }

    /// <summary>
    /// The place behind the sheet, the sheets or the workbook in front of a reference, a name, "#REF!" or what is not supported; <see cref="Start"/> when none stands there.
    /// </summary>
    public int TargetStart { get; init; }

    public double Number { get; init; }

    public CellError Error { get; init; }

    public RefPart First { get; init; }

    public RefPart Last { get; init; }

    public NotSupported Unsupported { get; init; }

    /// <summary>
    /// How many characters from <see cref="Start"/> on are a sheet that has no quotes though it holds other signs than a name may ("x–y!A1"). Excel writes some such
    /// sheets without quotes; not all of them can be read so.
    /// </summary>
    public int BareSheet { get; init; }

    /// <summary>"#REF!A1": a file of Excel may hold it, nobody can type it.</summary>
    public bool IsFileOnly { get; init; }

    public int End => Start + Length;
}
