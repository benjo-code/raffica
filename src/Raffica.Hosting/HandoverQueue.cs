using Avalonia;
using Avalonia.Threading;
using Raffica.Shell.Controls;

namespace Raffica.Hosting;

/// <summary>What <see cref="HandoverQueue"/> needs of the window that opens the files. Everything is called on the UI thread except where it says otherwise.</summary>
internal interface IHandoverTarget
{
    /// <summary>True while a card is open or the close questions run: a file that opened now would move the focus and the active tab under the card.</summary>
    bool IsBusy { get; }

    /// <summary>True once the close is confirmed: nothing opens here any more. Read on the thread of the pipe too.</summary>
    bool IsClosing { get; }

    /// <summary>Restores a minimized window and brings it to the front.</summary>
    void BringToFront();

    /// <summary>Opens the files. Nobody awaits the task: the target deals with whatever goes wrong.</summary>
    Task OpenAsync(IReadOnlyList<string> paths);

    /// <summary>Tells the user which files are not there; the names are already cut for display (<see cref="ShownName"/>) and limited to a few.</summary>
    void ReportMissing(IReadOnlyList<string> names);

    /// <summary>The files that are not there, by their paths as they arrived (untrusted, of any length); the same few as in <see cref="ReportMissing"/>, and told before them.</summary>
    void ForgetMissing(IReadOnlyList<string> paths)
    {
    }

    /// <summary>A path of a later launch (untrusted, of any length) cut for a card; called on the thread of the pipe.</summary>
    string ShownName(string path) => HandoverQueue.Shorten(path);

    /// <summary>A card opened or closed. Told only from the first time on that files had to wait: until then the queue does not watch the host.</summary>
    void HostChanged()
    {
    }
}

/// <summary>
/// The files that later launches hand to a running window. The paths are checked on the thread they arrive on (<see cref="Receive"/>), the UI thread only gets the answer: only existing files open,
/// the rest is reported in a few cards, and the window comes to the front. While a card is open or the close questions run, the files wait and open as soon as the host is free; a window
/// that goes away keeps what it never opened for the next one (<see cref="TakeUndelivered"/>). The dispatcher is the one of the host, captured by the constructor on the UI thread.
/// </summary>
internal sealed class HandoverQueue
{
    /// <summary>The longest name a card shows.</summary>
    internal const int MaxShownNameLength = 120;

    // A hand-over of 64 hostile paths must not become 64 cards.
    private const int MaxMissing = 3;

    private readonly IHandoverTarget _target;
    private readonly DialogHost _host;
    private readonly Dispatcher _dispatcher;
    private readonly List<string> _pending = [];
    private readonly List<string> _undelivered = [];
    private bool _watchingHost;
    private bool _drainPosted;

    public HandoverQueue(IHandoverTarget target, DialogHost host)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(host);
        _target = target;
        _host = host;
        _dispatcher = host.Dispatcher;
    }

    /// <summary>The files that wait for a card or a close question to end.</summary>
    public IReadOnlyList<string> Pending => _pending;

    /// <summary>
    /// The files of a later launch. Called on the thread of the pipe, never the UI thread: asking for a file on a dead network share can stall for a long time. Never throws.
    /// </summary>
    public void Receive(IReadOnlyList<string> paths)
    {
        try
        {
            if (_target.IsClosing)
            {
                Undeliver(paths);
                return;
            }

            var missing = new List<(string Path, string Name)>();
            var accepted = InstanceHandover.Accept(paths, path =>
            {
                if (missing.Count < MaxMissing)
                {
                    missing.Add((path, _target.ShownName(path)));
                }
            });
            _dispatcher.Post(() => Show(accepted, missing));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever a second instance sends must not take the app down.
        }
    }

    /// <summary>Opens the files that arrived while a card was open or the window was being closed, once the target is free again. Call it on the UI thread.</summary>
    public void Drain()
    {
        if (!_target.IsBusy)
        {
            OpenPending();
        }
    }

    /// <summary>The files this window was handed but will not open: the ones queued behind a card or a close question and the ones that arrived once the close was confirmed. Cleared by the call.</summary>
    public IReadOnlyList<string> TakeUndelivered()
    {
        List<string> taken;
        lock (_undelivered)
        {
            taken = [.. _pending, .. _undelivered];
            _pending.Clear();
            _undelivered.Clear();
        }

        return taken;
    }

    /// <summary>A name cut to <see cref="MaxShownNameLength"/> characters without splitting a surrogate pair (a name comes from a file, a sidecar or a hand-over: untrusted).</summary>
    internal static string Shorten(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length <= MaxShownNameLength)
        {
            return name;
        }

        var end = MaxShownNameLength;
        if (char.IsHighSurrogate(name[end - 1]) && char.IsLowSurrogate(name[end]))
        {
            end--;
        }

        return name[..end];
    }

    private void Show(IReadOnlyList<string> accepted, List<(string Path, string Name)> missing)
    {
        if (_target.IsClosing)
        {
            Undeliver(accepted);
            return;
        }

        try
        {
            // Decided before the error cards of this very hand-over open: they do not hold back the good files next to them.
            var busy = _target.IsBusy;
            if (missing.Count > 0)
            {
                _target.ForgetMissing([.. missing.Select(m => m.Path)]);
                _target.ReportMissing([.. missing.Select(m => m.Name)]);
            }

            _target.BringToFront();
            if (accepted.Count == 0)
            {
                return;
            }

            _pending.AddRange(accepted);
            if (busy)
            {
                WatchHost();
            }
            else
            {
                OpenPending();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever a second instance sends must not take the app down.
        }
    }

    private void OpenPending()
    {
        if (_pending.Count == 0 || _target.IsClosing)
        {
            return;
        }

        var files = _pending.ToList();
        _pending.Clear();
        _ = _target.OpenAsync(files);
    }

    // The queued files are opened as soon as the host is free (and no close question runs); watched once, by the host's own property.
    private void WatchHost()
    {
        if (_watchingHost)
        {
            return;
        }

        _watchingHost = true;
        _host.GetObservable(DialogHost.ActiveDialogProperty).Subscribe(new HostObserver(this));
    }

    private void OnActiveDialogChanged(Dialog? active)
    {
        _target.HostChanged();
        if (active is null)
        {
            PostDrain();
        }
    }

    // Posted: the host is still in the middle of its Close, and the queue of the cards may show the next card in the same turn (that one goes first).
    private void PostDrain()
    {
        if (_pending.Count == 0 || _drainPosted)
        {
            return;
        }

        _drainPosted = true;
        _dispatcher.Post(() =>
        {
            _drainPosted = false;
            Drain();
        }, DispatcherPriority.Background);
    }

    // Files this window will not open because it is going away: the host gives them to the next window (TakeUndelivered). Called on any thread.
    private void Undeliver(IReadOnlyList<string> paths)
    {
        lock (_undelivered)
        {
            _undelivered.AddRange(paths);
        }
    }

    private sealed class HostObserver(HandoverQueue queue) : IObserver<Dialog?>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(Dialog? value) => queue.OnActiveDialogChanged(value);
    }
}
