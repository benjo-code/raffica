using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Editing;

/// <summary>A change of cells that nobody types, or of the sheets themselves: of a command or a drag.</summary>
/// <param name="Sheet">The sheet of the cells, <see cref="SheetId.None"/> for a change of the sheets (<see cref="SheetCommands"/>).</param>
/// <param name="Edit">Run by the worker. It keeps nothing of the editor.</param>
internal sealed record CellCommand(SheetId Sheet, Func<WorkbookEditor, EditOutcome> Edit)
{
    public EditNeeds Needs { get; init; }

    /// <summary>What is empty afterwards. It shows so at once.</summary>
    public IReadOnlyList<CellRange> Cleared { get; init; } = [];

    /// <summary>What is selected afterwards when the user is still there, null to leave the selection.</summary>
    public CellRange? Selects { get; init; }

    /// <summary>Whether the last range that the edit changed is selected afterwards, as <see cref="Selects"/> is.</summary>
    public bool SelectsChanged { get; init; }

    /// <summary>What the edit waits for, and whatever comes behind it too. It gives the reason why nothing is to be made after all, or null, and never throws.</summary>
    public Task<string?>? Ready { get; init; }

    /// <summary>What is said about the outcome in place of the refusal, or besides an edit that was made; null for nothing. Not asked when the edit was not even tried.</summary>
    public Func<EditOutcome, string?>? Tells { get; init; }

    /// <summary>Whether cells or sheets get another place or name, or go.</summary>
    public bool Shifts { get; init; }

    /// <summary>Whether nothing is said when there was nothing to change.</summary>
    public bool IsSilent { get; init; }
}

/// <summary>Where the user is in a tab, and how much he has done there.</summary>
/// <param name="Acts">What he did in the cells.</param>
/// <param name="Opened">How many entries and commands he began.</param>
internal readonly record struct UserPlace(SheetId Sheet, GridSelection Selection, int Acts, int Opened);

// The commands and drags. They stand in one line with the entries, so all of them are made and undone in the order in which the user did them.
internal sealed partial class EntryController
{
    // As long as an edit may take before it is said that it does.
    private static readonly TimeSpan s_patience = TimeSpan.FromMilliseconds(500);

    // The edits on their way that move cells, and whether there ever was one: an undo or redo can move them too then.
    private int _shifts;
    private bool _hasShifted;

    // The edits on their way that take longer than that, and whether it was said while cells are moved: it holds until they are shown at their places.
    private int _slow;
    private bool _isShiftSlow;

    // Where the user was when he asked for each change of the sheets that is on its way.
    private readonly List<Moment> _moments = [];

    // Ends when everything before was given to the worker, which then does it in this order. It never fails.
    private Task _line = Task.CompletedTask;

    /// <summary>
    /// Asks the user whether to make a change that is too large to be undone. Null when there is nobody to ask; it is refused then.
    /// </summary>
    public Func<Task<bool>>? AskUnrecorded { get; set; }

    /// <summary>Whether an edit takes long enough to say so.</summary>
    public bool IsWorking => _slow > 0;

    /// <summary>Whether an edit is on its way that moves cells, so that nobody knows yet what a cell will hold.</summary>
    public bool IsShifting => _shifts > 0 || (_hasShifted && _undos + _redos > 0);

    /// <summary>
    /// Whether that takes so long that it was said. The user sees by then that the cells are still at their old places and would aim at them, so nothing is taken that changes cells. Before
    /// that he counts on what he asked for: what comes right behind an insert is meant for the cells as they will be.
    /// </summary>
    public bool IsSlowlyShifting => IsShifting && (_isShiftSlow || IsWorking);

    /// <summary>Which cell has an entry that was refused and waits, and why. Null when there is none.</summary>
    public string? WaitingReason => _waiting.Count > 0 ? WaitingText(_waiting[^1]) : null;

    /// <summary>Where the user is in a tab. Another place later tells that he did something since.</summary>
    public static UserPlace PlaceIn(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return new UserPlace(tab.ActiveSheet, tab.View.Cells.Position.Selection, tab.View.Cells.Acts, tab.EntriesIfMade?._opened ?? 0);
    }

    /// <summary>The sheet on screen was deleted, and another one was shown and named in its place: that is no way of the user, who is still where he was.</summary>
    /// <param name="from">Where he was before.</param>
    public void Lead(UserPlace from)
    {
        foreach (var moment in _place is null ? _moments : _moments.Append(_place))
        {
            if (moment.Place == from)
            {
                (moment.Place, moment.IsNamed) = (Now(), true);
            }
        }
    }

    /// <summary>Has the worker make a change behind everything that was entered before. Nothing happens while an entry is open.</summary>
    public void Make(CellCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (_edit is null && !IsSlowlyShifting)
        {
            _ = BeginToMake(command);
        }
    }

    /// <summary>
    /// The same for a change of the sheets. An entry that is open is ended first and goes before it. Whoever asked is still where he was when it is done: then the sheet that
    /// it leads to is shown.
    /// </summary>
    /// <returns>
    /// What became of it, a refusal too, which was said by then. Null when it was not made: the formula that is open cannot be read and stays open, an entry before it was refused
    /// and is open again, an edit takes long, or the workbook is closed or has a fault.
    /// </returns>
    public async Task<EditOutcome?> ChangeSheetsAsync(CellCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return (_edit is not null && !(Close(EntryEnd.Stay) && _edit is null)) || IsSlowlyShifting ? null : await BeginToMake(command);
    }

    private Task<EditOutcome?> BeginToMake(CellCommand command)
    {
        var cells = _tab.View.Cells;
        _opened++;
        _untold = null;
        cells.EndDrag();
        cells.HideNote();
        SayStanding();

        // An entry that is refused comes back at its cell, which would be another one behind this.
        List<PendingEntry> typed = command.Shifts ? [.. Pending.Entries.Where(static each => !each.IsCommand)] : [];
        cells.ShowPending(Pending, _tab.ActiveSheet);
        var pending = Pending.Add(command.Sheet, command.Cleared, string.Empty, isCommand: true);
        if (command.Shifts)
        {
            _isShiftSlow &= IsShifting;
            _shifts++;
            _hasShifted = true;
        }

        var making = MakeAsync(command, pending, typed);
        Run(making);
        Changed?.Invoke();
        return making;
    }

    /// <summary>
    /// Has the worker copy cells as they are behind everything that was entered before. Null when that failed, or was given up with <paramref name="token"/>: at once then.
    /// </summary>
    public async Task<ClipContent?> CopyAsync(SheetId sheet, CellRange range, CancellationToken token)
    {
        using var watch = new Watch(this);
        try
        {
            var session = _tab.Session;
            return await InLineAsync(() => session.CopyOutAsync(sheet, range, token)).WaitAsync(token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The workbook is closed, the sheet is damaged, or there is a fault.
            return null;
        }
    }

    // Behind an edit that waits for the clipboard everything else waits too: it would come before it otherwise.
    private Task<T> InLineAsync<T>(Func<Task<T>> send, Task? ready = null)
    {
        return ready is null && _line.IsCompleted ? send() : SendBehindAsync();

        async Task<T> SendBehindAsync()
        {
            var (before, isSent) = (_line, new TaskCompletionSource());
            _line = isSent.Task;
            Task<T> sent;
            try
            {
                await before;
                await (ready ?? Task.CompletedTask);
                sent = send();
            }
            finally
            {
                isSent.SetResult();
            }

            return await sent;
        }
    }

    private async Task<EditOutcome?> MakeAsync(CellCommand command, PendingEntry pending, List<PendingEntry> typed)
    {
        var moment = new Moment(Now());
        if (command.Sheet == SheetId.None)
        {
            _moments.Add(moment);
        }

        Made? made;
        try
        {
            made = await MakeAsync(
                pending,
                editor =>
                {
                    pending.IsSkipped = typed.Exists(static each => !each.IsMade);
                    return pending.IsSkipped ? new EditOutcome(EditRefusal.Nothing, []) : command.Edit(editor);
                },
                command.Needs,
                command.Ready);
        }
        finally
        {
            _shifts -= command.Shifts ? 1 : 0;
            _moments.Remove(moment);
        }

        if (made is null)
        {
            return null;
        }

        if (made.IsDone)
        {
            // What was typed there and refused is gone with everything else in the cells.
            _waiting.RemoveAll(each => each.Sheet == command.Sheet && command.Cleared.Any(range => range.Contains(each.Cell)));
        }

        var note = made.Reply is { } reply && !made.IsGivenUp && !pending.IsSkipped ? command.Tells?.Invoke(reply.Outcome) : null;
        if (made.Reply is { Outcome: { IsDone: true } outcome })
        {
            // Whoever went on since then keeps his place, and has heard of that.
            if (Now() == moment.Place && _edit is null)
            {
                Show(command, outcome, moment);
            }
        }
        else if (!made.IsGivenUp && !pending.IsSkipped && !(made.IsDone && command.IsSilent))
        {
            note ??= made.Reason;
        }

        if (note is not null)
        {
            // Behind the selection, which takes back what was said before.
            Say(note);
        }

        Changed?.Invoke();
        return pending.IsSkipped ? null : made.Reply?.Outcome;
    }

    private void Show(CellCommand command, EditOutcome outcome, Moment moment)
    {
        if (command.Sheet == SheetId.None)
        {
            Visit(outcome, moment);
            return;
        }

        var cells = _tab.View.Cells;
        if (cells.Scene is null)
        {
            return;
        }

        if ((command.SelectsChanged && outcome.Changed is [.., var last] && last.Sheet == command.Sheet ? last.Range : command.Selects) is { } range)
        {
            cells.SelectRange(range);
            return;
        }

        if (Pending.IsEmpty)
        {
            _untold = (command.Sheet, cells.Position.Selection.Input, null, cells.Position.Selection);
            FollowScene();
        }
    }

    // The sheet that a change of the sheets leads to, or that of its undo. One that is on screen already is named only when it is what was changed, and was not named yet.
    private void Visit(EditOutcome outcome, Moment moment)
    {
        if (outcome.Sheet is not { } sheet || sheet == SheetId.None || (sheet == _tab.ActiveSheet && (moment.IsNamed || sheet != outcome.EditedSheet)))
        {
            return;
        }

        _tab.VisitSheet(sheet);
        if (_said == SheetsStrings.NoteTextNotKept)
        {
            // The way there took it back, before anybody could read it.
            Say(_said);
        }
    }

    /// <summary>
    /// Has the worker make an edit, and shows the scene with it. One that is too large to be undone is made without that when the user wants it: the whole history goes with it, so he is asked
    /// only as long as nothing is behind it, which would lose its undo too.
    /// </summary>
    /// <returns>What became of it. Null when the workbook is closed or another one: nobody is to be told then.</returns>
    private async Task<Made?> MakeAsync(PendingEntry pending, Func<WorkbookEditor, EditOutcome> edit, EditNeeds needs, Task<string?>? ready = null)
    {
        var session = _tab.Session;
        var made = await SendAsync(session, pending, edit, needs, ready);
        if (made?.Reply is { Outcome.Refusal: EditRefusal.DoesNotFitHistory } && AskUnrecorded is { } ask && IsLast(pending))
        {
            var isWanted = await ask();
            if (!ReferenceEquals(session, _tab.Session))
            {
                return null;
            }

            if (!isWanted)
            {
                made = made with { IsGivenUp = true };
            }
            else if (IsLast(pending))
            {
                made = await SendAsync(session, pending, editor => WithoutHistory(editor, edit), needs);
            }
        }

        if (made is null || !ReferenceEquals(session, _tab.Session))
        {
            return null;
        }

        // The scene with the edit first, or the old value would show in between.
        _tab.Refresh();
        Pending.Remove(pending);
        LastWorkerMs = made.Reply?.WorkerMs ?? 0;
        return made;
    }

    private bool IsLast(PendingEntry pending) =>
        _edit is null && _undos + _redos == 0 && Pending.Entries is [.., var last] && ReferenceEquals(last, pending);

    private static EditOutcome WithoutHistory(WorkbookEditor editor, Func<WorkbookEditor, EditOutcome> edit)
    {
        var options = editor.Options;
        editor.Options = options with { AllowUnrecorded = true };
        try
        {
            return edit(editor);
        }
        finally
        {
            editor.Options = options;
        }
    }

    private async Task<Made?> SendAsync(WorkbookSession session, PendingEntry pending, Func<WorkbookEditor, EditOutcome> edit, EditNeeds needs, Task<string?>? ready = null)
    {
        using var watch = new Watch(this);
        var shown = _tab.ActiveSheet;
        try
        {
            // The worker can be done already. What became of it still comes behind what the user does now: inside of it a refused entry would open again and keep him in its cell.
            var reply = await InLineAsync<EditReply?>(async () => ready is not null && await ready is not null ? null : await Send(), ready)
                .ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.ForceYielding);
            return reply is null ? new Made(null, (await ready!)!) : new Made(reply, RefusalText.Of(reply.Outcome));
        }
        catch (OperationCanceledException)
        {
            // The workbook is closed.
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A sheet is damaged, or the edit has a fault.
            var isDamaged = (pending.Sheet != SheetId.None && session.FailureOf(pending.Sheet) is not null) || (needs == EditNeeds.AllSheets && session.Failure is not null);
            return new Made(null, isDamaged ? SheetsStrings.RefusedNotRead : SheetsStrings.RefusedOther);
        }

        Task<EditReply> Send() => pending.Sheet == SheetId.None ? session.EditSheetsAsync(shown, Make) : session.EditAsync(pending.Sheet, Make, needs);

        EditOutcome Make(WorkbookEditor editor)
        {
            var outcome = edit(editor);
            pending.IsMade = !pending.IsSkipped && outcome.Refusal is EditRefusal.None or EditRefusal.Nothing;
            return outcome;
        }
    }

    /// <param name="Reply">Null when it was not even refused: the sheet could not be read, or the edit has a fault.</param>
    /// <param name="Reason">What is said when it was not made.</param>
    /// <param name="IsGivenUp">Whether the user was asked and did not want it.</param>
    private sealed record Made(EditReply? Reply, string Reason, bool IsGivenUp = false)
    {
        /// <summary>Whether the workbook is as it was wanted, also when it was so before.</summary>
        public bool IsDone => Reply is { Outcome.Refusal: EditRefusal.None or EditRefusal.Nothing };
    }

    /// <summary>Where the user was when he asked for something.</summary>
    private sealed class Moment(UserPlace place)
    {
        public UserPlace Place { get; set; } = place;

        /// <summary>Whether another sheet took the place of his since then, and was named.</summary>
        public bool IsNamed { get; set; }
    }

    /// <summary>Counts an edit as slow when it is not done in time.</summary>
    private sealed class Watch : IDisposable
    {
        private readonly EntryController _entries;
        private readonly IDisposable _timer;
        private bool _isSlow;
        private bool _isOver;

        public Watch(EntryController entries)
        {
            _entries = entries;
            _timer = entries._tab.RunLater(Tell, s_patience);
        }

        public void Dispose()
        {
            _isOver = true;
            _timer.Dispose();
            if (_isSlow)
            {
                _isSlow = false;
                _entries._slow--;
                _entries.Changed?.Invoke();
            }
        }

        private void Tell()
        {
            if (!_isOver)
            {
                _isSlow = true;
                _entries._slow++;
                _entries._isShiftSlow |= _entries.IsShifting;
                _entries.Changed?.Invoke();
            }
        }
    }
}
