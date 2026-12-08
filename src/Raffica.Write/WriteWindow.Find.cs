using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Raffica.Write.Find;
using Raffica.Write.Viewing;

namespace Raffica.Write;

/// <summary>
/// The find commands of the View tab (Find, Find and replace, Find next, Find previous) and the find bar of each tab: a row above the page view of the tab, never the notification slot. Nothing exists before the first
/// use of one of the commands.
/// </summary>
internal sealed partial class WriteWindow
{
    // The search of each tab that used one.
    private Dictionary<WriteTab, FindController>? _finds;

    /// <summary>How many tabs got a search (tests; 0 before the first use).</summary>
    internal int FindControllersMade { get; private set; }

    /// <summary>The search of the active tab; null when it never used one.</summary>
    internal FindController? ActiveFind => Workspace.Active is { } tab && _finds is not null && _finds.TryGetValue(tab, out var found) ? found : null;

    private void AddFindActions()
    {
        _actions[WriteCommandIds.FindOpen] = () => FindFor()?.Open(replace: false);
        _actions[WriteCommandIds.FindReplace] = () => FindFor()?.Open(replace: true);
        _actions[WriteCommandIds.FindNext] = () => FindFor()?.Next();
        _actions[WriteCommandIds.FindPrevious] = () => FindFor()?.Previous();
    }

    // The search of the active tab, made on its first use: its bar comes into the tab's area, above the page view.
    private FindController? FindFor()
    {
        if (Workspace.Active is not { } tab || ActiveView is not { } view)
        {
            return null;
        }

        _finds ??= [];
        if (_finds.TryGetValue(tab, out var found))
        {
            return found;
        }

        var controller = new FindController(tab, view);
        FindControllersMade++;
        DockPanel.SetDock(controller.Bar, Dock.Top);
        DocumentContentOf(view).Children.Insert(0, controller.Bar);
        _finds[tab] = controller;
        UpdateLayout();
        return controller;
    }

    // What the document slot shows for a tab: the area of its page view, made with the first showing. The view stands in it from the start and never moves: a view moved into another parent keeps its old place in the
    // automation tree (Avalonia), and the walk of a screen reader then ends in an error.
    private static DockPanel DocumentContentOf(Control view) => view.Parent as DockPanel ?? new DockPanel { LastChildFill = true, Children = { view } };

    // Only the search of the shown tab runs.
    private void FollowActiveFind()
    {
        if (_finds is null)
        {
            return;
        }

        foreach (var (tab, found) in _finds)
        {
            if (ReferenceEquals(tab, Workspace.Active))
            {
                found.Activate();
            }
            else
            {
                found.Deactivate();
            }
        }
    }

    private void ForgetFind(WriteTab tab)
    {
        if (_finds is not null && _finds.Remove(tab, out var found))
        {
            found.Dispose();
        }
    }

    // Whether the focus is inside the find bar of the active tab: its keys are its own.
    private bool InFindBar(IInputElement? focused) =>
        ActiveFind is { } find && focused is Avalonia.Visual visual && (ReferenceEquals(visual, find.Bar) || find.Bar.IsVisualAncestorOf(visual));

    // A find key the rules refuse says why, as the other keys of the page do.
    private void SayWhyFindIsRefused(string id)
    {
        if (WriteCommandIds.IsFind(id) && !_rules.Allows(id) && _rules.ReasonFor(id) is { } reason && ActiveView is { } view)
        {
            ShowStructureNote(view, reason);
        }
    }
}
