using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Model;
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
        var prefix = IsPrefixDocument;
        if (prefix)
        {
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.PrefixDocument));
            return true;
        }

        if (SessionForCommand() is not { } session || session.BlockedReason == EditBlockedReason.Saving)
        {
            return true;
        }

        session.SetObjectSelection(null);
        var model = _tab.Docx.Model;
        RevisionOutcome? outcome = null;
        var found = true;

        // The selector is made inside the operation from the model as it is when the operation runs (the document may have changed since the command was asked); the editor scans again and refuses a stale item.
        var result = ApplyGuarded(
            session,
            editor =>
            {
                RevisionSelector? selector = id switch
                {
                    WriteCommandIds.AcceptAll or WriteCommandIds.RejectAll => new RevisionSelector.All(),
                    _ => ItemAtCaret(model, session) is { } item
                        ? id is WriteCommandIds.AcceptAuthor or WriteCommandIds.RejectAuthor ? new RevisionSelector.ByAuthor(item.Author) : new RevisionSelector.One(item)
                        : null,
                };
                if (selector is null)
                {
                    found = false;
                    return null;
                }

                var made = editor.ResolveRevisions(accept ? RevisionAction.Accept : RevisionAction.Reject, selector, prefix);
                outcome = editor.LastRevisionOutcome;
                return made;
            },
            outline: true);

        if (session.BlockedReason is not null)
        {
            return true;
        }

        if (!found)
        {
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.NoneAtCaret));
        }
        else if (outcome is { Left: > 0 } left)
        {
            StructureNote?.Invoke(ReviewWording.LeftNote(left.Left));
        }
        else if (result is null && outcome is not null)
        {
            // The editor found nothing to resolve (the document changed since the command was asked, or the selected changes are gone).
            StructureNote?.Invoke(ReviewWording.ReasonText(ReviewRefusal.NoChanges));
        }
        else if (result is null)
        {
            StructureNote?.Invoke(WriteStrings.NoteStructureFailed);
        }

        return true;
    }

    /// <summary>Goes to the next (or the previous) tracked change after the caret in document order, the body first and then the notes, going on from the other end when there is none; true when the command was taken.</summary>
    internal bool RunReviewStep(bool forward)
    {
        if (_released)
        {
            return false;
        }

        if (SessionForCommand() is not { } session || session.BlockedReason == EditBlockedReason.Saving)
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
