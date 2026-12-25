using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// Makes the element of a live region known to UI Automation on Windows before its text changes. Avalonia passes the changes of a peer on only when the peer has a node, and it makes the node when
/// a reader asks for the element. Narrator asks for the element with the focus and what is around it, never for a hidden or distant text, so it said nothing of a live region. Avalonia has
/// no public way to make the node, so its own method is called; <c>ReaderNodeTests</c> fails when an update of Avalonia moves it. A notification of the window
/// (<c>UiaRaiseNotificationEvent</c> with the provider of the window handle) was tried first: Narrator ignores it.
/// </summary>
internal static partial class ReaderNode
{
    private const string NodeType = "Avalonia.Win32.Automation.AutomationNode, Avalonia.Win32.Automation";

    /// <summary>Makes the peer and the node of the control when a reader listens; called on the UI thread before each change is raised, and cheap when both exist.</summary>
    public static void Ensure(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (OperatingSystem.IsWindows() && UiaClientsAreListening())
        {
            Make(ControlAutomationPeer.CreatePeerForElement(control));
        }
    }

    /// <summary>Makes the node of the peer, or gives the one it has; false when this version of Avalonia has no such method (the text is then heard only by a reader that asks by itself).</summary>
    internal static bool Make(AutomationPeer peer)
    {
        try
        {
            return GetOrCreate(null, peer) is not null;
        }
        catch (Exception error) when (error is MissingMethodException or TypeLoadException or FileNotFoundException)
        {
            return false;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "GetOrCreate")]
    [return: UnsafeAccessorType(NodeType)]
    private static extern object? GetOrCreate([UnsafeAccessorType(NodeType)] object? node, AutomationPeer? peer);

    [LibraryImport("uiautomationcore.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UiaClientsAreListening();
}
