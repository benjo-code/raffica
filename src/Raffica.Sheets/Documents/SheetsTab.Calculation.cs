using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Documents;

/// <summary>What the window says of the calculation of a file.</summary>
/// <param name="Phase">What is done about the cells that wait; <see cref="CalcPhase.Idle"/> also as long as they have waited for a moment only.</param>
/// <param name="NotCurrent">The cells whose value is not the one it should be though nothing waits: during a calculation those of before it.</param>
/// <param name="HasUnknown">Whether there may be more of them of which nobody can say it.</param>
/// <param name="IsManual">Whether the workbook is calculated only when the user asks.</param>
/// <param name="HasUnshown">Whether a sheet is shown as it was before the last changes (<see cref="EditStatus.HasUnshown"/>).</param>
internal readonly record struct ShownCalculation(CalcPhase Phase, int NotCurrent, bool HasUnknown, bool IsManual, bool HasUnshown);

// Nearly every edit is calculated before its scene is there, and the others a moment later. Something is said, and the old values turn gray, only when it takes longer.
internal sealed partial class SheetsTab
{
    // Set while cells wait.
    private IDisposable? _calculating;
    private bool _isWaitShown;

    /// <summary><see cref="Changed"/> tells of another one.</summary>
    public ShownCalculation Calculation { get; private set; }

    private void FollowCalculation()
    {
        var status = Session.Status.Calculation;
        if (status.Phase == CalcPhase.Idle)
        {
            _calculating?.Dispose();
            (_calculating, _isWaitShown) = (null, false);
        }
        else
        {
            _calculating ??= _runLater(
                () =>
                {
                    _isWaitShown = true;
                    OnArrived();
                },
                s_quietTime);
        }

        // A stale cell can be one that waits meanwhile, so the count would go up and down with each calculation.
        var isCounted = status.Phase != CalcPhase.Calculating;
        Calculation = new ShownCalculation(
            _isWaitShown ? status.Phase : CalcPhase.Idle,
            isCounted ? status.NotCurrent : Calculation.NotCurrent,
            isCounted ? status.HasUnknown : Calculation.HasUnknown,
            status.IsManual,
            Session.Status.HasUnshown);
        View.Cells.ShowsWaiting = _isWaitShown;
    }

    private void ForgetCalculation()
    {
        _calculating?.Dispose();
        (_calculating, _isWaitShown, Calculation) = (null, false, default);
    }
}
