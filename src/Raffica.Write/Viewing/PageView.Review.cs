using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using Raffica.Write.Panes;
using Raffica.Write.Settings;

namespace Raffica.Write.Viewing;

/// <summary>
/// The Review commands of the page view (the Changes group of the Review tab): accepting and rejecting the tracked change at the caret, every change, or every change of the author of the change at the caret, and going to the
/// next or the previous change. Each resolve is one <see cref="EditSession.Apply"/> through <see cref="ApplyGuarded"/> (one history step) that lays out through the last page in view and never through the old caret's page
/// (the caret goes to the start of the first change that was resolved), and a command that left changes as they were, or did nothing, says so through <see cref="StructureNote"/>, never silently. The commands have no keys.
/// </summary>
internal sealed partial class PageView
{
    /// <summary>
    /// Shows the tracked changes of this view's document as markup or as Final (the window's switch). The layouts start over on the same model (<see cref="LayoutRunner.SetMarkup"/>), so the pages are new objects and
    /// <see cref="DocumentLayout.Revision"/> rises: the view re-reads them on its next pass and keeps what it held nothing of. The caret and the selection are positions of the model and the ghost text has none, so they stay;
    /// the scroll position is kept by the block at the top of the view (the same anchor as a switch of the view), so the text the reader is looking at stays in place while deleted text comes and goes. A composition ends
    /// (the layout it was drawn in is gone) and so does a drag of an object. A document with no revision, or one that is not open whole yet, changes nothing here.
    /// </summary>
    internal void SetMarkup(bool wanted)
    {
        if (_released)
        {
            return;
        }

        // The anchor is read where TryApplyPending puts one back (the block start lies half an edge below the top of the view), so the same block comes back and a second switch does not drift by a block.
        var anchor = _scroller?.AnchorAt(_offsetY + (EdgeOf(_mode) / 2));
        CancelComposition();
        CancelObjectDrag(ObjectDragCancel.ViewChanged);
        if (!_tab.SetMarkup(wanted))
        {
            return;
        }

        _pending = anchor;
        _show = null;
        _dirty = true;
        EnsureCurrent();
        InvalidateAll();
        UpdateScrollBars();
        NotifyViewChanged();
    }

    /// <summary>
    /// Runs a Review command that resolves changes (<see cref="WriteCommandIds.AcceptChange"/>, <see cref="WriteCommandIds.RejectChange"/>, <see cref="WriteCommandIds.AcceptAll"/>, <see cref="WriteCommandIds.RejectAll"/>,
    /// <see cref="WriteCommandIds.AcceptAuthor"/> and <see cref="WriteCommandIds.RejectAuthor"/>) at the caret; true when it was taken (also when it changed nothing), false for a released view.
    /// </summary>
    internal bool RunReviewCommand(string id)
    {
        if (_released)
        {
            return false;
        }

        var accept = id is WriteCommandIds.AcceptChange or WriteCommandIds.AcceptAll or WriteCommandIds.AcceptAuthor;
        if (IsPrefixDocument)
        {
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.PrefixDocument));
            return true;
        }

        if (SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return true;
        }

        session.SetObjectSelection(null);

        // The selector is made inside the operation from the model as it is when the operation runs (the document may have changed since the command was asked); the editor scans again and refuses a stale item.
        var run = ResolveRevisions(
            session,
            accept ? RevisionAction.Accept : RevisionAction.Reject,
            model => id switch
            {
                WriteCommandIds.AcceptAll or WriteCommandIds.RejectAll => new RevisionSelector.All(),
                _ => ItemAtCaret(model, session) is { } item
                    ? id is WriteCommandIds.AcceptAuthor or WriteCommandIds.RejectAuthor ? new RevisionSelector.ByAuthor(item.Author) : new RevisionSelector.One(item)
                    : null,
            });

        if (session.BlockedReason is not null)
        {
            return true;
        }

        if (!run.Selected)
        {
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.NoneAtCaret));
        }
        else if (run.Outcome is { Left: > 0 } left)
        {
            StructureNote?.Invoke(ReviewWording.LeftNote(left.Left));
        }
        else if (run.Result is null && run.Outcome is not null)
        {
            // The editor found nothing to resolve (the document changed since the command was asked, or the selected changes are gone).
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.NoChanges));
        }
        else if (run.Result is null)
        {
            StructureNote?.Invoke(WriteStrings.NoteStructureFailed);
        }

        return true;
    }

    /// <summary>
    /// Accepts or rejects the change of a row of the revisions pane as one history step: the row must equal the row the scan of the moment holds at its index (a row read before the document changed can never act on
    /// another change; the note says so). A change Write leaves as it is (the pane's rows carry the scan's reason) says why, not only how many. True when the editor resolved it.
    /// </summary>
    internal bool RunRevisionRow(RevisionRowAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_released)
        {
            return false;
        }

        if (IsPrefixDocument)
        {
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.PrefixDocument));
            return false;
        }

        if (SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return false;
        }

        session.SetObjectSelection(null);
        var row = action.Row;
        var stale = false;
        var run = ResolveRevisions(
            session,
            action.Action,
            model =>
            {
                var scan = RevisionScanner.Scan(model);
                if (!HoldsRow(scan, row))
                {
                    stale = true;
                    return null;
                }

                return new RevisionSelector.One(scan.Items[row.Index]);
            });

        if (session.BlockedReason is not null)
        {
            return false;
        }

        if (stale)
        {
            StructureNote?.Invoke(WriteStrings.NoteRevisionRowStale);
        }
        else if (run.Outcome is { Left: > 0 } left)
        {
            StructureNote?.Invoke(RevisionRowWording.LeftReason(row.Support, action.Action) ?? ReviewWording.LeftNote(left.Left));
        }
        else if (run.Result is null && run.Outcome is not null)
        {
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.NoChanges));
        }
        else if (run.Result is null)
        {
            StructureNote?.Invoke(WriteStrings.NoteStructureFailed);
        }

        return run.Result is not null;
    }

    /// <summary>
    /// Moves the caret to the change of a row of the revisions pane and scrolls there. False, with a note, when the row no longer equals the row the scan holds at its index, and when this view cannot go there (a change in
    /// a header, a footer or a comment, or in a note where the view draws none: the same offer as <see cref="RunReviewStep"/>).
    /// </summary>
    internal bool GoToRevisionRow(RevisionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_released || SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return false;
        }

        var model = _tab.Docx.Model;
        var scan = RevisionScanner.Scan(model);
        if (!HoldsRow(scan, row))
        {
            StructureNote?.Invoke(WriteStrings.NoteRevisionRowStale);
            return false;
        }

        var target = scan.Items[row.Index];
        if (!RevisionLocator.Offers(model, target, includeNotes: Mode != WriteView.Writing))
        {
            StructureNote?.Invoke(WriteStrings.NoteRevisionNotShown);
            return false;
        }

        session.SetObjectSelection(null);
        ShowRange(new TextRange(target.Position, target.Position), select: true);
        return true;
    }

    private static bool HoldsRow(RevisionScan scan, RevisionRow row) => (uint)row.Index < (uint)scan.Count && RevisionRow.Of(row.Index, scan.Items[row.Index]) == row;

    private readonly record struct ResolveRun(EditResult? Result, RevisionOutcome? Outcome, bool Selected);

    // One resolve as one operation: the selector is made from the model inside the operation (null: nothing was selected), the editor says what it left.
    private ResolveRun ResolveRevisions(EditSession session, RevisionAction action, Func<WordDocument, RevisionSelector?> select)
    {
        var model = _tab.Docx.Model;
        var prefix = IsPrefixDocument;
        RevisionOutcome? outcome = null;
        var selected = true;
        var result = ApplyGuarded(
            session,
            editor =>
            {
                if (select(model) is not { } selector)
                {
                    selected = false;
                    return null;
                }

                var made = editor.ResolveRevisions(action, selector, prefix);
                outcome = editor.LastRevisionOutcome;
                return made;
            },
            outline: true);
        return new ResolveRun(result, outcome, selected);
    }

    /// <summary>Goes to the next (or the previous) tracked change after the caret in document order, the body first and then the notes, going on from the other end when there is none; true when the command was taken.</summary>
    internal bool RunReviewStep(bool forward)
    {
        if (_released)
        {
            return false;
        }

        if (SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return true;
        }

        var model = _tab.Docx.Model;
        var scan = RevisionScanner.Scan(model);
        if (RevisionLocator.Step(model, scan, session.Caret, forward, includeNotes: Mode != WriteView.Writing) is not { } target)
        {
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.NoChanges));
            return true;
        }

        session.SetObjectSelection(null);
        ShowRange(new TextRange(target.Position, target.Position), select: true);
        return true;
    }

    private static RevisionItem? ItemAtCaret(WordDocument model, EditSession session) =>
        session.Caret is { } caret ? RevisionLocator.At(RevisionScanner.Scan(model), caret) : null;
}
