using Raffica.Write.Documents;
using Raffica.Write.Panes;
using Raffica.Write.Settings;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The revisions pane of the window. It fills the same right slot as the formatting and the Sections pane (one at a time: opening one closes the other), made on first use for each tab and kept until the tab closes;
/// nothing of it (no source, no pane, no timer, no read) exists before the user asks for it.
/// </summary>
internal sealed partial class WriteWindow
{
    private readonly Dictionary<WriteTab, RevisionsPane> _revisionsPanes = [];

    /// <summary>Whether the revisions pane is on (the user asked for it and a document is open).</summary>
    internal bool IsRevisionsOpen => _rightPane == RightPane.Revisions && _formattingHost is { IsOpen: true };

    /// <summary>The revisions pane of a tab, or null while none was made (tests).</summary>
    internal RevisionsPane? RevisionsOf(WriteTab tab) => _revisionsPanes.GetValueOrDefault(tab);

    // The command of the pane: a switch. Opening it puts the focus in the pane (and closes the pane that had the slot); closing it gives the focus back to the document.
    private void ToggleRevisions() => ToggleRightPane(RightPane.Revisions);

    private RevisionsPane RevisionsPaneOf(WriteTab tab)
    {
        if (!_revisionsPanes.TryGetValue(tab, out var pane))
        {
            var actions = new RevisionsPaneActions(
                () => PageView.SectionBlockedReason(tab),
                action => ViewOf(tab)?.RunRevisionRow(action) ?? false,
                row => ViewOf(tab)?.GoToRevisionRow(row) ?? false,
                forward => ViewOf(tab)?.RunReviewStep(forward) ?? false,
                () => ViewOf(tab)?.Mode != WriteView.Writing,
                text =>
                {
                    if (ViewOf(tab) is { } view)
                    {
                        ShowStructureNote(view, text);
                    }
                });
            pane = new RevisionsPane(tab, actions);
            _revisionsPanes[tab] = pane;
        }

        return pane;
    }

    // A tab closed: its pane goes with it.
    private void ForgetRevisions(WriteTab tab)
    {
        if (_revisionsPanes.Remove(tab, out var pane))
        {
            pane.Dispose();
        }
    }
}
