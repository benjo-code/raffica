using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Commands;

/// <summary>Why a link command is refused at the selection: there is no link to open or to remove, or the editor's reason. The default refuses nothing.</summary>
internal readonly record struct LinkBlock(bool NoLink, LinkRefusal? Refusal);

/// <summary>The words for the reasons a link command is refused (the reason of the disabled command, and the note after a key or a card).</summary>
internal static class LinkWording
{
    /// <summary>The words for a refusal of the editor, in the UI language.</summary>
    public static string ReasonText(LinkRefusal refusal) => refusal switch
    {
        LinkRefusal.SeveralParagraphs => WriteStrings.ReasonLinkSeveralParagraphs,
        LinkRefusal.CutsField => WriteStrings.ReasonLinkCutsField,
        LinkRefusal.CutsLink => WriteStrings.ReasonLinkCutsLink,
        LinkRefusal.CutsTrackedChange => WriteStrings.ReasonLinkCutsTrackedChange,
        LinkRefusal.InsideField => WriteStrings.ReasonLinkInsideField,
        LinkRefusal.AddressNotAccepted => WriteStrings.LinkProblemAddress,
        LinkRefusal.NoText => WriteStrings.ReasonLinkNoText,
        LinkRefusal.PrefixDocument => WriteStrings.ReasonLinkPrefix,
        LinkRefusal.RestrictedControl => WriteStrings.ReasonLinkRestrictedControl,
        LinkRefusal.TextCannotBeChanged => WriteStrings.ReasonLinkTextFixed,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
    };
}

/// <summary>
/// What the three link commands need of the selection, read lazily: nothing exists before the first question, and nothing is read for a tab without an editing session (the prefix refusal is a flag of the file). One read
/// answers all three commands and is remembered for the model, its edit stamp and the selection. The asks come from the refresh of the ribbon, never from the key path of typing or from a pointer move.
/// </summary>
internal sealed class LinkFactsSource
{
    private ((WordDocument Model, EditStamp Stamp, TextRange Range) Key, (LinkBlock Insert, LinkBlock Open, LinkBlock Remove) Value)? _known;

    /// <summary>How many times the place of the selection was worked out for the facts (tests; 0 before the first ask).</summary>
    public int Reads { get; private set; }

    /// <summary>
    /// The link the commands act on for a selection: for a caret the one it is in or touches (<see cref="TextEditor.LinkAt"/>), for a selection the one that holds all of it, an end at the start of the following paragraph
    /// counting as the end of the link's paragraph (<see cref="TextEditor.InOneParagraph"/>); null when there is none. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public static LinkInfo? LinkOf(TextEditor editor, TextRange selection)
    {
        var range = editor.InOneParagraph(selection);
        if (editor.LinkAt(range.Start) is not { } link)
        {
            return null;
        }

        return range.IsEmpty || (ReferenceEquals(range.End.Paragraph, link.Paragraph) && range.Start.Offset >= link.Start && range.End.Offset <= link.End) ? link : null;
    }

    /// <summary>The block of the command <paramref name="id"/> at the selection of the tab; nothing when it is offered (the operation decides when it runs).</summary>
    public LinkBlock Read(WriteTab? tab, string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (tab is null)
        {
            return default;
        }

        if (tab.Docx.IsPrefix)
        {
            return new LinkBlock(false, LinkRefusal.PrefixDocument);
        }

        if (tab.Editor is not { BlockedReason: null } session || session.Selection is not { } range)
        {
            return default;
        }

        var model = tab.Docx.Model;
        var key = (model, model.Edits.Stamp, range);
        if (_known is not { } known || !known.Key.Equals(key))
        {
            try
            {
                Reads++;
                known = (key, Of(session.Editor, range));
            }
            catch (StalePositionException)
            {
                // A selection that does not belong to the model any more has no facts; the next selection or edit reads again.
                return default;
            }

            _known = known;
        }

        return id switch
        {
            WriteCommandIds.LinkOpen => known.Value.Open,
            WriteCommandIds.LinkRemove => known.Value.Remove,
            _ => known.Value.Insert,
        };
    }

    // A link can be opened wherever it stands (also in a table of contents); it is changed or removed only where the editor changes one. Without one, a new link is judged for the selection.
    private static (LinkBlock Insert, LinkBlock Open, LinkBlock Remove) Of(TextEditor editor, TextRange selection)
    {
        if (LinkOf(editor, selection) is null)
        {
            var none = new LinkBlock(true, null);
            return (new LinkBlock(false, editor.RefusalForLink(selection)), none, none);
        }

        var change = new LinkBlock(false, editor.RefusalForExistingLink(editor.InOneParagraph(selection).Start));
        return (change, default, change);
    }
}
