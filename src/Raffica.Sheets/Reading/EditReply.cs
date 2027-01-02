using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <summary>What has to be read before an edit can be made.</summary>
internal enum EditNeeds
{
    /// <summary>The sheet the edit is for.</summary>
    Sheet,

    /// <summary>Every sheet: for an edit that moves cells, which the formulas of all sheets follow. A sheet that cannot be read is not waited for; the editor refuses then.</summary>
    AllSheets,
}

/// <summary>What became of an edit.</summary>
/// <param name="Outcome">As the editor gave it. <see cref="EditOutcome.LeftOut"/> and the refusal are to be said to the user.</param>
/// <param name="Sheet">The sheet that was edited: of an undo or redo the one of its step, of a change of the sheets the one to be shown, else the one that was asked for, <see cref="SheetId.None"/> when there was none.</param>
/// <param name="State">The number of the workbook after it, that of the scenes that show the edit (<see cref="SheetScene.State"/>).</param>
/// <param name="Reason">Why the formula that was typed into the one edited cell can have no result, None for any other cell.</param>
internal sealed record EditReply(EditOutcome Outcome, SheetId Sheet, long State, NotSupported Reason)
{
    /// <summary>How long the worker took, from its start on the edit to the scenes that show it, in milliseconds. 0 for one that was refused.</summary>
    public double WorkerMs { get; init; }
}
