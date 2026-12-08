using Raffica.Write.Commands;
using Raffica.Write.Panes;
using Raffica.Write.Settings;

namespace Raffica.Write;

/// <summary>
/// The Review commands of the window (the Changes group of the Review tab): what the ribbon, the command search and the macOS menu run, the facts that enable them and the window's own switch for the markup. Nothing exists
/// before the first question: the facts source is made when a rule first asks (the Review band, the command search or a command by id), it reads nothing for a tab without an editing session, and the Review band is built
/// like the others when it is first shown.
/// </summary>
internal sealed partial class WriteWindow
{
    private ReviewFactsSource? _review;

    /// <summary>Whether tracked changes are shown with their marks, All markup against Final (the switch of the Review tab; the layouts of every tab follow it, a document with no revision shows no difference). On at the start of every window and never saved.</summary>
    internal bool MarkupOn { get; private set; } = true;

    /// <summary>Whether the facts source of the Review commands exists (tests; false before the first question of a Review command that needs facts).</summary>
    internal bool ReviewFactsExist => _review is not null;

    /// <summary>How many times the document was scanned for the facts of the Review commands (tests; 0 before the first ask).</summary>
    internal int ReviewFactReads => _review?.Reads ?? 0;

    // The facts of the rules: the refusal of a Review command at the caret, or null. Nothing is read before the active tab has an editing session.
    private ReviewRefusal? ReadReviewFacts(string id) => (_review ??= new ReviewFactsSource()).Read(Workspace.Active, id, ActiveView?.Mode != WriteView.Writing);

    // The ribbon actions of the ten commands: the buttons run by id on the active view.
    private void AddReviewActions()
    {
        _actions[WriteCommandIds.ShowMarkup] = ToggleMarkup;
        _actions[WriteCommandIds.RevisionsPane] = ToggleRevisions;
        foreach (var id in new[] { WriteCommandIds.AcceptChange, WriteCommandIds.RejectChange, WriteCommandIds.AcceptAll, WriteCommandIds.RejectAll, WriteCommandIds.AcceptAuthor, WriteCommandIds.RejectAuthor, WriteCommandIds.NextChange, WriteCommandIds.PreviousChange })
        {
            var command = id;
            _actions[command] = () => _ = RunReviewFromUi(command);
        }
    }

    // The switch is the window's: every tab follows it (a tab shown later takes it when its view is made). A tab with a view keeps its place through the view; the layouts of a tab with no revision are not touched.
    private void ToggleMarkup()
    {
        MarkupOn = !MarkupOn;
        foreach (var tab in Workspace.Tabs)
        {
            if (ViewOf(tab) is { } view)
            {
                view.SetMarkup(MarkupOn);
            }
            else
            {
                tab.SetMarkup(MarkupOn);
            }
        }

        RefreshCommandStates();
    }

    // The ribbon, the command search and the menu run a Review command on the active view; the view takes the focus back (a ribbon button that kept it would swallow the typing).
    private bool RunReviewFromUi(string id)
    {
        if (ActiveView is not { } view)
        {
            return false;
        }

        var taken = id is WriteCommandIds.NextChange or WriteCommandIds.PreviousChange ? view.RunReviewStep(id == WriteCommandIds.NextChange) : view.RunReviewCommand(id);
        if (!view.IsFocused)
        {
            view.Focus();
        }

        return taken;
    }

    // Whether a switch of the Review tab is on: the markup, and the revisions pane in the right slot.
    private bool ReviewIsOn(string id) => id switch
    {
        WriteCommandIds.ShowMarkup => MarkupOn,
        WriteCommandIds.RevisionsPane => _rightPane == RightPane.Revisions,
        _ => false,
    };
}
