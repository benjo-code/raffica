namespace Raffica.Sheets.Reading;

internal enum CalcPhase
{
    /// <summary>Nothing waits.</summary>
    Idle,

    /// <summary>Formulas wait and are calculated, or the colour rules are brought up to the new values.</summary>
    Calculating,

    /// <summary>Formulas wait for the user, who calculates by hand (<see cref="WorkbookSession.CalculateNowAsync"/>).</summary>
    WaitsForUser,
}

/// <param name="Phase">What is done about the formulas that wait.</param>
/// <param name="NotCurrent">The cells whose value is not the one it should be, though nothing waits: they cannot be calculated, or are in a circle.</param>
/// <param name="IsManual">Whether the workbook is calculated only when the user asks.</param>
internal sealed record CalcStatus(CalcPhase Phase, int NotCurrent, bool IsManual)
{
    /// <summary>
    /// Whether cells may be outdated of which nobody can say it, because something was changed and a sheet cannot be read or has cells whose formulas were lost: then
    /// not all is current, whatever <see cref="NotCurrent"/> says.
    /// </summary>
    public bool HasUnknown { get; init; }

    public static CalcStatus Idle { get; } = new(CalcPhase.Idle, 0, false);
}

/// <summary>What can be said of the whole workbook beside its scenes. Immutable: any thread may read it.</summary>
/// <param name="State">The number of the workbook as the edits have left it: the same one again after an undo. 0 before the first edit.</param>
/// <param name="CanUndo">Whether an edit can be taken back.</param>
/// <param name="CanRedo">Whether an edit that was taken back can be made again.</param>
/// <param name="HasReadAll">Whether every sheet of cells was read to its end. Stays false when one of them cannot be read.</param>
/// <param name="Calculation">Where the calculation is.</param>
internal sealed record EditStatus(long State, bool CanUndo, bool CanRedo, bool HasReadAll, CalcStatus Calculation)
{
    /// <summary>Whether a sheet is shown as it was before the last changes, because its scene could not be made. They are in the workbook, and are shown when a later scene can be.</summary>
    public bool HasUnshown { get; init; }

    /// <summary>The number of the workbook that is in the file: the one it was opened with, or the last one that was saved.</summary>
    public long SavedState { get; init; }

    /// <summary>Whether the workbook is another one than that of the file.</summary>
    public bool IsDirty => State != SavedState;

    public static EditStatus Empty { get; } = new(0, false, false, false, CalcStatus.Idle);
}
