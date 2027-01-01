using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

// The calculation, in pieces between everything else the worker does. It begins when an edit, the user, a file that asks for it or a formula without a value makes it
// due, never because a file was opened: then the formulas are only read, so that the first edit finds that done.
internal sealed partial class WorkbookSession
{
    /// <summary>How long an edit calculates before its scene is published, in milliseconds. Most are done then, and the user sees one change and not two.</summary>
    private const double EditMs = 8;

    /// <summary>The least time between two scenes of a calculation.</summary>
    private const double PublishMs = 100;

    // Of the worker alone.
    private Calculator? _calculator;

    // Whether a sheet was read to its end, or found to be damaged, that the calculator has not been told of, and whether anything is another than in the file.
    private bool _isSheetNew;
    private bool _hasChanged;

    // What is due: the formulas in view first, whose parts are done one after the other, then all the others. Both stay due while the user calculates by hand.
    private bool _isViewDue;
    private bool _isRestDue;
    private Shown _calculatedView = Shown.Nothing;
    private int _viewPart;

    // Whether somebody asked for the calculation that is due, by hand or in the file; and whether the calculator failed at it and is not asked again before something else is.
    private bool _isAsked;
    private bool _hasGivenUp;
    private double _lastPublished;

    // How long the next piece may take, and the fewest cells that waited behind one. A formula that is interrupted begins anew, so one that takes longer than a piece
    // would never be done: after each piece that got nowhere the next may take twice as long.
    private double _pieceMs = PublishMs;
    private long _fewestWaiting = long.MaxValue;

    // The sheets whose colour rules still go by former values.
    private readonly HashSet<int> _rulesDue = [];

    private int _faultsBefore;
    private volatile int _faults;

    // Under the gate: who waits for the end of the calculation.
    private readonly List<TaskCompletionSource> _calculated = [];

    /// <summary>
    /// For tests and tools, which fail when it is not 0: how often the editor, the calculator or the session met with an exception that nobody expected. No value is wrong
    /// for it; the cells wait, or are said to be stale.
    /// </summary>
    internal int Faults => _faults;

    private bool MayCalculate => !_hasGivenUp && (_isAsked || !_workbook.Calc.Manual);

    private bool HasFormulasToRead => !_hasGivenUp && (_calculator is null || _isSheetNew || !_calculator.IsPrepared);

    /// <summary>
    /// Calculates what waits, and the formulas that go by the time, also when the user calculates by hand. The task ends when nothing waits any more; with
    /// <see cref="Dispose"/> it is cancelled.
    /// </summary>
    public async Task CalculateNowAsync() => await (await Add(new Job<Task>(-1, CalculateNow)).ConfigureAwait(false)).ConfigureAwait(false);

    /// <summary>
    /// Whether the workbook is calculated only when the user asks (<see cref="CalculateNowAsync"/>). It belongs to the file and is saved with the
    /// next save, but it is no edit: it is not taken back with one, and <see cref="EditStatus.State"/> stays, so the switch alone does not turn Save on.
    /// </summary>
    public Task SetManualAsync(bool isManual) => Add(new Job<bool>(
        -1,
        () =>
        {
            SetCalc(isManual);
            _calculator?.FindWaiting();
            SetStatus();
            return true;
        }));

    private void SetCalc(bool isManual)
    {
        if (_workbook.Calc.Manual != isManual)
        {
            _workbook.Calc = _workbook.Calc with { Manual = isManual };
        }
    }

    private Task CalculateNow()
    {
        if (_workbook.IsTruncated)
        {
            return Task.CompletedTask;
        }

        ReadyCalculator().Renew();
        AskForCalculation();
        OutdateAnswers();
        _isAsked = _hasChanged = true;
        SetStatus();
        var calculated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_isDisposed)
            {
                calculated.SetCanceled(CancellationToken.None);
            }
            else
            {
                _calculated.Add(calculated);
            }
        }

        return calculated.Task;
    }

    // For a file that was opened a moment ago. One that asks for a calculation gets it, whoever calculates later: its values can be of any age.
    private void BeginCalculation()
    {
        (_published, _outlinedTables) = (new (long, long)[_workbook.Sheets.Count], new IReadOnlyList<SheetTable>?[_workbook.Sheets.Count]);
        _isRestDue = _isAsked = _workbook.Calc.AsksForCalculation && !_workbook.IsTruncated;
        _isViewDue = _isRestDue;
        SetStatus();
    }

    private void AskForCalculation() => (_isViewDue, _isRestDue, _hasGivenUp, _viewPart, _fewestWaiting) = (true, true, false, 0, long.MaxValue);

    /// <summary>Reads the formulas and calculates what is due, until it is done or something else is to be done, and publishes what there is from time to time.</summary>
    /// <param name="all">Not only what is in view.</param>
    private void Calculate(bool all)
    {
        bool isDone;
        do
        {
            isDone = CalculateUntil(_lastPublished + _pieceMs, all);
            if (!isDone && _token.IsCancellationRequested)
            {
                // What was calculated is published with the next piece, or with the edit that comes first.
                return;
            }

            var waiting = _calculator?.WaitingCells ?? 0;
            _pieceMs = isDone || waiting < _fewestWaiting ? PublishMs : _pieceMs * 2;
            _fewestWaiting = Math.Min(_fewestWaiting, waiting);
            if (isDone)
            {
                FollowResults();
            }

            PublishChanged([]);
            Tell();
        }
        while (!isDone);
    }

    // Behind everything the worker does, as an edit can calculate all there is, and a file can turn out to be one that is not calculated.
    private void EndCalculation()
    {
        if (_isRestDue && !_hasGivenUp)
        {
            return;
        }

        lock (_gate)
        {
            _calculated.ForEach(calculated => calculated.TrySetResult());
            _calculated.Clear();
        }
    }

    // True when nothing is left to do that may be done now.
    private bool CalculateUntil(double end, bool all)
    {
        try
        {
            var calculator = ReadyCalculator();
            bool Pause() => _token.IsCancellationRequested || _clock() >= end;
            if (!calculator.Prepare(Pause))
            {
                return false;
            }

            // Now it is known which formulas have no value at all.
            if (all && !_isRestDue && calculator.WaitingCells > 0)
            {
                AskForCalculation();
            }

            if (!MayCalculate)
            {
                calculator.FindWaiting();
                return true;
            }

            if (_calculatedView != _shown)
            {
                (_calculatedView, _viewPart, _isViewDue) = (_shown, 0, _isViewDue || _isRestDue);
            }

            IReadOnlyList<CellRange> parts = _shown.Sheet >= 0 && Scene(_shown.Sheet)?.Sheet is { IsComplete: true } sheet
                ? ViewFacts.Parts(_shown.View, (sheet.FrozenFrom, sheet.FrozenTo))
                : [];
            for (; _isViewDue && _viewPart < parts.Count; _viewPart++)
            {
                if (!calculator.RunView(Pause, _shown.Sheet, parts[_viewPart]))
                {
                    return false;
                }
            }

            _isViewDue = false;
            if (all && _isRestDue)
            {
                if (!(parts.Count > 0 ? calculator.Run(Pause, _shown.Sheet, parts[^1]) : calculator.Run(Pause)))
                {
                    return false;
                }

                (_isRestDue, _isAsked) = (false, false);
            }

            return true;
        }
        catch (Exception)
        {
            GiveUpCalculation();
            return true;
        }
    }

    /// <summary>Whether what waits goes on to wait for the user.</summary>
    private bool IsByHand => _workbook.Calc.Manual && !_isAsked && !_hasGivenUp;

    // What was typed in the last edits and took longer than an edit may.
    private void CalculateEntered()
    {
        if (Enter(() => _token.IsCancellationRequested, []))
        {
            FollowResults();
            PublishChanged([]);
        }
    }

    private bool Enter(Func<bool> pause, IReadOnlyList<(int Sheet, CellRange Range)> changed)
    {
        try
        {
            return ReadyCalculator().RunEntered(pause, changed);
        }
        catch (Exception)
        {
            GiveUpCalculation();
            return true;
        }
    }

    // A fault of the engine must not cost the user the workbook. It begins anew, and as long as nobody asks again the values are said to wait.
    private void GiveUpCalculation()
    {
        _faultsBefore++;
        _calculator?.Reset();
        _calculator?.MarkAll();
        (_isViewDue, _isRestDue, _isAsked, _hasGivenUp) = (true, true, false, true);
    }

    // Behind the calculation, whose values they go by. The sheet in view comes first.
    private void PrepareRules()
    {
        foreach (var index in _rulesDue.OrderBy(sheet => sheet != _shown.Sheet).ToList())
        {
            try
            {
                Prepare(Scene(index)!.Rules, index, _token);
            }
            catch (OperationCanceledException) when (_token.IsCancellationRequested)
            {
                return;
            }

            PublishScene(_workbook.Sheets[index], int.MaxValue, preparesRules: false);
            SetStatus();
            Tell();
        }
    }

    // Rules that fail are not applied until a value has changed, and it is said that they are not.
    private void Prepare(ConditionalRules rules, int sheet, CancellationToken token)
    {
        if (rules.IsPrepared)
        {
            return;
        }

        try
        {
            _seams.BeforeRules?.Invoke(sheet);
            rules.Prepare(token);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            _faultsBefore++;
            rules.GiveUp();
        }
    }

    private CalcStatus CalculationStatus()
    {
        var waits = _isRestDue && !MayCalculate && _calculator is { } calculator && (_hasGivenUp || !calculator.IsPrepared || calculator.WaitingCells > 0);
        var phase = waits ? CalcPhase.WaitsForUser
            : (_isRestDue && MayCalculate) || _rulesDue.Count > 0 ? CalcPhase.Calculating
            : CalcPhase.Idle;
        return new CalcStatus(phase, _calculator?.NotCurrentCells ?? 0, _workbook.Calc.Manual) { HasUnknown = _calculator?.HasUnknown ?? false };
    }
}
