using Raffica.Write.Commands;
using Raffica.Write.Editing;

namespace Raffica.Write.Viewing;

/// <summary>
/// The breaks of the page view. Shift+Enter is typing like Enter (queued while a save runs); the page break is a command of the window (disabled with a reason while a save runs). Each is one
/// <see cref="EditSession.Apply"/> through <see cref="ApplyGuarded"/>, and one that the editor refuses says why through <see cref="StructureNote"/>, never silently.
/// </summary>
internal sealed partial class PageView
{
    /// <summary>Runs the page break command at the selection; true when it was taken (also when it changed nothing), false for a released view.</summary>
    internal bool RunPageBreakCommand()
    {
        if (_released)
        {
            return false;
        }

        var prefix = IsPrefixDocument;
        if (prefix)
        {
            StructureNote?.Invoke(BreakWording.ReasonText(BreakRefusal.PrefixDocument));
            return true;
        }

        if (SessionForCommand() is not { } session || session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            return true;
        }

        session.SetObjectSelection(null);
        BreakRefusal? refused = null;

        // The caret goes to the top of the next page: that page is laid out with the command, so the view can follow it.
        var result = ApplyGuarded(
            session,
            editor =>
            {
                if (session.Selection is not { } selection)
                {
                    return null;
                }

                var made = editor.InsertPageBreak(selection, prefix);
                refused = editor.LastBreakRefusal;
                return made;
            },
            newPage: true);

        if (result is null && session.BlockedReason is null)
        {
            StructureNote?.Invoke(refused is { } reason ? BreakWording.ReasonText(reason) : WriteStrings.NoteStructureFailed);
        }

        return true;
    }

    // The line break of Shift+Enter. A save queues it and says nothing, as for every refusal of a queued edit.
    private void ApplyLineBreak()
    {
        BreakRefusal? refused = null;
        ApplyKey(session => editor =>
        {
            if (session.Selection is not { } selection)
            {
                return null;
            }

            var made = editor.InsertLineBreak(selection);
            refused = editor.LastBreakRefusal;
            return made;
        });

        if (refused is { } reason && _tab.Editor is { BlockedReason: null })
        {
            StructureNote?.Invoke(BreakWording.ReasonText(reason));
        }
    }
}
