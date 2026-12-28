using System.Globalization;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What the results of formulas depend on besides the workbook: the culture that reads and writes numbers in texts, and the time.</summary>
public sealed record CalcOptions(CultureInfo Culture, Func<DateTime> Now)
{
    // The memory of one formula, counted over all it makes and never given back: past it there is no result.

    /// <summary>The most values the arrays of one formula have together.</summary>
    internal long MaxValuesHeld { get; init; } = 40_000_000;

    /// <summary>The most characters the texts one formula makes have together.</summary>
    internal long MaxCharactersHeld { get; init; } = 100_000_000;

    // What the cells of a workbook may come to when array formulas fill them, with all that is there already. Below what a file may hold, or it could not be saved any
    // more, and with some room left for what is typed after that.

    /// <summary>The most cells; a row with something of its own counts as one.</summary>
    internal long MaxCells { get; init; } = 40_000_000;

    /// <summary>The most blocks of 1,024 rows of a column that have a cell.</summary>
    internal int MaxCellBlocks { get; init; } = 200_000;
}
