using System.Diagnostics;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

// The edits of the user, all through one editor, which is made by the first of them or when there is nothing left to read.
internal sealed partial class WorkbookSession
{
    private WorkbookEditor? _editor;

    // Whether an edit was made. From then on it is worth the memory to find the entry of an equal text for each new one; nobody waits for that.
    private bool _isEdited;

    // Under the gate: whether somebody has begun an edit.
    private bool _isEditExpected;

    // What the scenes and the outline were made of, by sheet: whatever has another one now has changed.
    private readonly Dictionary<SheetId, (long Sheet, long Cells)> _published = [];
    private IReadOnlyList<DefinedName>? _outlinedNames;
    private readonly Dictionary<SheetId, IReadOnlyList<SheetTable>> _outlinedTables = [];

    // The sheets that have a scene of before the last changes, because no other one could be made.
    private readonly HashSet<SheetId> _unshown = [];

    private volatile EditStatus _status = EditStatus.Empty;

    /// <summary>What an edit has left the workbook as, and how far it is calculated. It is published after the scenes: who sees a state here finds it in the scenes too.</summary>
    public EditStatus Status => _status;

    /// <summary>For tests: whether there is an editor. That is so from the first edit on, or once the formulas were read behind the first frame.</summary>
    internal bool HasEditor => Volatile.Read(ref _editor) is not null;

    /// <summary>For tests, and only while the worker is idle, held or in an edit, as the model belongs to it: whether every text is in the index that new ones are looked up in.</summary>
    internal bool HasIndexedTexts => _workbook.Strings.IsIndexed;

    /// <summary>
    /// Makes an edit. The worker gives <paramref name="edit"/> the one editor of the workbook, as soon as what it <paramref name="needs"/> was read and the edits before it
    /// are made; it must keep nothing of it. The task ends when the scene that shows the edit is there, with the values that could be calculated in a few milliseconds;
    /// the rest follows (<see cref="Changed"/>). It always ends: with <see cref="Dispose"/> it is cancelled, when the sheet cannot be read it throws that failure, and
    /// it throws what <paramref name="edit"/> throws. When an edit before it has deleted the sheet, it throws an <see cref="InvalidOperationException"/> and nothing is changed.
    /// </summary>
    public Task<EditReply> EditAsync(SheetId sheet, Func<WorkbookEditor, EditOutcome> edit, EditNeeds needs = EditNeeds.Sheet)
    {
        ArgumentNullException.ThrowIfNull(edit);
        CheckSheet(sheet);
        return _outline.TrySheet(sheet, out var entry) && entry.Kind != SheetKind.Cells
            ? Task.FromResult(new EditReply(new EditOutcome(EditRefusal.SheetNotLoaded, []), sheet, _status.State, NotSupported.None))
            : Add(new Job<EditReply>(sheet, () => Edit(sheet, edit)) { Needs = needs });
    }

    /// <summary>The same for an edit that is for no sheet until it is made: an undo or a redo. It waits only for the edits before it.</summary>
    public Task<EditReply> EditAsync(Func<WorkbookEditor, EditOutcome> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        return Add(new Job<EditReply>(SheetId.None, () => Edit(SheetId.None, edit)));
    }

    /// <summary>
    /// The same for a change of the sheets themselves: one is added, renamed, deleted or moved. It waits until every sheet was read, and a chart sheet can be changed too.
    /// <see cref="EditOutcome.Sheet"/> of the reply is the sheet to be shown then.
    /// </summary>
    /// <param name="shown">
    /// The sheet on screen, <see cref="SheetId.None"/> for none. It is the active one of the workbook for the edit, so that its neighbor takes its place when it is deleted, and an
    /// undo leads back to it. One that is gone by then is left out.
    /// </param>
    /// <param name="edit">The edit. Where the sheets are when it is made says <see cref="Outline"/>, which is that of the workbook then.</param>
    public Task<EditReply> EditSheetsAsync(SheetId shown, Func<WorkbookEditor, EditOutcome> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        return Add(new Job<EditReply>(SheetId.None, () => Edit(SheetId.None, editor => EditSheets(editor, shown, edit))) { Needs = EditNeeds.AllSheets });
    }

    /// <summary>
    /// The user has begun something that will be an edit. What an edited workbook needs and a viewer must not pay for, the index of the texts, is made from now on and not behind
    /// the first edit, whose own work would wait for it. Nothing waits for that, and again it costs nothing.
    /// </summary>
    public void ExpectEdit()
    {
        lock (_gate)
        {
            if (!_isEditExpected)
            {
                _isEditExpected = true;
                Wake();
            }
        }
    }

    private EditReply Edit(SheetId sheet, Func<WorkbookEditor, EditOutcome> edit)
    {
        var from = Stopwatch.GetTimestamp();
        if (_workbook.IsTruncated)
        {
            return new EditReply(new EditOutcome(EditRefusal.Truncated, []), sheet, 0, NotSupported.None);
        }

        if (sheet != SheetId.None && !_workbook.TrySheet(sheet, out _))
        {
            throw new InvalidOperationException("The sheet was deleted.");
        }

        var calculator = ReadyCalculator();
        var editor = _editor!;
        var outcome = edit(editor);
        if (!outcome.IsDone)
        {
            return new EditReply(outcome, sheet, editor.State, NotSupported.None);
        }

        var changed = outcome.Changed;
        sheet = changed.Count > 0 ? changed[0].Sheet : outcome.Sheet ?? sheet;
        _hasChanged = _isEdited = true;
        LeaveFormerSheets();
        AskForCalculation();
        OutdateAnswers();
        var end = _clock() + EditMs;
        CalculateUntil(end, all: !HasSheetsToRead);
        if (IsByHand)
        {
            // Excel calculates what was typed all the same.
            Enter(() => _token.IsCancellationRequested || _clock() >= end, changed);
        }

        PublishChanged([sheet, .. changed.Select(each => each.Sheet)]);
        var reason = changed is [{ Range: var range }] && range.First == range.Last ? calculator.ReasonOf(sheet, range.First) : NotSupported.None;
        (_restMs, _countedFrom) = (0, Stopwatch.GetTimestamp());
        return new EditReply(outcome, sheet, editor.State, reason) { WorkerMs = Stopwatch.GetElapsedTime(from, _countedFrom).TotalMilliseconds };
    }

    private EditOutcome EditSheets(WorkbookEditor editor, SheetId shown, Func<WorkbookEditor, EditOutcome> edit)
    {
        var (before, isDone) = (_workbook.ActiveSheet, false);
        if (_workbook.TrySheet(shown, out _))
        {
            _workbook.ActiveSheet = shown;
        }

        try
        {
            var outcome = edit(editor);
            isDone = outcome.IsDone;
            return isDone ? outcome with { Sheet = WorkbookOutline.SheetToShowOf(_workbook) } : outcome;
        }
        finally
        {
            if (!isDone && _workbook.ActiveSheet != before)
            {
                _workbook.ActiveSheet = before;
            }
        }
    }

    // What the worker knows of sheets that an edit has just taken out of the workbook: nothing may be asked of the model about them any more. Their scenes stay until the
    // outline without them is there.
    private void LeaveFormerSheets()
    {
        foreach (var id in _outline.Sheets.Select(entry => entry.Id).Where(id => !_workbook.TrySheet(id, out _)))
        {
            _rulesDue.Remove(id);
            _unshown.Remove(id);
            _published.Remove(id);
            _outlinedTables.Remove(id);
            _shown = _shown.Sheet == id ? Shown.Nothing : _shown;
            _answers = _answersSheet == id ? null : _answers;
            _asker = _askerSheet == id ? null : _asker;
            _looked = _looked.View.Sheet == id ? (Shown.Nothing, null) : _looked;
        }
    }

    /// <summary>Publishes the sheets that are others than their scenes, what is known of the cells in view, the outline and the status.</summary>
    /// <param name="edited">The sheets whose scenes have to be of the state of now in any case.</param>
    private void PublishChanged(IReadOnlyCollection<SheetId> edited)
    {
        foreach (var sheet in _workbook.Sheets)
        {
            // One that is not read to its end is not changed, and is published by its read. One that is new, or back again, has nothing to be read.
            var scene = SceneOf(sheet.Id);
            var isNew = sheet is { Kind: SheetKind.Cells, IsLoaded: true } && !_outline.TrySheet(sheet.Id, out _);
            if (!isNew && scene is not { Sheet.IsComplete: true })
            {
                continue;
            }

            try
            {
                if (scene is null || _published.GetValueOrDefault(sheet.Id) != RevisionsOf(sheet) || edited.Contains(sheet.Id))
                {
                    PublishScene(sheet, int.MaxValue, preparesRules: false);
                }
                else if (FactsOf(sheet.Id, scene.Sheet, scene.Rules) is var facts && !facts.IsSame(scene.Facts))
                {
                    _scenes[sheet.Id] = scene with { Facts = facts };
                    _isNews = true;
                }
            }
            catch (Exception)
            {
                // The change counts all the same and can be saved. It is tried again when the sheet is another one, and until then it is said that something is not shown.
                _faultsBefore++;
                _rulesDue.Remove(sheet.Id);
                if (isNew)
                {
                    // There is nothing of it to be shown until then, so it is tried again as a step of the read.
                    _sheetsToRead++;
                    continue;
                }

                _published[sheet.Id] = RevisionsOf(sheet);
                _unshown.Add(sheet.Id);
            }
        }

        _lastPublished = _clock();
        FollowOutline();
        SetStatus();
    }

    // Sheets, names and tables change with few edits, so they are listed again only then.
    private void FollowOutline()
    {
        var hasChanged = !_outline.HasSheetsOf(_workbook);
        hasChanged |= _outlinedNames is { } names && !ReferenceEquals(names, _workbook.Names.Snapshot());
        _outlinedNames = _workbook.Names.Snapshot();
        foreach (var sheet in _workbook.Sheets)
        {
            var tables = sheet.Tables.Snapshot();
            hasChanged |= _outlinedTables.GetValueOrDefault(sheet.Id) is { } before && !ReferenceEquals(before, tables);
            _outlinedTables[sheet.Id] = tables;
        }

        if (hasChanged)
        {
            List<SheetId> former = [.. _outline.Sheets.Select(sheet => sheet.Id).Where(id => !_workbook.TrySheet(id, out _))];
            former.ForEach(id => _former[id] = true);
            _sheetsToRead -= former.Count(id => _outline.Sheet(id).Kind == SheetKind.Cells && !IsWhole(id));
            _outline = _outline.After(_workbook, _sheetsToRead == 0);
            former.ForEach(Forget);
            _isNews = true;
        }
    }

    // Nobody finds the sheet in the outline any more. Its cells are kept by the history alone.
    private void Forget(SheetId sheet)
    {
        _scenes.TryRemove(sheet, out _);
        lock (_gate)
        {
            if (_failures.TryRemove(sheet, out _))
            {
                _failure = _failures.Values.FirstOrDefault();
            }
        }
    }

    private void SetStatus()
    {
        var status = new EditStatus(_editor?.State ?? 0, _editor?.CanUndo ?? false, _editor?.CanRedo ?? false, _sheetsToRead == 0, CalculationStatus())
        {
            HasUnshown = _unshown.Count > 0,
            SavedState = _savedState,
        };
        _faults = _faultsBefore + (_editor?.Failures ?? 0) + (_calculator?.Failures ?? 0);
        if (status != _status)
        {
            _status = status;
            _isNews = true;
        }
    }

    private static (long Sheet, long Cells) RevisionsOf(Worksheet sheet) => (sheet.Revision, sheet.Cells.Revision);

    /// <summary>The calculator, which knows of every sheet that was read; with it there is an editor.</summary>
    private Calculator ReadyCalculator()
    {
        if (_calculator is null)
        {
            _calculator = new Calculator(_workbook, new CalcOptions(_culture, _seams.Now ?? (() => DateTime.Now)));
            _editor = new WorkbookEditor(_workbook, _calculator, new EditOptions());
        }
        else if (_isSheetNew)
        {
            _calculator.Reset();
        }

        foreach (var sheet in _failures.Keys)
        {
            _calculator.CannotLoad(sheet);
        }

        _isSheetNew = false;
        return _calculator;
    }

    private void DropEditor()
    {
        _faultsBefore += (_editor?.Failures ?? 0) + (_calculator?.Failures ?? 0);
        (_editor, _calculator, _isSheetNew) = (null, null, false);
    }
}
