using Raffica.Sheets.Editing.History;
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

    /// <summary>
    /// What the history may hold, from the next edit on. An edit that was refused with <see cref="EditRefusal.DoesNotFitHistory"/> is asked for again with
    /// <see cref="EditOptions.AllowUnrecorded"/> once the user has agreed.
    /// </summary>
    public EditOptions Options { get; set; } = options;

    public bool CanUndo => _history.Undo is not null;

    public bool CanRedo => _history.Redo is not null;

    /// <summary>
    /// How often the calculator failed while it was told of a change. It calculates everything anew then, so no value is wrong, but each is a fault: tests and tools fail
    /// when there is one.
    /// </summary>
    public int Failures { get; private set; }

    /// <summary>Tells the calculator of a changed range. A test puts a failing one here.</summary>
    internal Action<int, CellRange> Tell { get; set; } = calculator.CellsChanged;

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
            _history.Undone(redo, Options);
            return EditRefusal.None;
        });

    /// <summary>Makes the edit that was undone last again.</summary>
    public EditOutcome Redo() => _history.Redo is not { } step
        ? EditOutcome.Refused(EditRefusal.Nothing)
        : Restore(step, undo =>
        {
            if (EditHistory.Fits(undo, Options))
            {
                _history.Redone(undo, Options);
                return EditRefusal.None;
            }

            return GoOnUnrecorded();
        });

    /// <summary>Makes an edit as one step.</summary>
    /// <param name="changed">The ranges the user edits: what the calculator is told and the outcome says.</param>
    /// <param name="sheets">Every sheet that <paramref name="work"/> changes, once.</param>
    /// <param name="work">Changes the sheets. What it cannot do has to be refused before.</param>
    private EditOutcome Edit(IReadOnlyList<(int Sheet, CellRange Range)> changed, IReadOnlyList<int> sheets, Action work) =>
        Change(
            changed,
            sheets,
            () =>
            {
                var lists = sheets.Select(sheet => (Sheet: workbook.Sheets[sheet], Filled: UnknownXml.FilledLists(workbook.Sheets[sheet]))).ToList();
                work();
                lists.ForEach(each => UnknownXml.RemoveEmptied(each.Sheet, each.Filled));
                return [];
            },
            step =>
            {
                if (step.IsEmpty)
                {
                    return EditRefusal.Nothing;
                }

                if (EditHistory.Fits(step, Options))
                {
                    _history.Record(step, Options);
                    return EditRefusal.None;
                }

                return GoOnUnrecorded();
            });

    private EditOutcome Restore(EditStep step, Func<EditStep, EditRefusal> accept) =>
        Change(
            step.Changed,
            step.States.Select(state => state.Sheet),
            () => [.. step.States.SelectMany(state => workbook.Sheets[state.Sheet].Restore(state).Select(range => (state.Sheet, range)))],
            accept);

    // The steps before would be undone from another workbook than the one they left.
    private EditRefusal GoOnUnrecorded()
    {
        if (!Options.AllowUnrecorded)
        {
            return EditRefusal.DoesNotFitHistory;
        }

        _history.Clear();
        return EditRefusal.None;
    }

    /// <summary>
    /// Changes sheets, asks whether the change is accepted, and tells the calculator. What is not accepted, or ends in an exception, is taken back as if it had not been.
    /// </summary>
    /// <param name="changed">The ranges of the edit.</param>
    /// <param name="sheets">The sheets.</param>
    /// <param name="work">Makes the change. Gives the ranges outside of <paramref name="changed"/> that the calculator has to know of.</param>
    /// <param name="accept">Gets what was replaced and puts it into the history.</param>
    private EditOutcome Change(
        IReadOnlyList<(int Sheet, CellRange Range)> changed, IEnumerable<int> sheets, Func<IReadOnlyList<(int Sheet, CellRange Range)>> work, Func<EditStep, EditRefusal> accept)
    {
        var states = new List<SheetState>();
        var refusal = EditRefusal.Nothing;
        IReadOnlyList<(int Sheet, CellRange Range)> others;
        try
        {
            foreach (var sheet in sheets)
            {
                states.Add(workbook.Sheets[sheet].Capture());
            }

            others = work();
            states.ForEach(state => state.Shrink());
            refusal = accept(new EditStep(changed, states));
        }
        catch
        {
            TakeBack(states);
            throw;
        }

        if (refusal != EditRefusal.None)
        {
            TakeBack(states);
            return EditOutcome.Refused(refusal);
        }

        states.ForEach(state => state.Keep());
        if (states.Any(state => state.IsReadByFormulas))
        {
            TellCalculator([.. changed, .. others]);
        }

        return new EditOutcome(EditRefusal.None, changed);
    }

    // The edit is made and recorded by now, so a calculator that knows only a part of it would show wrong values: one that fails begins anew.
    private void TellCalculator(List<(int Sheet, CellRange Range)> ranges)
    {
        try
        {
            ranges.ForEach(each => Tell(each.Sheet, each.Range));
        }
        catch (Exception)
        {
            Failures++;
            calculator.Reset();

            // It only notes them now. Formulas that it cannot calculate have to know what has changed.
            ranges.ForEach(each => calculator.CellsChanged(each.Sheet, each.Range));
            calculator.MarkAll();
        }
    }

    // The last one first: each has what the workbook said when it began.
    private static void TakeBack(List<SheetState> states)
    {
        for (var i = states.Count - 1; i >= 0; i--)
        {
            states[i].Revert();
        }
    }
}
