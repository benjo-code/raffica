using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Formulas;

/// <summary>A parsed formula with what is known of it before it is calculated.</summary>
internal sealed class FormulaTree
{
    public static readonly FormulaTree Unreadable = Unsupported(NotSupported.Unreadable);

    public static readonly FormulaTree DataTable = Unsupported(NotSupported.DataTable);

    public required Node Root { get; init; }

    /// <summary>
    /// Every reference in the text, those of the names it uses included, and what it reads besides (<see cref="ReadAreas"/>). No cell that it reads is
    /// missing unless <see cref="IsVolatile"/> is set or "#" stands for it. They may hold cells that it does not read, even the one that the formula is in: whether
    /// it is a circular reference is told by what it does read and not by these.
    /// </summary>
    public required IReadOnlyList<Reference> References { get; init; }

    /// <summary>
    /// Whether any change may change its result: it has a volatile function, or what it reads is known only when it is calculated, or not at all.
    /// </summary>
    public bool IsVolatile { get; init; }

    /// <summary>Whether "#" is in it: it may read more cells than its references have, those that the array formula of one of them fills.</summary>
    public bool ReadsSpills { get; init; }

    /// <summary>
    /// The names it asks the workbook for, whether they are there or not, in any case: defined names and tables, sheets with "!" behind them, and functions that Sheets
    /// does not know, because a name can be called like one. <see cref="WorkbookNames.SheetList"/> when it asks for the list of sheets.
    /// </summary>
    public IReadOnlyCollection<string> Names { get; init; } = [];

    /// <summary>Whether the whole formula stands in parentheses: Excel then leaves a sum that nearly cancels as it is.</summary>
    public bool IsEnclosed { get; init; }

    /// <summary>Anything but None: the tree must not be calculated.</summary>
    public NotSupported NotSupported { get; init; }

    /// <summary>The first function that <see cref="FunctionTable"/> does not have, in upper case and without prefixes.</summary>
    public string? UnknownFunction { get; init; }

    /// <summary>The number of slots that the LET names of the tree need.</summary>
    public int LocalCount { get; init; }

    private static FormulaTree Unsupported(NotSupported why) =>
        new() { Root = new ConstantNode(CellValue.Err(CellError.Name)), References = [], IsVolatile = true, NotSupported = why };
}
