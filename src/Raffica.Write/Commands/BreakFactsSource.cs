using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Commands;

/// <summary>The words for the reasons a line break or a page break is refused (the reason of the disabled command, and the note after a key).</summary>
internal static class BreakWording
{
    /// <summary>The words for a refusal of the editor, in the UI language.</summary>
    public static string ReasonText(BreakRefusal refusal) => refusal switch
    {
        BreakRefusal.NotInBody => WriteStrings.ReasonBreakNotInBody,
        BreakRefusal.InTableCell => WriteStrings.ReasonBreakInTableCell,
        BreakRefusal.SingleParagraphControl => WriteStrings.ReasonBreakControl,
        BreakRefusal.InsideField => WriteStrings.ReasonBreakInsideField,
        BreakRefusal.NoLineBreakHere => WriteStrings.ReasonBreakNoLineBreak,
        BreakRefusal.PrefixDocument => WriteStrings.ReasonBreakPrefix,
        BreakRefusal.Selection => WriteStrings.ReasonBreakSelection,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
    };
}

/// <summary>
/// Why the page break command cannot run at the selection, for its rules, read lazily: nothing exists before the first question, and nothing is read for a tab without an editing session (the prefix refusal is a flag
/// of the file). The answer is remembered for the model, its edit stamp and the selection. The asks come from the refresh of the ribbon, never from the key path of typing.
/// </summary>
internal sealed class BreakFactsSource
{
    private ((WordDocument Model, EditStamp Stamp, TextRange Range) Key, BreakRefusal? Value)? _known;

    /// <summary>How many times the place of the selection was worked out for the facts (tests; 0 before the first ask).</summary>
    public int Reads { get; private set; }

    /// <summary>The refusal at the selection of the tab, or null when the command is offered (the operation decides when it runs).</summary>
    public BreakRefusal? Read(WriteTab? tab)
    {
        if (tab is null)
        {
            return null;
        }

        if (tab.Docx.IsPrefix)
        {
            return BreakRefusal.PrefixDocument;
        }

        if (tab.Editor is not { BlockedReason: null } session || session.Selection is not { } range)
        {
            return null;
        }

        var model = tab.Docx.Model;
        var key = (model, model.Edits.Stamp, range);
        if (_known is not { } known || !known.Key.Equals(key))
        {
            try
            {
                Reads++;
                known = (key, session.Editor.RefusalForPageBreak(range));
            }
            catch (StalePositionException)
            {
                // A selection that does not belong to the model any more has no facts; the next selection or edit reads again.
                return null;
            }

            _known = known;
        }

        return known.Value;
    }
}
