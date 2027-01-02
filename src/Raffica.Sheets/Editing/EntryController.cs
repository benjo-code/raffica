using Avalonia.Input;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing.Entry;
using Raffica.Sheets.Engine.Formats;
using Raffica.Sheets.Engine.Formulas;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Model;
using Raffica.Sheets.Reading;

namespace Raffica.Sheets.Editing;

/// <summary>
/// The entries of a tab: the one that is open, and those that the worker has not made yet, with the commands between them. No key waits for the worker: what was entered shows at once, and comes back into
/// the box when it is refused: at once when the user has done nothing since, else when he goes to its cell or the entries are committed. It belongs to the UI thread.
/// </summary>
internal sealed partial class EntryController : IOpenEntry
{
    private readonly SheetsTab _tab;

    // What was refused while the user did something else, in the order of the refusals, one for a cell.
    private readonly List<Refused> _waiting = [];
    private readonly List<Task> _running = [];

    private CellEdit? _edit;
    private EntryTextBox? _box;

    // What was selected when the entry was opened: a fill goes there.
    private GridSelection _selection = GridSelection.At(default);

    // Which of the two boxes the user types in.
    private bool _isInBar;

    // The last entry that was made and not said yet, as its value is still calculated, with the selection there was then.
    private (SheetId Sheet, CellRef Cell, string? Note, GridSelection Selection)? _untold;

    // The keyboard goes to the cells and not back into the box.
    private bool _isClosing;

    // The selection is brought to an entry that opens, which is no way of the user to a cell.
    private bool _isOpening;

    // The sheet that the cells show.
    private SheetId _sheet;

    // How many entries were opened: with what is done in the cells it tells whether the user did anything since a moment.
    private int _opened;

    // Why the entry that is open was refused, and what was said last.
    private string? _reason;
    private string? _said;

    public EntryController(SheetsTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        (_tab, _sheet) = (tab, tab.ActiveSheet);
        tab.View.Cells.SelectionChanged += OpenHere;
    }

    /// <summary>An entry was opened or closed, or what is on its way is something else.</summary>
    public event Action? Changed;

    /// <summary>The entry that is open, null for none.</summary>
    public CellEdit? Edit => _edit;

    CellEdit IOpenEntry.Edit => _edit!;

    /// <summary>What was entered and is in no scene yet.</summary>
    public PendingEntries Pending { get; } = new();

    /// <summary>Whether there is anything of the user that is in no workbook: an entry that is open, on its way or refused, or an undo or redo on its way.</summary>
    public bool HasAny => _edit is not null || IsUnderWay || _waiting.Count > 0;

    /// <summary>What the last entry that was made cost the worker (<see cref="EditReply.WorkerMs"/>). For a measurement.</summary>
    public double LastWorkerMs { get; private set; }

    /// <summary>Why the entry that is open was refused, else which cell has one that was refused and waits. Null when there is neither.</summary>
    public string? Reason => _reason ?? (_waiting.Count > 0 ? WaitingText(_waiting[^1]) : null);

    /// <summary>Opens an entry for the cell that has the input. False when there is none, or when its content is not known and was asked for, which is said.</summary>
    /// <param name="typed">What takes the place of the content, null to edit the content.</param>
    /// <param name="inBar">Whether the user types in the formula bar.</param>
    public bool Begin(string? typed, bool inBar)
    {
        if (_edit is not null)
        {
            Focus();
            return true;
        }

        if (_tab.View.Cells.Scene is not { } scene)
        {
            return false;
        }

        if (IsSlowlyShifting)
        {
            _tab.Note(SheetsStrings.ReasonStillWorking);
            return false;
        }

        var selection = _tab.View.Cells.Position.Selection;
        var cell = scene.Sheet.MergeAt(selection.Input)?.First ?? selection.Input;
        if (typed is null && WaitingAt(_tab.ActiveSheet, cell) is { } refused)
        {
            _waiting.Remove(refused);
            Reopen(refused, selection, inBar, takesFocus: true);
            return true;
        }

        if (typed is null && IsShifting)
        {
            _tab.Note(SheetsStrings.ReasonStillWorking);
            return false;
        }

        // While cells are moved nobody knows what the cell will hold: whatever is typed there is another text then.
        var content = IsShifting ? null : Pending.TextAt(_tab.ActiveSheet, cell) ?? CellContent.ToEdit(scene, cell);
        if (typed is null && content is null)
        {
            _tab.Note(_tab.Session.FailureOf(_tab.ActiveSheet) is null ? SheetsStrings.FormulaBarLoading : SheetsStrings.FormulaBarNotRead);
            return false;
        }

        Open(new CellEdit(_tab.ActiveSheet, cell, content, typed ?? content!, typed is null ? EntryMode.Edit : EntryMode.Enter), selection, inBar, takesFocus: true);
        return true;
    }

    /// <summary>
    /// Ends the entry that is open and waits until everything that was entered is in the workbook. False when something was refused, now or before: its box is open then, with
    /// its text. Of several it is the first one.
    /// </summary>
    public async Task<bool> CommitAsync(EntryEnd end)
    {
        if (_edit is not null && !(Close(end) && _edit is null))
        {
            return false;
        }

        while (_running.RemoveAll(static each => each.IsCompleted) >= 0 && _running.Count > 0)
        {
            await Task.WhenAll(_running);
        }

        if (_edit is null && _waiting.Count > 0)
        {
            var refused = _waiting[0];
            _waiting.RemoveAt(0);
            BringBack(refused);
        }

        return _edit is null;
    }

    /// <summary>
    /// The same for a save, which the user does not wait for: what he enters meanwhile is none of it, whatever becomes of that. False when something was refused that was
    /// entered before.
    /// </summary>
    public async Task<bool> CommitForSaveAsync()
    {
        if (_edit is not null && !(Close(EntryEnd.Stay) && _edit is null))
        {
            return false;
        }

        await Task.WhenAll([.. _running]);
        if (_waiting.Count == 0)
        {
            // An entry that was refused at once is open again, with its reason.
            return _reason is null;
        }

        if (_edit is null)
        {
            var refused = _waiting[0];
            _waiting.RemoveAt(0);
            BringBack(refused);
        }

        return false;
    }

    public bool TryLeave()
    {
        if (_edit is null)
        {
            return true;
        }

        var sheet = _tab.ActiveSheet;
        return Close(EntryEnd.Stay) && _edit is null && _tab.ActiveSheet == sheet;
    }

    /// <summary>Whether another sheet can be shown. A formula that wants a reference is taken along; everything else ends.</summary>
    public bool MayLeaveSheet(SheetId sheet) =>
        _edit is not { } edit || edit.Sheet == sheet || edit.WantsReference || (Close(EntryEnd.Stay, showsSheet: false) && _edit is null);

    public void Choose(CellRange range)
    {
        if (_edit is not { } edit)
        {
            return;
        }

        var sheet = _tab.ActiveSheet == edit.Sheet ? null : _tab.Outline.Sheet(_tab.ActiveSheet).Name;
        if (ReferencePointer.Of(range, sheet) is { } reference)
        {
            edit.Point(reference);
        }
        else
        {
            _tab.Note(SheetsStrings.RefusedOther);
        }
    }

    public void Do(EntryAction action)
    {
        if (_edit is not { } edit)
        {
            return;
        }

        switch (action.Step)
        {
            case EntryStep.Cancel:
                Return(edit);
                Hide();
                SayStanding();
                break;
            case EntryStep.End:
                Close(action.End);
                break;
            case EntryStep.Move when edit.WantsReference:
                _tab.View.Cells.ChooseBy(action.Move);
                break;
            case EntryStep.Move:
                Close(EntryEnd.Stay, action.Move);
                break;
        }
    }

    public void Focus()
    {
        if (_edit is null || _isClosing)
        {
            return;
        }

        if ((_isInBar || !IsHere) && _tab.View.FormulaBar is FormulaBar bar)
        {
            bar.ContentBox.Focus();
        }
        else
        {
            _box?.Focus();
        }
    }

    /// <summary>The formula bar has the keyboard.</summary>
    public void EnterBar()
    {
        // On another sheet than its own an entry has no other box: this is no choice of the user.
        if (IsHere)
        {
            _isInBar = true;
        }
    }

    /// <summary>The tab shows another sheet, or the first rows of one.</summary>
    public void FollowSheet()
    {
        var cells = _tab.View.Cells;
        _sheet = _tab.ActiveSheet;
        cells.ShowPending(Pending, _tab.ActiveSheet);
        if (_edit is null)
        {
            OpenHere();
            return;
        }

        var hadFocus = HasFocus;
        if (!IsHere && hadFocus)
        {
            Focus();
        }

        cells.ShowEntry(this, IsHere);
        if (IsHere && hadFocus)
        {
            Focus();
        }
    }

    /// <summary>The sheets, names or tables are others. What the user has typed for a sheet that is gone has no cell any more, and he is told that it is lost.</summary>
    public void FollowOutline()
    {
        var isLost = _waiting.RemoveAll(each => !_tab.Outline.TrySheet(each.Sheet, out _)) > 0;
        if (_edit is { } edit && !_tab.Outline.TrySheet(edit.Sheet, out _))
        {
            isLost = true;
            Hide();
        }

        if (isLost)
        {
            Say(SheetsStrings.NoteTextNotKept);
        }
    }

    /// <summary>The workbook is another one, or the tab is closed: nothing of what was entered goes anywhere.</summary>
    public void Drop()
    {
        _waiting.Clear();
        _untold = null;
        _hasShifted = false;
        Hide();
        Pending.Clear();
    }

    private bool IsHere => _edit?.Sheet == _tab.ActiveSheet && _tab.View.Cells.Scene is not null;

    private bool HasFocus => _box is { IsFocused: true } || _tab.View.FormulaBar is FormulaBar { ContentBox.IsFocused: true };

    private void Open(CellEdit edit, GridSelection selection, bool inBar, bool takesFocus)
    {
        var cells = _tab.View.Cells;
        _opened++;
        _tab.Session.ExpectEdit();
        (_edit, _selection, _isInBar, _reason) = (edit, selection, inBar, null);
        cells.ShowPending(Pending, _tab.ActiveSheet);
        cells.ShowEntry(this, IsHere);
        if (_box is null && cells.EntryBox is { } box)
        {
            _box = box;
            box.GotFocus += (_, _) => _isInBar = false;
        }

        Changed?.Invoke();
        if (takesFocus)
        {
            Focus();
        }
    }

    // The keyboard goes first: a box that is hidden while it has it would lose it to nobody.
    private void Hide()
    {
        if (_edit is null)
        {
            return;
        }

        _isClosing = true;
        if (HasFocus)
        {
            _tab.View.Cells.Focus();
        }

        _tab.View.Cells.HideEntry();
        (_edit, _isClosing, _reason) = (null, false, null);
        Changed?.Invoke();
    }

    // To the sheet of the entry, which another one can be shown in place of.
    private void Return(CellEdit edit)
    {
        if (_tab.ActiveSheet != edit.Sheet)
        {
            _tab.ShowSheet(edit.Sheet);
        }
    }

    /// <summary>Ends the entry. False when its formula cannot be read: it stays open, and what is wrong is said.</summary>
    /// <param name="move">Where the input goes with a key that <paramref name="end"/> has no word for.</param>
    private bool Close(EntryEnd end, GridMove? move = null, bool showsSheet = true)
    {
        var (edit, cells) = (_edit!, _tab.View.Cells);
        var text = CellContent.WithPlainBreaks(edit.Text);
        IReadOnlyList<CellRange> ranges = end == EntryEnd.Fill && (_selection.Others.Count > 0 || _selection.Primary.First != _selection.Primary.Last)
            ? [.. _selection.Others, _selection.Primary]
            : [new CellRange(edit.Cell, edit.Cell)];
        var isEdit = text != edit.Original || ranges.Count > 1 || ranges[0].First != ranges[0].Last;
        var scene = _tab.Session.Scene(edit.Sheet);
        if (isEdit && scene is not null && Parse(scene, edit.Cell, text).Problem != FormulaProblem.None)
        {
            _reason = RefusalText.Of(EditRefusal.BadFormula);
            edit.Set(edit.Text, FormulaText.Read(text).Position);
            Say(_reason);
            Focus();
            return false;
        }

        if (showsSheet)
        {
            Return(edit);
        }

        var selection = _selection;
        var pending = isEdit && scene is not null ? Pending.Add(edit.Sheet, ranges, text) : null;
        if (pending is not null)
        {
            // Another text for the cell takes the place of the one that was refused.
            _waiting.RemoveAll(each => (each.Sheet, each.Cell) == (edit.Sheet, edit.Cell));
        }

        Hide();
        SayStanding();
        if ((move ?? MoveOf(end)) is { } to && cells.Scene is not null)
        {
            if (pending is null)
            {
                cells.MoveBy(to);
            }
            else
            {
                cells.MoveQuietly(to);
            }
        }

        if (pending is not null)
        {
            var culture = scene!.Styles.Culture;
            Run(pending, new Refused(edit.Sheet, edit.Cell, edit.Original, text, selection, string.Empty), editor => editor.Enter(edit.Sheet, ranges, edit.Cell, text, culture));
        }

        return true;
    }

    private static GridMove? MoveOf(EntryEnd end) => end switch
    {
        EntryEnd.Down => new GridMove(NavigationKey.Enter),
        EntryEnd.Up => new GridMove(NavigationKey.Enter, Shift: true),
        EntryEnd.Right => new GridMove(NavigationKey.Tab),
        EntryEnd.Left => new GridMove(NavigationKey.Tab, Shift: true),
        _ => null,
    };

    private static TypedEntry Parse(SheetScene scene, CellRef cell, string text) =>
        EntryParser.Parse(text, scene.Styles.Culture, scene.Styles.Look(scene.Sheet.StyleAt(cell)).Format, scene.Sheet.Date1904);

    private void Run(PendingEntry pending, Refused entry, Func<WorkbookEditor, EditOutcome> edit) => Run(SendAsync(pending, entry, edit));

    private void Run(Task sending)
    {
        _running.RemoveAll(static each => each.IsCompleted);
        _running.Add(sending);
    }

    /// <summary>Has the worker make an edit, which shows until then, and shows what became of it.</summary>
    /// <param name="entry">What is opened again when it is refused.</param>
    private async Task SendAsync(PendingEntry pending, Refused entry, Func<WorkbookEditor, EditOutcome> edit)
    {
        // The move that ends the entry is behind it.
        var moment = Now();
        if (await MakeAsync(pending, edit, EditNeeds.Sheet) is not { } made)
        {
            return;
        }

        if (made is { IsDone: true, Reply: { } reply })
        {
            Tell(reply, pending, entry);
        }
        else if (!_tab.Outline.TrySheet(entry.Sheet, out _))
        {
            // Its sheet was deleted in front of it: there is no cell where it could be edited.
            Say(SheetsStrings.NoteTextNotKept);
        }
        else if (_edit is null && (_tab.View.Cells.IsFocused || made.IsGivenUp) && Now() == moment)
        {
            BringBack(entry with { Reason = made.Reason });
        }
        else
        {
            // The user is at something else: his keyboard and his place are his.
            _waiting.RemoveAll(each => (each.Sheet, each.Cell) == (entry.Sheet, entry.Cell));
            _waiting.Add(entry with { Reason = made.Reason });
            Say(WaitingText(_waiting[^1]));
        }

        Changed?.Invoke();
    }

    // Another one afterwards tells that the user went to another place, pressed a key in the cells or began another entry.
    private UserPlace Now() => PlaceIn(_tab);

    // Once for several entries that were typed one after the other: about the last one.
    private void Tell(EditReply reply, PendingEntry pending, Refused entry)
    {
        var cells = _tab.View.Cells;
        string? note = null;
        if (reply.Reason == NotSupported.UnknownFunction)
        {
            note = SheetsStrings.NoteUnknownFunction;
            Say(note);
        }

        if (!Pending.IsEmpty || _edit is not null || _tab.ActiveSheet != entry.Sheet || cells.Scene is not { } scene)
        {
            return;
        }

        if (reply.Outcome.KeptAsText)
        {
            note = SheetsStrings.NoteKeptAsText;
            var culture = scene.Styles.Culture;
            var isNumber = pending.Ranges is [var range] && range.First == range.Last && !scene.Styles.Look(scene.Sheet.StyleAt(entry.Cell)).Format.IsText
                && EntryParser.TryNumber(entry.Text, culture, out _);
            cells.ShowNote(entry.Cell, note, isNumber
                ? (SheetsStrings.NoteConvert, SheetsStrings.NoteConvertName, () => Run(
                    Pending.Add(entry.Sheet, pending.Ranges, entry.Text), entry, editor => editor.EnterNumber(entry.Sheet, entry.Cell, entry.Text, culture)))
                : null);
        }

        _untold = (entry.Sheet, entry.Cell, note, cells.Position.Selection);
        FollowScene();
    }

    /// <summary>The cells show another scene: the value of the last entry can be there now, and is said once. Whoever did something else since then has heard of that.</summary>
    public void FollowScene()
    {
        if (_untold is not { } untold)
        {
            return;
        }

        var cells = _tab.View.Cells;
        if (_edit is not null || !Pending.IsEmpty || _tab.ActiveSheet != untold.Sheet || cells.Scene is not { } scene || cells.Position.Selection != untold.Selection)
        {
            _untold = null;
            return;
        }

        if (_tab.Session.Status.Calculation.Phase == CalcPhase.Calculating && scene.Facts.Marks.TryGetValue(untold.Cell, out var mark) && mark == CellMark.Waiting)
        {
            return;
        }

        _untold = null;
        cells.AnnounceEntry(untold.Cell, untold.Note);
    }

    // It is edited where it was typed, with the cells selected that were then.
    private void BringBack(Refused entry)
    {
        var cells = _tab.View.Cells;
        _isOpening = true;
        try
        {
            _tab.ShowSheet(entry.Sheet);
            if (cells.Scene is not null)
            {
                cells.Restore(entry.Selection);
            }
        }
        finally
        {
            _isOpening = false;
        }

        Reopen(entry, entry.Selection, inBar: false, takesFocus: true);
    }

    private void Reopen(Refused entry, GridSelection selection, bool inBar, bool takesFocus)
    {
        Open(new CellEdit(entry.Sheet, entry.Cell, entry.Original, entry.Text, EntryMode.Edit), selection, inBar, takesFocus);
        _reason = entry.Reason;
        Say(entry.Reason);
    }

    // The user came to a cell with an entry that was refused.
    private void OpenHere()
    {
        // While a sheet is being shown this comes too early: the cells are to go to a place there.
        if (_waiting.Count == 0 || _edit is not null || _isOpening || IsSlowlyShifting || _sheet != _tab.ActiveSheet || _tab.View.Cells.Scene is not { } scene)
        {
            return;
        }

        var selection = _tab.View.Cells.Position.Selection;
        if (WaitingAt(_sheet, scene.Sheet.MergeAt(selection.Input)?.First ?? selection.Input) is { } entry)
        {
            _waiting.Remove(entry);

            // From the name box or a list the keyboard comes to the cells by itself, and so to the box.
            Reopen(entry, selection, inBar: false, takesFocus: _tab.View.Cells.IsFocused);
        }
    }

    private Refused? WaitingAt(SheetId sheet, CellRef cell) => _waiting.Find(each => (each.Sheet, each.Cell) == (sheet, cell));

    private string WaitingText(Refused entry)
    {
        // The sheet can be gone while another one is being shown, and the entry goes with it right after that.
        var sheet = entry.Sheet == _tab.ActiveSheet || !_tab.Outline.TrySheet(entry.Sheet, out var other) ? null : other.Name;
        var cell = ReferencePointer.Of(new CellRange(entry.Cell, entry.Cell), sheet) ?? entry.Cell.ToString();
        return SheetsStrings.Fill(SheetsStrings.NoteEntryWaits, cell).Replace("{1}", entry.Reason, StringComparison.Ordinal);
    }

    private void Say(string? text)
    {
        _said = text;
        _tab.Note(text);
    }

    // What was said of the last entry is over. That another one waits still holds, and is not read out again.
    private void SayStanding()
    {
        if (Reason is not { } text || text != _said)
        {
            Say(Reason);
        }
    }

    private sealed record Refused(SheetId Sheet, CellRef Cell, string? Original, string Text, GridSelection Selection, string Reason);
}
