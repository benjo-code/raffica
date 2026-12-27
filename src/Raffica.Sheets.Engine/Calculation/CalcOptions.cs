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
}
