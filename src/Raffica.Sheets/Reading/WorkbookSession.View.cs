using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

// What is on screen: its formulas are calculated first, and only of its cells it is said what their values are worth.
internal sealed partial class WorkbookSession
{
    // Under the gate: what the grid said last. The worker has a copy, which it takes with each thing it does.
    private Shown _view = Shown.Nothing;
    private Shown _shown = Shown.Nothing;

    // Of the worker: what LookAtView saw last.
    private (Shown View, SheetScene? Scene) _looked = (Shown.Nothing, null);

    // Of the worker: the view of whose cells nothing could be said.
    private Shown _untold = Shown.Nothing;

    /// <summary>
    /// Says which cells of a sheet are on screen, without the frozen ones. The same ones again cost nothing, so whoever draws can say it with each frame.
    /// </summary>
    public void ShowView(SheetId sheet, CellRange view)
    {
        CheckSheet(sheet);
        var shown = new Shown(sheet, ViewFacts.OnSheet(view));
        lock (_gate)
        {
            if (_view == shown)
            {
                return;
            }

            _view = shown;
            if (_step is Step.CalculateView or Step.AnswerRules or Step.CalculateAll or Step.IndexTexts || (_step == Step.Read && Scene(sheet)?.Sheet.IsComplete == true))
            {
                // It goes on with the cells that are on screen now. The read of another sheet goes on where it was, and one of a text file is never the one of another sheet.
                _interrupt?.Cancel();
            }

            Wake();
        }
    }

    // Until the formulas were read nobody knows of one that has no value yet, or that the file wants to have calculated: so the view itself is asked.
    private bool HasViewToLookAt() =>
        _shown.Sheet != SheetId.None && !_isRestDue && HasFormulasToRead && Scene(_shown.Sheet) is { Sheet.IsComplete: true } scene && _looked != (_shown, scene);

    private void LookAtView()
    {
        var scene = Scene(_shown.Sheet)!;
        _looked = (_shown, scene);
        var cells = scene.Sheet.Cells;
        foreach (var part in ViewFacts.Parts(_shown.View, (scene.Sheet.FrozenFrom, scene.Sheet.FrozenTo)))
        {
            for (var col = part.First.Col; col <= Math.Min(part.Last.Col, cells.ColumnCount - 1); col++)
            {
                for (var row = part.First.Row; row <= Math.Min(part.Last.Row, scene.Sheet.UsedRows - 1); row++)
                {
                    if (cells.Formula(row, col) >= 0 && cells.KindOf(row, col) == CellKind.Empty)
                    {
                        AskForCalculation();
                        SetStatus();
                        return;
                    }
                }
            }
        }
    }

    private bool HasViewToTell() =>
        _shown.Sheet != SheetId.None && _shown != _untold && HasMarks && Scene(_shown.Sheet) is { Sheet.IsComplete: true } scene && !scene.Facts.Area.Contains(_shown.View);

    private void TellAboutView()
    {
        ReadyCalculator();
        PublishChanged([]);
        if (!Scene(_shown.Sheet)!.Facts.Area.Contains(_shown.View))
        {
            // It could not be done, and is not tried again for the same cells.
            _untold = _shown;
        }
        else if (Scene(_shown.Sheet)!.Facts.Marks.Any(mark => mark.Value == CellMark.Waiting && _shown.View.Contains(mark.Key)))
        {
            (_isViewDue, _viewPart) = (true, 0);
        }
    }

    // Whether nobody knows what an edit has reached, as it may have done so through a sheet that is still to be read.
    private bool AllWait => _hasChanged && HasSheetsToRead;

    // Whether a cell can have a mark. While something is due any can, whatever the calculator says of the formulas it has read.
    private bool HasMarks => _isRestDue || _calculator?.HasNotCurrent == true;

    /// <summary>
    /// What is known of a sheet. While something waits nothing is asked of one that is not in view, and nothing is said: the next <see cref="ShowView"/> asks. While sheets
    /// are still to be read nobody knows what an edit reaches through their formulas, so every formula waits, as the calculator has it with formulas it has not read yet.
    /// </summary>
    private ViewFacts FactsOf(SheetId sheet, GridSheet captured, ConditionalRules rules)
    {
        _seams.BeforeScene?.Invoke(sheet);
        var facts = MarksOf(sheet, captured);
        return captured.IsComplete && AnswersToShow(sheet, rules.Formulas) is { } answers ? facts with { Answers = answers } : facts;
    }

    private ViewFacts MarksOf(SheetId sheet, GridSheet captured) =>
        !captured.IsComplete ? ViewFacts.None
        : !HasMarks ? ViewFacts.AllCurrent
        : _calculator is null || _isSheetNew || sheet != _shown.Sheet ? ViewFacts.None
        : ViewFacts.Of(_calculator, sheet, _shown.View, (captured.FrozenFrom, captured.FrozenTo), AllWait);

    /// <summary>The cells of a sheet that are on screen; <see cref="SheetId.None"/> stands for no sheet.</summary>
    private readonly record struct Shown(SheetId Sheet, CellRange View)
    {
        public static Shown Nothing { get; } = new(SheetId.None, default);
    }
}
