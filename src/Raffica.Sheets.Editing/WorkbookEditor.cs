using Raffica.Sheets.Editing.History;
using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Engine.Calculation;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>
/// Edits a workbook for a user, with undo and redo. An edit is made as a whole or, with a reason, not at all. The editor tells the calculator what has changed; the caller
/// calls <see cref="Calculator.Run"/>. Everything that a user changes goes through one editor: the history does not hold what is changed beside it. The thread that uses
/// the workbook uses this.
/// </summary>
/// <param name="workbook">The workbook.</param>
/// <param name="calculator">The calculator of the workbook.</param>
/// <param name="options">The first <see cref="Options"/>.</param>
public sealed partial class WorkbookEditor(Workbook workbook, Calculator calculator, EditOptions options)
{
    private readonly EditHistory _history = new();
    private long _lastState;

    /// <summary>
    /// What the history may hold, from the next edit on. An edit that was refused with <see cref="EditRefusal.DoesNotFitHistory"/> is asked for again with
    /// <see cref="EditOptions.AllowUnrecorded"/> once the user has agreed.
    /// </summary>
    public EditOptions Options { get; set; } = options;

    public bool CanUndo => _history.Undo is not null;

    public bool CanRedo => _history.Redo is not null;

    /// <summary>
    /// A number for the workbook as the edits have left it: another one after each edit, one that is not recorded included, and the former one again after its undo. Two
    /// states with the same number are the same to the user, so one that was saved, or written as a copy, is known by it. Results that are calculated do not count.
    /// </summary>
    public long State { get; private set; }

    /// <summary>
    /// How often the calculator failed while it was told of a change, or formulas could not be let go of. The calculator calculates everything anew then, and the formulas
    /// stay, so no value is wrong, but each is a fault: tests and tools fail when there is one.
    /// </summary>
    public int Failures { get; private set; }

    /// <summary>Tells the calculator of a changed range. A test puts a failing one here.</summary>
    internal Action<SheetId, CellRange> Tell { get; set; } = calculator.CellsChanged;

    /// <summary>The number of steps that can be undone or redone.</summary>
    internal int HistorySteps => _history.Steps;

    /// <summary>About the memory of the history.</summary>
    internal long HistoryBytes => _history.Bytes;

    /// <summary>
    /// Takes the last edit back. It is always made when there is one; when the history has no room for doing it again, that cannot be done.
    /// <see cref="EditOutcome.Changed"/> are the ranges of the edit.
    /// </summary>
    public EditOutcome Undo() => _history.Undo is not { } step
        ? EditOutcome.Refused(EditRefusal.Nothing)
        : Restore(step, redo =>
        {
            (redo.State, State) = (State, step.State);
            _history.Undone(redo, Options);
            return EditRefusal.None;
        });

    /// <summary>Makes the edit that was undone last again.</summary>
    public EditOutcome Redo() => _history.Redo is not { } step
        ? EditOutcome.Refused(EditRefusal.Nothing)
        : Restore(step, undo =>
        {
            var refusal = EditRefusal.None;
            if (EditHistory.Fits(undo, Options))
            {
                undo.State = State;
                _history.Redone(undo, Options);
            }
            else
            {
                refusal = GoOnUnrecorded(undo);
            }

            State = refusal == EditRefusal.None ? step.State : State;
            return refusal;
        });

    /// <summary>Makes an edit as one step.</summary>
    /// <param name="changed">The ranges the user edits: what the calculator is told and the outcome says.</param>
    /// <param name="sheets">Every sheet that <paramref name="work"/> changes, once.</param>
    /// <param name="work">Changes the sheets, and the names when cells move. What it cannot do has to be refused before.</param>
    /// <param name="moved">Where cells go, null when they stay.</param>
    /// <param name="told">The other ranges that the calculator has to know of when <paramref name="work"/> changes names or formulas and no cell moves.</param>
    /// <param name="edited">What is done to the sheets themselves, null for an edit of cells. Its ranges are among those the calculator is told.</param>
    private EditOutcome Edit(
        IReadOnlyList<(SheetId Sheet, CellRange Range)> changed,
        IReadOnlyList<SheetId> sheets,
        Action work,
        MovedCells? moved = null,
        IReadOnlyList<(SheetId Sheet, CellRange Range)>? told = null,
        SheetEdit? edited = null)
    {
        var areTotalsRefused = false;
        return Change(
            changed,
            sheets,
            moved,
            moved is not null || told is not null || edited is not null,
            edited,
            () =>
            {
                var lists = sheets.Select(sheet => (Sheet: workbook.Sheet(sheet), Filled: UnknownXml.FilledLists(workbook.Sheet(sheet)))).ToList();
                int Totals(Func<Worksheet, List<CellRange>, bool, int> ask) =>
                    sheets.Sum(sheet => ask(workbook.Sheet(sheet), [.. changed.Where(each => each.Sheet == sheet).Select(each => each.Range)], moved is not null));
                var misfits = Totals(TotalsRow.Misfits);
                work();
                lists.ForEach(each => UnknownXml.RemoveEmptied(each.Sheet, each.Filled));

                // A file from elsewhere can have some already.
                areTotalsRefused = Totals(TotalsRow.Follow) > misfits || Totals(TotalsRow.Unreadable) > 0;
                return moved?.Told ?? edited?.Told ?? told ?? [];
            },
            step =>
            {
                if (areTotalsRefused)
                {
                    return EditRefusal.TableTotals;
                }

                if (step.IsEmpty)
                {
                    return EditRefusal.Nothing;
                }

                var refusal = EditRefusal.None;
                if (EditHistory.Fits(step, Options))
                {
                    step.State = State;
                    _history.Record(step, Options);
                    if (edited is not null)
                    {
                        _history.DropRemoved(MostRemoved);
                    }
                }
                else
                {
                    refusal = GoOnUnrecorded(step);
                }

                State = refusal == EditRefusal.None ? ++_lastState : State;
                return refusal;
            });
    }

    private EditOutcome Restore(EditStep step, Func<EditStep, EditRefusal> accept)
    {
        var outcome = Change(
            step.Changed,
            step.States.Select(state => state.Sheet),
            step.Moved?.Inverse,
            step.Moved is not null || step.Names is not null,
            step.Sheets?.Inverse,
            () =>
            {
                // A sheet that comes back has to be there first.
                step.Names?.Restore();
                var told = step.Changed.Concat(step.Moved is { } moved ? RangesOf(moved.Back.Shift) : []).Concat(step.Sheets?.Told ?? []).ToLookup(each => each.Sheet, each => each.Range);
                List<(SheetId, CellRange)> freed = [.. step.States.SelectMany(state => workbook.Sheet(state.Sheet).Restore(state, [.. told[state.Sheet]]).Select(range => (state.Sheet, range)))];
                return [.. freed.Union(step.Moved?.Told ?? step.Sheets?.Told ?? [])];
            },
            accept);
        return step.Sheets is { } edited && outcome.Refusal == EditRefusal.None ? outcome with { Sheet = ShownAfter(edited.Sheet), EditedSheet = edited.Sheet } : outcome;
    }

    // The steps before would be undone from another workbook than the one they left.
    private EditRefusal GoOnUnrecorded(EditStep unrecorded)
    {
        if (!Options.AllowUnrecorded)
        {
            return EditRefusal.DoesNotFitHistory;
        }

        _history.ClearWith(unrecorded);
        return EditRefusal.None;
    }

    /// <summary>
    /// Changes sheets, asks whether the change is accepted, and tells the calculator. What is not accepted, or ends in an exception, is taken back as if it had not been.
    /// </summary>
    /// <param name="changed">The ranges of the edit.</param>
    /// <param name="sheets">The sheets.</param>
    /// <param name="moved">Where cells go, null when they stay.</param>
    /// <param name="withNames">Whether the change can have to do with names.</param>
    /// <param name="edited">What is done to the sheets themselves, null for an edit of cells.</param>
    /// <param name="work">Makes the change. Gives the ranges outside of <paramref name="changed"/> that the calculator has to know of.</param>
    /// <param name="accept">Gets what was replaced and puts it into the history.</param>
    private EditOutcome Change(
        IReadOnlyList<(SheetId Sheet, CellRange Range)> changed,
        IEnumerable<SheetId> sheets,
        MovedCells? moved,
        bool withNames,
        SheetEdit? edited,
        Func<IReadOnlyList<(SheetId Sheet, CellRange Range)>> work,
        Func<EditStep, EditRefusal> accept)
    {
        var states = new List<SheetState>();
        var refusal = EditRefusal.Nothing;
        IReadOnlyList<(SheetId Sheet, CellRange Range)> others;
        var names = withNames ? workbook.Capture() : null;
        try
        {
            foreach (var sheet in sheets)
            {
                states.Add(workbook.Sheet(sheet).Capture());
            }

            others = work();
            states.ForEach(state => state.Shrink());
            names?.Shrink();
            refusal = accept(new EditStep(changed, states, names, moved, edited));
        }
        catch (NoFormulaIdException)
        {
            // Nothing is accepted before the work is done, so there is only the work to take back.
            TakeBack(states, names);
            return EditOutcome.Refused(EditRefusal.TooLarge);
        }
        catch
        {
            TakeBack(states, names);
            throw;
        }

        if (refusal != EditRefusal.None)
        {
            TakeBack(states, names);
            return EditOutcome.Refused(refusal);
        }

        states.ForEach(state => state.Keep());

        // One that takes back a change that no save has seen leaves nothing to follow.
        if ((moved?.Done ?? edited?.Done) is { } done && !workbook.RemoveChange((moved?.Back ?? edited?.Back)!))
        {
            workbook.AddChange(done);
        }

        var hasOtherNames = moved is null && names is { IsEmpty: false };
        if (moved is not null || hasOtherNames || states.Any(state => state.IsReadByFormulas))
        {
            TellCalculator([.. changed, .. others], moved?.Done.Shift, hasOtherNames, names is { HasSheets: true });
        }

        ReleaseFormulas();
        return new EditOutcome(EditRefusal.None, changed);
    }

    // The edit is made and recorded by now, so a calculator that knows only a part of it would show wrong values: one that fails begins anew.
    private void TellCalculator(List<(SheetId Sheet, CellRange Range)> ranges, Shift? moved, bool hasOtherNames, bool hasOtherSheets)
    {
        try
        {
            if (hasOtherSheets)
            {
                calculator.SheetsChanged();
            }
            else if (hasOtherNames)
            {
                calculator.Reset();
            }

            if (moved is { } shift)
            {
                calculator.Moved(shift);
            }

            ranges.ForEach(each => Tell(each.Sheet, each.Range));
        }
        catch (Exception)
        {
            Failures++;
            calculator.Reset();

            // It only notes them now. Formulas that it cannot calculate have to know what has changed.
            if (moved is { } shift)
            {
                foreach (var (sheet, range) in RangesOf(shift))
                {
                    calculator.CellsChanged(sheet, range);
                }
            }

            ranges.ForEach(each => calculator.CellsChanged(each.Sheet, each.Range));
            calculator.MarkAll();
        }
    }

    /// <summary>The ranges in which a cell can be another one after a shift.</summary>
    private static IReadOnlyList<(SheetId Sheet, CellRange Range)> RangesOf(Shift shift)
    {
        if (shift.Kind != ShiftKind.Move)
        {
            return [(shift.Sheet, new ShiftPlaces(shift).Region)];
        }

        var places = new MovePlaces(shift);
        return [(places.FromSheet, places.Source), (places.ToSheet, places.Target)];
    }

    // The last one first: each has what the workbook said when it began.
    private static void TakeBack(List<SheetState> states, WorkbookState? names)
    {
        for (var i = states.Count - 1; i >= 0; i--)
        {
            states[i].Revert();
        }

        names?.Revert();
    }
}
