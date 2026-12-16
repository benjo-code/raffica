using Avalonia.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// What a <see cref="Pane"/> reads from its content to draw its header and footer: the number shown beside the pane's name and the control
/// that holds the commands of the selection. A pane whose content is not an <see cref="IPaneSheet"/> shows neither.
/// </summary>
public interface IPaneSheet
{
    /// <summary>The number shown in the header (headings, threads, changes), or null for none.</summary>
    int? Count { get; }

    /// <summary>The control shown in the footer below the rows, or null for no footer.</summary>
    Control? Footer { get; }

    /// <summary>Raised when <see cref="Count"/> or <see cref="Footer"/> changed. It is raised on the UI thread.</summary>
    event Action? SheetChanged;
}
