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

    /// <summary>The revisions pane. Its factory throws <see cref="NotSupportedException"/> until it exists (Task 10 of milestone 4.6a); nothing may choose it yet.</summary>
    Revisions,

    /// <summary>The comments pane. Its factory throws <see cref="NotSupportedException"/> until it exists (milestone 4.6b); nothing may choose it yet.</summary>
    Comments,
}
