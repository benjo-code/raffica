using Avalonia.Controls;
using Avalonia.Threading;

namespace Raffica.Hosting.Crash;

/// <summary>
/// The wiring of the crash guard that both apps share: an uncaught exception goes to <c>crash.log</c>, one of the UI thread also shows the crash card in the
/// dialog queue of the current window. The dispatcher is captured by the caller on the UI thread, because the callbacks of the other events run on pool threads
/// and the guard never reads a dispatcher itself. Attaching only subscribes: the log file and the card exist after the first exception.
/// </summary>
internal static class CrashReporting
{
    /// <summary>Attaches a guard for an app.</summary>
    /// <param name="ui">The dispatcher of the UI thread (read on the UI thread by the caller).</param>
    /// <param name="logDirectory">The config folder that holds <c>crash.log</c>.</param>
    /// <param name="current">The dialog queue of the window that shows the card; null (no window, macOS after the last one closed) shows none and the guard is told the card is closed.</param>
    /// <param name="exit">Ends the app (the guard asks for it when exceptions come in a loop); it runs on the UI thread.</param>
    /// <param name="productName">The name of the app as the card says it.</param>
    /// <param name="currentWindow">The window behind <paramref name="current"/>; given, the guard is told the card is closed when that window closes before the card did.</param>
    /// <returns>The subscriptions; dispose them to detach.</returns>
    public static IDisposable[] Attach(Dispatcher ui, string logDirectory, Func<DialogQueue?> current, Action exit, string productName, Func<Window?>? currentWindow = null) =>
        Attach(ui, logDirectory, current, exit, productName, currentWindow, out _);

    /// <summary>Like <see cref="Attach(Dispatcher, string, Func{DialogQueue?}, Action, string, Func{Window?}?)"/> and hands out the guard (the render thread reports to it through <see cref="CrashGuard.OnBackgroundException"/>).</summary>
    public static IDisposable[] Attach(Dispatcher ui, string logDirectory, Func<DialogQueue?> current, Action exit, string productName, Func<Window?>? currentWindow, out CrashGuard guard)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentException.ThrowIfNullOrEmpty(logDirectory);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(exit);
        ArgumentException.ThrowIfNullOrEmpty(productName);

        CrashGuard? made = null;
        made = new CrashGuard(
            logDirectory,
            TimeProvider.System,
            _ => ui.Post(() =>
            {
                try
                {
                    if (current() is { } queue)
                    {
                        ShowCard(queue, currentWindow?.Invoke(), productName, logDirectory, openFolder: null, closed: () => made!.CardClosed());
                    }
                    else
                    {
                        made!.CardClosed();
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // The card could not even be queued: the next exception may try again.
                    made!.CardClosed();
                }
            }),
            () => ui.Post(exit));
        guard = made;
        return [CrashGuardHost.AttachUi(made, ui), CrashGuardHost.AttachProcess(made)];
    }

    /// <summary>The card of the crash guard (an unexpected error was logged): what to do, and a button for the folder of the log. Call it on the UI thread.</summary>
    /// <param name="queue">The dialog queue the card joins (it waits behind a card that is open).</param>
    /// <param name="owner">The window of the queue; when it closes before the card is gone, <paramref name="closed"/> runs at once. Null: the card's own end only.</param>
    /// <param name="productName">The name of the app as the card says it.</param>
    /// <param name="logDirectory">The folder of <c>crash.log</c>; the button hands over only this directory.</param>
    /// <param name="openFolder">Opens a folder; null takes <see cref="FolderLauncher.Open"/>.</param>
    /// <param name="closed">Called (on any thread) once when the card is gone (dismissed, or it could not be shown or the window closed): the crash guard shows the next card only then.</param>
    public static void ShowCard(DialogQueue queue, Window? owner, string productName, string logDirectory, Action<string>? openFolder, Action? closed)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentException.ThrowIfNullOrEmpty(productName);
        ArgumentException.ThrowIfNullOrEmpty(logDirectory);
        var open = openFolder ?? FolderLauncher.Open;
        var shown = queue.ShowAsync<bool>(done => CrashCard.Create(productName, () => open(logDirectory), () => done(true)));

        // The callback runs once: when the card is gone, or when the window closes first (the card is then shown or queued behind another one and never finishes),
        // so the crash guard never waits for a card that cannot come back.
        var called = 0;
        void Done()
        {
            if (closed is not null && Interlocked.Exchange(ref called, 1) == 0)
            {
                closed();
            }
        }

        if (owner is not null)
        {
            owner.Closed += (_, _) => Done();
        }

        _ = shown.ContinueWith(_ => Done(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
