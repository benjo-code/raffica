using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Threading;

namespace Raffica.Write.Spelling;

/// <summary>
/// The menu of a misspelled word: up to five suggestions, then Ignore all and Add to dictionary. It opens at once with "Looking for suggestions…" in the first place and the two actions below; the suggestions are asked of
/// the checker on a pool thread (the engine may take 250 ms) and put in when they are there, so the UI thread is never blocked and the menu never waits to open. Closing the menu cancels the look-up and a late answer is ignored.
/// The menu knows no document: the owner gives the three things it can do and the word it shows; the owner checks that the word is still there when a suggestion is chosen.
/// </summary>
internal sealed class SpellMenu : IDisposable
{
    /// <summary>The most suggestions shown.</summary>
    public const int MaxSuggestions = 5;

    private readonly Func<CancellationToken, IReadOnlyList<string>> _suggest;
    private readonly Action<string> _replace;
    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _cancel = new();
    private readonly MenuItem _waiting;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _started;
    private bool _disposed;
    private bool _focusMoved;
    private int _ignoreFocused;

    /// <param name="suggest">Gives the suggestions of the word (runs on a pool thread, must stop when the token is cancelled and never throws).</param>
    /// <param name="replace">Puts a suggestion in place of the word; the owner checks first that the word is still there.</param>
    /// <param name="ignoreAll">Stops marking the word until Write is closed.</param>
    /// <param name="add">Adds the word to the user dictionary.</param>
    /// <param name="dispatcher">The dispatcher of the control the menu belongs to, read on the UI thread when the menu was made (a pool thread never reads <c>Dispatcher.UIThread</c>).</param>
    public SpellMenu(Func<CancellationToken, IReadOnlyList<string>> suggest, Action<string> replace, Action ignoreAll, Action add, Dispatcher dispatcher)
    {
        _suggest = suggest ?? throw new ArgumentNullException(nameof(suggest));
        _replace = replace ?? throw new ArgumentNullException(nameof(replace));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        ArgumentNullException.ThrowIfNull(ignoreAll);
        ArgumentNullException.ThrowIfNull(add);

        _waiting = new MenuItem { Header = WriteStrings.SpellMenuChecking, IsEnabled = false };
        Flyout = new MenuFlyout { Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = PopupAnchor.TopLeft, PlacementGravity = PopupGravity.BottomRight };
        Flyout.Items.Add(_waiting);
        Flyout.Items.Add(new Separator());
        var ignoreItem = Item(WriteStrings.CmdSpellIgnoreAll, ignoreAll);
        var addItem = Item(WriteStrings.CmdSpellAdd, add);

        // A menu opened with the keyboard starts with its one enabled item, Ignore all, focused: that is the menu's own first focus. A second focus on it (Up and Down went round) and any focus on Add is the user's (read from IsFocused: a headless and a real popup both set it, GotFocus did not fire for the items).
        ignoreItem.PropertyChanged += (_, e) => _focusMoved |= e.Property == InputElement.IsFocusedProperty && e.NewValue is true && ++_ignoreFocused > 1;
        addItem.PropertyChanged += (_, e) => _focusMoved |= e.Property == InputElement.IsFocusedProperty && e.NewValue is true;
        Flyout.Items.Add(ignoreItem);
        Flyout.Items.Add(addItem);
        Flyout.Closed += (_, _) => Dispose();
    }

    /// <summary>The flyout; it is open after <see cref="Show"/>.</summary>
    public MenuFlyout Flyout { get; }

    /// <summary>The suggestions that are shown, in order (empty until they are there).</summary>
    public IReadOnlyList<string> Shown { get; private set; } = [];

    /// <summary>Completes when the look-up is over and its answer is in the menu (or the menu was closed first).</summary>
    public Task Ready => _ready.Task;

    /// <summary>
    /// Opens the menu with its top left corner at <paramref name="anchor"/> (a point of <paramref name="target"/>, in its own coordinates) and starts the look-up. Once only.
    /// </summary>
    public void Show(Control target, Point anchor)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_started)
        {
            return;
        }

        _started = true;
        Flyout.HorizontalOffset = anchor.X;
        Flyout.VerticalOffset = anchor.Y;
        Flyout.ShowAt(target);
        var token = _cancel.Token;
        _ = Task.Run(
            () =>
            {
                IReadOnlyList<string> found;
                try
                {
                    found = token.IsCancellationRequested ? [] : _suggest(token);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    found = [];
                }

                // The dispatcher is the one the menu captured; the answer is applied on the UI thread, and only to a menu that is still open.
                _dispatcher.Post(() => Fill(found, token), DispatcherPriority.Normal);
            },
            token);
    }

    /// <summary>Closes the menu and ends the look-up.</summary>
    public void Close()
    {
        if (Flyout.IsOpen)
        {
            Flyout.Hide();
        }

        Dispose();
    }

    /// <summary>Ends the look-up (a late answer is ignored); the menu is for one use, closing it disposes it.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancel.Cancel();
        _cancel.Dispose();
        _ready.TrySetResult();
    }

    private void Fill(IReadOnlyList<string> found, CancellationToken token)
    {
        if (token.IsCancellationRequested || !Flyout.IsOpen)
        {
            _ready.TrySetResult();
            return;
        }

        var count = Math.Min(found.Count, MaxSuggestions);
        var shown = new List<string>(count);
        Flyout.Items.Remove(_waiting);
        if (count == 0)
        {
            Flyout.Items.Insert(0, new MenuItem { Header = WriteStrings.SpellMenuNoSuggestions, IsEnabled = false });
        }

        for (var i = 0; i < count; i++)
        {
            var suggestion = found[i];
            shown.Add(suggestion);
            Flyout.Items.Insert(i, Item(suggestion, () => _replace(suggestion), bold: true));
        }

        Shown = shown;

        // Enter on a menu the user has not moved in must take the first suggestion: before the answer came, the only enabled item was Ignore all, and that is not undoable.
        if (count > 0 && !_focusMoved && Flyout.Items[0] is MenuItem first)
        {
            first.Focus(NavigationMethod.Directional);
        }

        _ready.TrySetResult();
    }

    private static MenuItem Item(string header, Action run, bool bold = false)
    {
        // A header that starts with an underscore would be an access key and lose it: the words of a document go in as they are.
        var item = new MenuItem { Header = new TextBlock { Text = header, FontWeight = bold ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal } };
        Avalonia.Automation.AutomationProperties.SetName(item, header);
        item.Click += (_, _) => run();
        return item;
    }
}
