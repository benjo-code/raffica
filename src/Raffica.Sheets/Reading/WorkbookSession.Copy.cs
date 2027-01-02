using Raffica.Sheets.Editing;
using Raffica.Sheets.Editing.Clipboard;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

// What the clipboard gets of the cells. It is made by the worker, behind the edits before it, so that it is what the user saw or was about to see.
internal sealed partial class WorkbookSession
{
    /// <summary>
    /// Gives cells as a text and as a fragment, as they are behind every edit that was sent before. Their results are calculated first, also when the user calculates by hand;
    /// edits that are sent meanwhile wait. A result that is not right all the same is never written as if it were: there is no text then. The task always ends: with
    /// <paramref name="token"/> and with <see cref="Dispose"/> it is cancelled, and when the sheet cannot be read it throws that failure. One that was deleted gives nothing.
    /// </summary>
    public Task<ClipContent> CopyOutAsync(SheetId sheet, CellRange range, CancellationToken token = default)
    {
        CheckSheet(sheet);
        if (_outline.TrySheet(sheet, out var entry) && entry.Kind != SheetKind.Cells)
        {
            return Task.FromResult(new ClipContent(null, null, null));
        }

        lock (_gate)
        {
            // As long as every result is that of the file, the sheets that are still to come say nothing new.
            var isAsInFile = _jobs.Count == 0 && _step != Step.Job && _status.Calculation.Phase == CalcPhase.Idle;
            return Add(new Job<ClipContent>(sheet, () => CopyOut(sheet, range, token)) { Needs = isAsInFile ? EditNeeds.Sheet : EditNeeds.AllSheets });
        }
    }

    private ClipContent CopyOut(SheetId sheet, CellRange range, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!_workbook.TrySheet(sheet, out _))
        {
            return new ClipContent(null, null, null);
        }

        var calculator = ReadyCalculator();
        if (!_workbook.IsTruncated)
        {
            CalculateRange(calculator, sheet, range, token);
        }

        // A formula that reads itself is 0, as in Excel, but not with iterative calculation.
        var hasOldResults = calculator.HasUntoldIn(sheet, range)
            || calculator.NotCurrentIn(sheet, range, AllWait).Values.Any(static state => state is CellState.Waiting or CellState.Stale);
        return new ClipContent(
            hasOldResults ? null : TabText.Write(_workbook, sheet, range, _culture), CellFragment.Write(_workbook, calculator, sheet, range), Guid.NewGuid())
        {
            State = _editor!.State,
            File = _csv,
            HasOldResults = hasOldResults,
        };
    }

    // It shows what it has from time to time, as every calculation does, but nothing else comes in between.
    private void CalculateRange(Calculator calculator, SheetId sheet, CellRange range, CancellationToken token)
    {
        try
        {
            var (piece, fewest, end) = (PublishMs, long.MaxValue, _clock() + PublishMs);
            bool Pause() => token.IsCancellationRequested || _stop.IsCancellationRequested || _clock() >= end;
            while (!calculator.RunView(Pause, sheet, range))
            {
                token.ThrowIfCancellationRequested();
                _stop.Token.ThrowIfCancellationRequested();
                PublishChanged([]);
                Tell();
                piece = calculator.WaitingCells < fewest ? PublishMs : piece * 2;
                (fewest, end) = (Math.Min(fewest, calculator.WaitingCells), _clock() + piece);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GiveUpCalculation();
        }

        FollowResults();
        PublishChanged([]);
    }
}
