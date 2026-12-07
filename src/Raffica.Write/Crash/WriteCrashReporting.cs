using Avalonia.Threading;
using Raffica.Hosting;
using Raffica.Hosting.Crash;

namespace Raffica.Write.Crash;

/// <summary>
/// The crash guard of Raffica Write: the wiring the PDF app has, over the shared <see cref="CrashReporting"/>. An uncaught exception goes to <c>crash.log</c> in the config folder
/// (time, type, message and stack, never a path and never the text of a document: the exceptions of the editor carry no document text in their messages), and one of the UI thread
/// shows one card. Only subscriptions are made when this is attached: the file and the card exist after the first exception. A measurement run attaches nothing.
/// </summary>
internal static class WriteCrashReporting
{
    /// <summary>The name of the app as the crash card says it.</summary>
    public const string ProductName = "Raffica Write";

    /// <summary>
    /// Attaches the guard, or does nothing in a measurement run (returns no subscription and no guard).
    /// </summary>
    /// <param name="options">The options of the run.</param>
    /// <param name="ui">The dispatcher of the UI thread, read by the caller on the UI thread (the callbacks of the other events run on pool threads).</param>
    /// <param name="current">The window that shows the card (the window host's current one on macOS); null when there is none.</param>
    /// <param name="exit">Ends the app; it runs on the UI thread.</param>
    /// <param name="guard">The guard, for the render thread to report to; null when nothing was attached.</param>
    public static IDisposable[] Attach(WriteOptions options, Dispatcher ui, Func<WriteWindow?> current, Action exit, out CrashGuard? guard)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(current);
        if (options.IsMeasuring)
        {
            guard = null;
            return [];
        }

        var subscriptions = CrashReporting.Attach(ui, AppFiles.ConfigDirectoryFor(options.SettingsFile), () => current()?.Dialogs, exit, ProductName, () => current(), out var made);
        guard = made;
        return subscriptions;
    }
}
