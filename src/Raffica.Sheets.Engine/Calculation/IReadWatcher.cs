using Raffica.Sheets.Model;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What a calculation tells about the cells it reads.</summary>
internal interface IReadWatcher
{
    /// <summary>Asked before each block of cells; true ends the calculation without a result.</summary>
    bool IsInterrupted { get; }

    /// <summary>Told before the values of a range are read.</summary>
    void Reads(SheetId sheet, CellRange range);

    /// <summary>Whether the watcher itself is at work. What goes wrong there is no fault of the formula.</summary>
    bool IsAsked => false;
}

/// <summary>How a calculation ended.</summary>
internal enum Outcome
{
    Calculated,

    /// <summary>The formula has something that cannot be calculated: there is no result, and no value may stand in for one.</summary>
    Refused,

    /// <summary>A function threw an exception, which is a fault of the engine: there is no result, and it was counted.</summary>
    Failed,

    Interrupted,
}

/// <summary>Ends a calculation from wherever it is. No formula can catch it.</summary>
internal sealed class CalculationStoppedException(Outcome outcome) : Exception("The calculation has no result.")
{
    public Outcome Outcome { get; } = outcome;
}
