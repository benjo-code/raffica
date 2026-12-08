using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>The page break of the Insert tab: the command of the ribbon, the command search and the macOS menu, the key Ctrl+Enter (Cmd+Return on the Mac) and the facts that enable it. Nothing exists before the first question.</summary>
internal sealed partial class WriteWindow
{
    private BreakFactsSource? _breakFacts;

    /// <summary>How many times the place of the selection was worked out for the facts of the page break (tests; 0 before the first ask).</summary>
    internal int BreakFactReads => _breakFacts?.Reads ?? 0;

    private BreakRefusal? ReadBreakFacts() => (_breakFacts ??= new BreakFactsSource()).Read(Workspace.Active);

    private void AddBreakActions() => _actions[WriteCommandIds.PageBreak] = () => _ = RunPageBreakFromUi();

    // The ribbon, the command search and the menu run the command on the active view; the view takes the focus back (a ribbon button that kept it would swallow the typing).
    private bool RunPageBreakFromUi()
    {
        if (ActiveView is not { } view)
        {
            return false;
        }

        var taken = view.RunPageBreakCommand();
        if (!view.IsFocused)
        {
            view.Focus();
        }

        return taken;
    }

    // The key of the page view: always claimed; where the rules refuse the command, the key says why.
    private bool RunPageBreakKey(PageView view)
    {
        if (!_rules.Allows(WriteCommandIds.PageBreak))
        {
            if (_rules.ReasonFor(WriteCommandIds.PageBreak) is { } reason)
            {
                ShowStructureNote(view, reason);
            }

            return true;
        }

        return view.RunPageBreakCommand();
    }
}
