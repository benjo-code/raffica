namespace Engine.Common;

public enum CellKind : byte { Empty, Number, Text, Bool, Error }

public enum ErrorKind : byte { None, Null, Div0, Value, Ref, Name, Num, NA, Spill, Calc }

/// <summary>A cell's value as both candidates and the checks see it: a number, a text, a logical, an error or nothing.</summary>
public readonly record struct CellValue(CellKind Kind, double Number, string? Text, ErrorKind Error)
{
    public static readonly CellValue Empty = default;
    public static CellValue Num(double n) => new(CellKind.Number, n, null, ErrorKind.None);
    public static CellValue Str(string s) => new(CellKind.Text, 0, s, ErrorKind.None);
    public static CellValue Bool(bool b) => new(CellKind.Bool, b ? 1 : 0, null, ErrorKind.None);
    public static CellValue Err(ErrorKind e) => new(CellKind.Error, 0, null, e);

    public bool IsEmpty => Kind == CellKind.Empty;

    public override string ToString() => Kind switch
    {
        CellKind.Empty => "(empty)",
        CellKind.Number => Number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        CellKind.Text => Text ?? "",
        CellKind.Bool => Number != 0 ? "TRUE" : "FALSE",
        _ => ErrorText.Of(Error),
    };
}

/// <summary>A cell address, zero-based: sheet index in workbook order, row, column.</summary>
public readonly record struct CellRef(int Sheet, int Row, int Col);

/// <summary>One cell of the input: its value (for a formula the cached result) and the formula text without '=' (shared formulas expanded).</summary>
public readonly record struct CellInput(int Row, int Col, CellValue Value, string? Formula);

public sealed record SheetInput(string Name, IReadOnlyList<CellInput> Cells);

/// <summary>Sheets in workbook order, and the defined names (a name local to a sheet is keyed "Sheet!name").</summary>
public sealed record WorkbookInput(IReadOnlyList<SheetInput> Sheets, IReadOnlyDictionary<string, string> Names);

/// <summary>The range a dynamic-array formula spilled into, as the file says (the anchor is its top left cell).</summary>
public readonly record struct SpillInfo(int Sheet, int Row, int Col, int Rows, int Cols)
{
    public bool Contains(int sheet, int row, int col) => sheet == Sheet && row >= Row && row < Row + Rows && col >= Col && col < Col + Cols;
}

/// <summary>What <see cref="WorkbookLoader.ReadFull"/> found: the engine's input, the spill ranges and the cached values of the spilled cells (which are results, not inputs).</summary>
public sealed record LoadedWorkbook(WorkbookInput Input, IReadOnlyList<SpillInfo> Spills, IReadOnlyList<(int Sheet, CellInput Cell)> SpilledCells);

public static class ErrorText
{
    public static string Of(ErrorKind e) => e switch
    {
        ErrorKind.Null => "#NULL!",
        ErrorKind.Div0 => "#DIV/0!",
        ErrorKind.Value => "#VALUE!",
        ErrorKind.Ref => "#REF!",
        ErrorKind.Name => "#NAME?",
        ErrorKind.Num => "#NUM!",
        ErrorKind.NA => "#N/A",
        ErrorKind.Spill => "#SPILL!",
        ErrorKind.Calc => "#CALC!",
        _ => "#?",
    };

    /// <summary>Excel's error literal to the kind; an error the enum does not name (#GETTING_DATA, #FIELD!, ...) reads as #VALUE!.</summary>
    public static ErrorKind Parse(ReadOnlySpan<char> s)
    {
        if (s.Equals("#NULL!", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Null;
        if (s.Equals("#DIV/0!", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Div0;
        if (s.Equals("#VALUE!", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Value;
        if (s.Equals("#REF!", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Ref;
        if (s.Equals("#NAME?", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Name;
        if (s.Equals("#NUM!", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Num;
        if (s.Equals("#N/A", StringComparison.OrdinalIgnoreCase)) return ErrorKind.NA;
        if (s.Equals("#SPILL!", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Spill;
        if (s.Equals("#CALC!", StringComparison.OrdinalIgnoreCase)) return ErrorKind.Calc;
        return ErrorKind.Value;
    }

    public static readonly string[] Literals = ["#NULL!", "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A", "#SPILL!", "#CALC!", "#GETTING_DATA", "#FIELD!", "#BLOCKED!", "#CONNECT!", "#BUSY!", "#UNKNOWN!"];
}
