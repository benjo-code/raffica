namespace Raffica.Shell.Frame;

/// <summary>
/// A tile of the "New" section of Start (B1 spec 5, item 10): the label under the page preview and the command the tile runs. The hint under the label is the
/// command's <see cref="CommandDefinition.Shortcut"/> (Ctrl+N for a blank document); its enabled state and reason are the command's.
/// </summary>
public sealed record StartTile(string Label, CommandDefinition Command);
