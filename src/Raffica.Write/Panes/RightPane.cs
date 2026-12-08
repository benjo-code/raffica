namespace Raffica.Write.Panes;

/// <summary>
/// Which pane fills the right slot of the window. The slot holds one pane at a time; the choice is the window's, and a closed tab forgets its panes.
/// </summary>
internal enum RightPane
{
    /// <summary>The slot is closed.</summary>
    None,

    /// <summary>The formatting pane.</summary>
    Formatting,

    /// <summary>The Sections pane.</summary>
    Sections,

    /// <summary>The revisions pane (the tracked changes of the document).</summary>
    Revisions,

    /// <summary>The comments pane. It is not registered in <c>WriteWindow.BuildRightPanes</c> until milestone 4.6b, so <c>WriteWindow.ShowRightPane</c> throws <see cref="NotSupportedException"/> for it; nothing may choose it yet.</summary>
    Comments,
}
