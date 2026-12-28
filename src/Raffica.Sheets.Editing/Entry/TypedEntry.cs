using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Entry;

/// <summary>What a typed text becomes in a cell.</summary>
/// <param name="Value">The value; empty for a formula, and for an empty text, which empties the cell.</param>
/// <param name="Formula">The formula in the form of the file, without "=".</param>
/// <param name="NumberFormatCode">The number format the cell gets, so that the value is shown as it was typed; null when it keeps its own.</param>
/// <param name="KeptAsText">
/// Whether the text looks like a number, a date, a logical value or an error, which another program may make of it, and is a text because it would be shown otherwise.
/// </param>
public sealed record TypedEntry(CellValue Value, string? Formula, string? NumberFormatCode, bool KeptAsText)
{
    /// <summary>Why a typed formula cannot be read. Unless it is <see cref="FormulaProblem.None"/> there is nothing to enter.</summary>
    public FormulaProblem Problem { get; init; }
}
