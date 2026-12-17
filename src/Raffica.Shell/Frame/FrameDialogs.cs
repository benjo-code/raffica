using Avalonia.Controls;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>Whether a window currently shows a modal dialog (a <see cref="DialogHost"/> of the window is open).</summary>
internal static class FrameDialogs
{
    public static bool IsOpen(Window window) => OpenHost(window) is not null;

    /// <summary>The host that shows a dialog, or null.</summary>
    public static DialogHost? OpenHost(Window window) =>
        window.GetVisualDescendants().OfType<DialogHost>().FirstOrDefault(host => host.IsOpen);
}
