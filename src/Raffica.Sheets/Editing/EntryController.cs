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
/// The entries of a tab: the one that is open, and those that the worker has not made yet. No key waits for the worker: what was entered shows at once, and comes back into
/// the box when it is refused. It belongs to the UI thread.
/// </summary>
internal sealed class EntryController(SheetsTab tab) : IOpenEntry
{
    // In their order. The first one opens as soon as no other entry is.
    private readonly Queue<Refused> _refused = new();
    private readonly List<Task<bool>> _running = [];

    private CellEdit? _edit;
    private EntryTextBox? _box;

    // What was selected when the entry was opened: a fill goes there.
    private GridSelection _selection = GridSelection.At(default);

    // Which of the two boxes the user types in.
    private bool _isInBar;

    // The last entry that was made and not said yet, as its value is still calculated, with the selection there was then.
    private (int Sheet, CellRef Cell, string? Note, GridSelection Selection)? _untold;

    // The keyboard goes to the cells and not back into the box.
    private bool _isClosing;

    /// <summary>An entry was opened or closed, or what is on its way is something else.</summary>
    public event Action? Changed;

    /// <summary>The entry that is open, null for none.</summary>
    public CellEdit? Edit => _edit;

    CellEdit IOpenEntry.Edit => _edit!;

    /// <summary>What was entered and is in no scene yet.</summary>
    public PendingEntries Pending { get; } = new();

    /// <summary>Why the entry that is open was refused, null when it was not.</summary>
    public string? Reason { get; private set; }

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

        if (tab.View.Cells.Scene is not { } scene)
        {
            return false;
        }

        var selection = tab.View.Cells.Position.Selection;
        var cell = scene.Sheet.MergeAt(selection.Input)?.First ?? selection.Input;
        var content = Pending.TextAt(tab.ActiveSheet, cell) ?? CellContent.ToEdit(scene, cell);
        if (typed is null && content is null)
        {
            tab.Note(tab.Session.FailureOf(tab.ActiveSheet) is null ? SheetsStrings.FormulaBarLoading : SheetsStrings.FormulaBarNotRead);
            return false;
        }

        Open(new CellEdit(tab.ActiveSheet, cell, content, typed ?? content!, typed is null ? EntryMode.Edit : EntryMode.Enter), selection, inBar, takesFocus: true);
        return true;
    }

    /// <summary>
    /// Ends the entry that is open and waits until everything that was entered is in the workbook. False when something was refused: its box is open then, with its text.
    /// </summary>
    public async Task<bool> CommitAsync(EntryEnd end)
    {
        if (_edit is not null && !(Close(end) && _edit is null))
        {
            return false;
        }

        var isMade = await Task.WhenAll(_running);
        return Array.TrueForAll(isMade, static each => each);
    }

    public bool TryLeave()
    {
        if (_edit is null)
        {
            return true;
        }

        var sheet = tab.ActiveSheet;
        return Close(EntryEnd.Stay) && _edit is null && tab.ActiveSheet == sheet;
    }

    /// <summary>Whether another sheet can be shown. A formula that wants a reference is taken along; everything else ends.</summary>
    public bool MayLeaveSheet(int sheet) =>
        _edit is not { } edit || edit.Sheet == sheet || edit.WantsReference || (Close(EntryEnd.Stay, showsSheet: false) && _edit is null);

    public void Choose(CellRange range)
    {
        if (_edit is not { } edit)
        {
            return;
        }

        var sheet = tab.ActiveSheet == edit.Sheet ? null : tab.Session.Outline.Sheets[tab.ActiveSheet].Name;
        if (ReferencePointer.Of(range, sheet) is { } reference)
        {
            edit.Point(reference);
        }
        else
        {
            tab.Note(SheetsStrings.RefusedOther);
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
                tab.Note(null);
                Return(edit);
                Hide();
                OpenRefused();
                break;
            case EntryStep.End:
                Close(action.End);
                break;
            case EntryStep.Move when edit.WantsReference:
                tab.View.Cells.ChooseBy(action.Move);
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

        if ((_isInBar || !IsHere) && tab.View.FormulaBar is FormulaBar bar)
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
        var cells = tab.View.Cells;
        cells.ShowPending(Pending, tab.ActiveSheet);
        if (_edit is null)
        {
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

    /// <summary>The workbook is another one, or the tab is closed: nothing of what was entered goes anywhere.</summary>
    public void Drop()
    {
        _refused.Clear();
        _untold = null;
        Hide();
        Pending.Clear();
    }

    private bool IsHere => _edit?.Sheet == tab.ActiveSheet && tab.View.Cells.Scene is not null;

    private bool HasFocus => _box is { IsFocused: true } || tab.View.FormulaBar is FormulaBar { ContentBox.IsFocused: true };

    private void Open(CellEdit edit, GridSelection selection, bool inBar, bool takesFocus)
    {
        var cells = tab.View.Cells;
        (_edit, _selection, _isInBar, Reason) = (edit, selection, inBar, null);
        cells.ShowPending(Pending, tab.ActiveSheet);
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
            tab.View.Cells.Focus();
        }

        tab.View.Cells.HideEntry();
        (_edit, _isClosing, Reason) = (null, false, null);
        Changed?.Invoke();
    }

    // To the sheet of the entry, which another one can be shown in place of.
    private void Return(CellEdit edit)
    {
        if (tab.ActiveSheet != edit.Sheet)
        {
            tab.ShowSheet(edit.Sheet);
        }
    }

    /// <summary>Ends the entry. False when its formula cannot be read: it stays open, and what is wrong is said.</summary>
    /// <param name="move">Where the input goes with a key that <paramref name="end"/> has no word for.</param>
    private bool Close(EntryEnd end, GridMove? move = null, bool showsSheet = true)
    {
        var (edit, cells) = (_edit!, tab.View.Cells);
        var text = CellContent.WithPlainBreaks(edit.Text);
        IReadOnlyList<CellRange> ranges = end == EntryEnd.Fill && (_selection.Others.Count > 0 || _selection.Primary.First != _selection.Primary.Last)
            ? [.. _selection.Others, _selection.Primary]
            : [new CellRange(edit.Cell, edit.Cell)];
        var isEdit = text != edit.Original || ranges.Count > 1 || ranges[0].First != ranges[0].Last;
        var scene = tab.Session.Scene(edit.Sheet);
        if (isEdit && scene is not null && Parse(scene, edit.Cell, text).Problem != FormulaProblem.None)
        {
            Reason = RefusalText.Of(EditRefusal.BadFormula);
            edit.Set(edit.Text, FormulaText.Read(text).Position);
            tab.Note(Reason);
            Focus();
            return false;
        }

        if (showsSheet)
        {
            Return(edit);
        }

        var selection = _selection;
        var pending = isEdit && scene is not null ? Pending.Add(edit.Sheet, ranges, text) : null;
        tab.Note(null);
        Hide();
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

        OpenRefused();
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

    private void Run(PendingEntry pending, Refused entry, Func<WorkbookEditor, EditOutcome> edit)
    {
        _running.RemoveAll(static each => each.IsCompleted);
        _running.Add(SendAsync(pending, entry, edit));
    }

    /// <summary>Has the worker make an edit, which shows until then, and shows what became of it.</summary>
    /// <param name="entry">What is opened again when it is refused.</param>
    private async Task<bool> SendAsync(PendingEntry pending, Refused entry, Func<WorkbookEditor, EditOutcome> edit)
    {
        var session = tab.Session;
        EditReply? reply = null;
        var reason = SheetsStrings.RefusedNotRead;
        try
        {
            reply = await session.EditAsync(entry.Sheet, edit);
            reason = RefusalText.Of(reply.Outcome.Refusal);
        }
        catch (OperationCanceledException)
        {
            // The workbook is closed.
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The sheet is damaged, or the edit has a fault. The text comes back.
            reason = session.FailureOf(entry.Sheet) is null ? SheetsStrings.RefusedOther : reason;
        }

        if (!ReferenceEquals(session, tab.Session))
        {
            return false;
        }

        // The scene with the edit first, or the old value would show in between.
        tab.Refresh();
        Pending.Remove(pending);
        var isMade = reply is { Outcome.Refusal: EditRefusal.None or EditRefusal.Nothing };
        if (isMade)
        {
            Tell(reply!, pending, entry);
        }
        else
        {
            _refused.Enqueue(entry with { Reason = reason });
        }

        Changed?.Invoke();
        OpenRefused();
        return isMade;
    }

    // Once for several entries that were typed one after the other: about the last one.
    private void Tell(EditReply reply, PendingEntry pending, Refused entry)
    {
        var cells = tab.View.Cells;
        string? note = null;
        if (reply.Reason == NotSupported.UnknownFunction)
        {
            note = SheetsStrings.NoteUnknownFunction;
            tab.Note(note);
        }

        if (!Pending.IsEmpty || _edit is not null || tab.ActiveSheet != entry.Sheet || cells.Scene is not { } scene)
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

        var cells = tab.View.Cells;
        if (_edit is not null || !Pending.IsEmpty || tab.ActiveSheet != untold.Sheet || cells.Scene is not { } scene || cells.Position.Selection != untold.Selection)
        {
            _untold = null;
            return;
        }

        if (tab.Session.Status.Calculation.Phase == CalcPhase.Calculating && scene.Facts.Marks.TryGetValue(untold.Cell, out var mark) && mark == CellMark.Waiting)
        {
            return;
        }

        _untold = null;
        cells.AnnounceEntry(untold.Cell, untold.Note);
    }

    // It is edited where it was typed, with the cells selected that were then.
    private void OpenRefused()
    {
        if (_edit is not null || !_refused.TryDequeue(out var entry))
        {
            return;
        }

        var cells = tab.View.Cells;
        var takesFocus = cells.IsFocused;
        tab.ShowSheet(entry.Sheet);
        if (cells.Scene is not null)
        {
            cells.Restore(entry.Selection);
        }

        Open(new CellEdit(entry.Sheet, entry.Cell, entry.Original, entry.Text, EntryMode.Edit), entry.Selection, inBar: false, takesFocus);
        Reason = entry.Reason;
        tab.Note(entry.Reason);
    }

    private sealed record Refused(int Sheet, CellRef Cell, string? Original, string Text, GridSelection Selection, string Reason);
}
