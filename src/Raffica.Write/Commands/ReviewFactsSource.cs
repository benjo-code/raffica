using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Commands;

/// <summary>
/// Why a Review command cannot run at the caret, for the rules, read lazily per command: nothing exists before the first question, and nothing is read for a tab without an editing session (the prefix refusal, a flag
/// of the file, is answered without one). Two answers are remembered apart: the scan of the document (<see cref="RevisionScanner"/>, with the counts of the changes the commands and the walk can use) for the model and its
/// edit moves (a field refresh changes content without raising the revision, and an undo restores an old stamp with other paragraph objects, so neither the revision nor the stamp: the move count of <see cref="DocumentEdits"/> never falls), and what the caret is in for that scan and the caret, so a move of the caret never scans again and only an
/// edit does. The asks come from the refresh of the ribbon, never from the key path of typing. A scan item that is not <see cref="RevisionSupport.Supported"/> still counts as a revision here: whether it can be
/// resolved is the operation's to say (it counts what it left), never a reason to disable.
/// </summary>
internal sealed class ReviewFactsSource
{
    private ((WordDocument Model, long Moves) Key, Scanned Value)? _scan;
    private ((WordDocument Model, long Moves, TextPosition? Caret) Key, bool Value)? _atCaret;

    /// <summary>How many times the document was scanned for the facts (tests; 0 before the first ask).</summary>
    public int Reads { get; private set; }

    /// <summary>The refusal for the command <paramref name="id"/> at the caret of the tab, or null when it is offered (the operation decides when it runs). <paramref name="includeNotes"/> is false where the view draws no notes (the writing view): the walk then counts the body only.</summary>
    public ReviewRefusal? Read(WriteTab? tab, string id, bool includeNotes = true)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (tab is null)
        {
            return null;
        }

        var resolves = id is WriteCommandIds.AcceptChange or WriteCommandIds.RejectChange or WriteCommandIds.AcceptAll or WriteCommandIds.RejectAll or WriteCommandIds.AcceptAuthor or WriteCommandIds.RejectAuthor;
        if (resolves && tab.Docx.IsPrefix)
        {
            return ReviewRefusal.PrefixDocument;
        }

        if (tab.Editor is not { BlockedReason: null } session)
        {
            return null;
        }

        var model = tab.Docx.Model;
        var moves = model.Edits.Moves;
        var caret = session.Caret;
        try
        {
            if (_scan is not { } scanned || scanned.Key != (model, moves))
            {
                Reads++;
                var scan = RevisionScanner.Scan(model);
                scanned = ((model, moves), new Scanned(scan, scan.Count, RevisionLocator.Navigable(model, scan), RevisionLocator.Navigable(model, scan, includeNotes: false)));
                _scan = scanned;
            }

            var c = scanned.Value;
            switch (id)
            {
                case WriteCommandIds.AcceptAll or WriteCommandIds.RejectAll:
                    return c.Count == 0 ? ReviewRefusal.NoChanges : null;
                case WriteCommandIds.NextChange or WriteCommandIds.PreviousChange:
                    return (includeNotes ? c.Navigable : c.NavigableInBody) == 0 ? ReviewRefusal.NoChanges : null;
                case WriteCommandIds.AcceptChange or WriteCommandIds.RejectChange or WriteCommandIds.AcceptAuthor or WriteCommandIds.RejectAuthor:
                    var key = (model, moves, caret);
                    if (_atCaret is not { } at || !at.Key.Equals(key))
                    {
                        at = (key, caret is { } position && RevisionLocator.At(c.Scan, position) is not null);
                        _atCaret = at;
                    }

                    return at.Value ? null : ReviewRefusal.NoneAtCaret;
                default:
                    return null;
            }
        }
        catch (StalePositionException)
        {
            // A caret that does not belong to the model any more has no facts; the next selection or edit reads again.
            return null;
        }
    }

    private readonly record struct Scanned(RevisionScan Scan, int Count, int Navigable, int NavigableInBody);
}
