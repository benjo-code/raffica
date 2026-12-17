using Avalonia.Input;
using Raffica.Shell.Frame;

namespace Raffica.Write.Panes;

/// <summary>A pane of one tab that can fill the right slot of the window (the formatting, Sections, revisions and comments panes share it, one at a time). It says what the slot shows around it: the count in the header and the footer (<see cref="IPaneSheet"/>). A pane goes when its tab closes: it is disposed then.</summary>
internal interface IRightSlotPane : IPaneSheet, IDisposable
{
    /// <summary>The pane left the screen: it lets go of the session and the layout and drops a waiting refresh.</summary>
    void Hidden();

    /// <summary>The pane is on screen again: it follows the session again and shows the state now.</summary>
    void Shown();

    /// <summary>Puts the keyboard focus on the first control of the pane that can take it; <paramref name="method"/> is how the user acted (only the keyboard shows a ring).</summary>
    void FocusContent(NavigationMethod method = NavigationMethod.Tab);

    /// <summary>Asks for a refresh once typing and selecting pause.</summary>
    void RequestRefresh();

    /// <summary>Reads the rules of the buttons again (cheap); the state shown waits for <see cref="RequestRefresh"/>.</summary>
    void RefreshButtons();
}
