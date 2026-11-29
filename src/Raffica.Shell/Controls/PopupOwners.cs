using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace Raffica.Shell.Controls;

/// <summary>
/// The chain from an element up to the root that goes through popups: what a popup shows (the open list of a drop-down) sits in a visual tree of its own, so its visual ancestors never include the control that opened it. Its keys
/// still travel through that control, and whoever decides by "where did this key start" has to look along this chain.
/// </summary>
internal static class PopupOwners
{
    /// <summary>The element and its owners: the visual parent, and from the content of a popup on to the popup and its parents.</summary>
    public static IEnumerable<StyledElement> SelfAndOwners(object? element)
    {
        for (var node = element as StyledElement; node is not null; node = Owner(node))
        {
            yield return node;
        }
    }

    // The logical parent is followed only out of a popup. Everywhere else the walk is the visual tree: the root of a window has a logical parent below it in that tree, and following it would go round for ever.
    private static StyledElement? Owner(StyledElement node)
    {
        if (node.Parent is Popup popup)
        {
            return popup;
        }

        return node is Visual visual && visual.GetVisualParent() is StyledElement parent ? parent : (node as Popup)?.Parent;
    }
}
