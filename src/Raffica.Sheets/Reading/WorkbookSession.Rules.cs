using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

// The colour rules that need the engine. They are asked for the cells in view, behind the scene that shows an edit and in pieces between everything else, so an edit does
// not wait for them and a sheet with a million rows costs what is on screen.
internal sealed partial class WorkbookSession
{
    // Of the worker: what was found out, for which sheet; and what is being found out.
    private RuleAnswers? _answers;
    private SheetId _answersSheet;
    private RuleAsker? _asker;
    private SheetId _askerSheet;

    // The values that each of the two goes by: the revision of the cells of each sheet that was there.
    private Dictionary<SheetId, long> _answersFrom = [];
    private Dictionary<SheetId, long> _askerFrom = [];

    // Whether they are to be asked again as some were not known, and since when they go by former values, which some of them do then.
    private bool _isAskingAgain;
    private double? _outdatedSince;

    /// <summary>For tests: how many answers were found out, one for each rule and cell.</summary>
    internal long AskedRules { get; private set; }

    /// <summary>A value has changed, or the time that a formula can go by. The former colours stay for a moment, as those of all other rules do.</summary>
    private void OutdateAnswers()
    {
        _asker = null;
        if (_answers is not null)
        {
            _outdatedSince ??= _clock();
        }
    }

    /// <summary>Something is there that was missing. What is known already stays right.</summary>
    private void AskAgainForUnknown()
    {
        _isAskingAgain |= _answers is { HasUnknown: true };
        _asker = _asker is { HasUnknown: true } ? null : _asker;
    }

    /// <summary>
    /// A calculation has ended. It can have changed a value of which nobody knew that it was old, so whenever there is another one than the rules go by they are asked anew.
    /// </summary>
    private void FollowResults()
    {
        if (_answers is not null && HasOtherValues(_answersFrom))
        {
            OutdateAnswers();
        }
        else
        {
            AskAgainForUnknown();
        }
    }

    private bool HasOtherValues(Dictionary<SheetId, long> before) =>
        before.Any(each => !_workbook.TrySheet(each.Key, out var sheet) || sheet.Cells.Revision != each.Value);

    private RuleAnswers? AnswersOf(SheetId sheet, FormulaRules rules) => sheet == _answersSheet && ReferenceEquals(_answers?.Of, rules) ? _answers : null;

    // Former colours are not shown for longer than a moment.
    private RuleAnswers? AnswersToShow(SheetId sheet, FormulaRules rules)
    {
        if (sheet != _shown.Sheet || AnswersOf(sheet, rules) is not { } answers)
        {
            return null;
        }

        if (answers.Rules.Count > 0 && _outdatedSince is { } since && _clock() - since >= PublishMs)
        {
            _answers = answers with { Rules = [] };
        }

        return _answers;
    }

    private bool HasRulesToAsk() =>
        _shown.Sheet != SheetId.None && Scene(_shown.Sheet) is { Sheet.IsComplete: true, Rules.Formulas: { Count: > 0 } rules }
        && (AnswersOf(_shown.Sheet, rules) is not { } answers || _isAskingAgain || _outdatedSince is not null || !ViewFacts.IsEnough(answers.Area, _shown.View));

    /// <summary>Asks about the view, and when that is known and published about the page around it.</summary>
    private void AnswerRules()
    {
        var (sheet, view, scene) = (_shown.Sheet, _shown.View, Scene(_shown.Sheet)!);
        var rules = scene.Rules.Formulas;
        var known = AnswersOf(sheet, rules);
        var hasView = known is not null && !_isAskingAgain && _outdatedSince is null && known.Area.Contains(view);
        try
        {
            var area = hasView ? ViewFacts.Around(view) : view;
            if (_asker is not { } asker || _askerSheet != sheet || !ReferenceEquals(asker.Rules, rules) || HasOtherValues(_askerFrom)
                || !(hasView ? ViewFacts.IsEnough(asker.Area, view) : asker.Area.Contains(view)))
            {
                var parts = ViewFacts.Parts(area, (scene.Sheet.FrozenFrom, scene.Sheet.FrozenTo));
                (_asker, _askerSheet) = (asker = new RuleAsker(rules, ReadyCalculator(), _workbook.Sheet(sheet), _culture, area, parts, AllWait), sheet);
                _askerFrom = _workbook.Sheets.Where(each => each.IsLoaded).ToDictionary(each => each.Id, each => each.Cells.Revision);
            }

            var before = asker.Asked;
            var isDone = Ask(asker, known);
            AskedRules += asker.Asked - before;
            if (!isDone)
            {
                return;
            }

            _answers = asker.Answers();
        }
        catch (Exception)
        {
            // It is not asked again before something has changed, and it is said that the rules are not applied.
            _faultsBefore++;
            _answers = RuleAnswers.NoneOf(rules, ViewFacts.AllCurrent.Area);
        }

        (_answersSheet, _answersFrom, _asker, _isAskingAgain, _outdatedSince) = (sheet, _askerFrom, null, false, null);
        PublishChanged([]);
    }

    private bool Ask(RuleAsker asker, RuleAnswers? known)
    {
        var end = known is { Rules.Count: > 0 } && _outdatedSince is { } since ? since + PublishMs : double.PositiveInfinity;
        while (!asker.Run(() => _token.IsCancellationRequested || (end < double.PositiveInfinity && _clock() >= end)))
        {
            if (_token.IsCancellationRequested)
            {
                return false;
            }

            // The moment is over: this takes the former colours away.
            end = double.PositiveInfinity;
            PublishChanged([]);
            Tell();
        }

        return true;
    }

    /// <summary>
    /// The next cell behind this one whose value is not the one it should be though nothing waits, on this sheet and then on the others that are shown, and from the first
    /// one on again. Null when there is none, and when the sheet is deleted by then.
    /// </summary>
    public Task<(SheetId Sheet, CellRef Cell)?> NextNotCurrentAsync(SheetId sheet, CellRef after)
    {
        CheckSheet(sheet);
        return Add(new Job<(SheetId Sheet, CellRef Cell)?>(
            SheetId.None,
            () => _workbook.TrySheet(sheet, out _)
                ? _calculator?.NextNotCurrent(sheet, after, id => _outline.Sheet(id) is { Kind: SheetKind.Cells, Visibility: SheetVisibility.Visible } && IsWhole(id))
                : null));
    }
}
