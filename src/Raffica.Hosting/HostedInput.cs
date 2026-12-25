using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Raffica.Core.Hosting;

namespace Raffica.Hosting;

/// <summary>
/// Leads the files of a macOS app to its <see cref="WindowHost"/>: those the system hands to the running app (Finder, Dock, "Open With") and those of a later launch.
/// The host decides which window gets them. The apps call it on macOS only; nothing in it asks for the system, so it is tested everywhere.
/// </summary>
internal static class HostedInput
{
    /// <summary>
    /// Subscribes to the activation events at once, so nothing is lost before the first window opens, and lets the files through at that window's first <c>Opened</c>, when the
    /// pipe of a later launch starts too. Call it on the UI thread before the window is shown.
    /// </summary>
    /// <param name="first">The window the app made at its start.</param>
    /// <param name="host">Receives the files and the "reopen" of the Dock.</param>
    /// <param name="activatable">The activation events of the system; null where it has none.</param>
    /// <param name="instance">The election of this process; null when it is an ordinary window beside a running app.</param>
    public static void Start(Window first, WindowHost host, IActivatableLifetime? activatable, SingleInstance? instance)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(host);

        FileActivationBridge? bridge = null;
        if (activatable is not null)
        {
            var source = new AvaloniaFileActivationSource(activatable);
            bridge = new FileActivationBridge(source);
            source.Reopened += host.Reopen;
        }

        void OnOpened(object? sender, EventArgs e)
        {
            first.Opened -= OnOpened;
            try
            {
                instance?.StartListening(host.OpenFiles);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Without the listener a later launch opens a process of its own.
            }

            bridge?.Attach(host.OpenFiles);
        }

        first.Opened += OnOpened;
    }
}
