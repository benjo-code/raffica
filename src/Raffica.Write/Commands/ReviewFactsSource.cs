using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Commands;

/// <summary>
/// Why a Review command cannot run at the caret, for the rules, read lazily per command: nothing exists before the first question, and nothing is read for a tab without an editing session (the prefix refusal, a flag
/// of the file, is answered without one). The read scans the document once (<see cref="RevisionScanner"/>); the answer is remembered for the model, its edit stamp (a field refresh changes content without raising the
/// revision, so the stamp and not the revision) and the caret. The asks come from the refresh of the ribbon, never from the key path of typing. A scan item that is not <see cref="RevisionSupport.Supported"/> still counts
/// as a revision here: whether it can be resolved is the operation's to say (it counts what it left), never a reason to disable.
/// </summary>
internal sealed class ReviewFactsSource
{
    private ((WordDocument Model, EditStamp Stamp, TextPosition? Caret) Key, Computed Value)? _known;

    /// <summary>How many times the document was scanned for the facts (tests; 0 before the first ask).</summary>
    public int Reads { get; private set; }

    /// <summary>The refusal for the command <paramref name="id"/> at the caret of the tab, or null when it is offered (the operation decides when it runs).</summary>
    public ReviewRefusal? Read(WriteTab? tab, string id)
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

        var caret = session.Caret;
        var model = tab.Docx.Model;
        var key = (model, model.Edits.Stamp, caret);
        if (_known is not { } known || !known.Key.Equals(key))
        {
            try
            {
                Reads++;
                var scan = RevisionScanner.Scan(model);
                known = (key, new Computed(scan.Count, RevisionLocator.Navigable(model, scan), caret is { } at && RevisionLocator.At(scan, at) is not null));
            }
            catch (StalePositionException)
            {
                // A caret that does not belong to the model any more has no facts; the next selection or edit reads again.
                return null;
            }

            _known = known;
        }

        var c = known.Value;
        return id switch
        {
            WriteCommandIds.AcceptAll or WriteCommandIds.RejectAll when c.Count == 0 => ReviewRefusal.NoChanges,
            WriteCommandIds.NextChange or WriteCommandIds.PreviousChange when c.Navigable == 0 => ReviewRefusal.NoChanges,
            WriteCommandIds.AcceptChange or WriteCommandIds.RejectChange or WriteCommandIds.AcceptAuthor or WriteCommandIds.RejectAuthor when !c.AtCaret => ReviewRefusal.NoneAtCaret,
            _ => null,
        };
    }

    private readonly record struct Computed(int Count, int Navigable, bool AtCaret);
}
