using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Shell.Frame;

/// <summary>
/// F6 and Shift+F6 navigation of one window. The ring runs through the stops in the order given (left index, left pane, document,
/// right pane, right index, status bar), skips the ones that are not available (a closed pane, an index with no tabs, whatever
/// the frame hides), and moves the keyboard focus to the first control of the stop. It goes on from the stop that has the keyboard, or from
/// the one that was clicked last when the click took no focus. While it runs the stop is marked
/// (<see cref="IPaneStop.IsPaneFocused"/>) and the status bar shows "Focus: stop". A pointer press anywhere and Esc end the
/// navigation. A stop that loses its focused control (it closes, its content or its tabs are replaced, the control is disabled)
/// hands the focus on, whether a navigation runs or not: an index to another of its tabs, else to the document pane, unless the app
/// places the focus itself. A control that is usable again by then (disabled and enabled in one turn) gets the focus back. While a
/// <see cref="DialogHost"/> of the window shows a dialog F6 is consumed and does nothing. It also knows how the user acted last in the window (<see cref="LastInput"/>).
/// </summary>
public sealed class PaneFocus
{
    // The ring of a window, for the field codes of its sides (SideTarget).
    private static readonly AttachedProperty<PaneFocus?> RingProperty = AvaloniaProperty.RegisterAttached<PaneFocus, Window, PaneFocus?>("Ring");

    private readonly Window _window;
    private readonly List<IPaneStop> _stops;
    private readonly StatusBar _status;
    private int? _current;

    // The stop the pointer was pressed in last, until a focus or a key says more about where the user is.
    private IPaneStop? _pressed;

    // The control that had the focus last of all in a stop, and its stop.
    private InputElement? _holder;
    private IPaneStop? _holderStop;

    // How the holder got the focus (its ring shows only for the keyboard), and whether it lost it because it could no longer take it.
    private NavigationMethod _holderMethod;
    private bool _holderDropped;
    private bool _checkQueued;

    // The host whose dialog holds back the check.
    private DialogHost? _dialog;

    /// <summary>Starts the navigation of <paramref name="window"/> over <paramref name="stops"/>, in their order; <paramref name="status"/> names the stop that has the focus (and is usually the last stop itself).</summary>
    public PaneFocus(Window window, IReadOnlyList<IPaneStop> stops, StatusBar status)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(stops);
        ArgumentNullException.ThrowIfNull(status);
        _window = window;
        _stops = [.. stops];
        _status = status;
        window.SetValue(RingProperty, this);

        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.Activated += (_, _) => OnActivated();
        foreach (var stop in stops)
        {
            Watch(stop);
        }
    }

    /// <summary>Whether F6 navigation is active (a stop is marked and the status bar shows it).</summary>
    public bool IsNavigating => _current is not null;

    /// <summary>
    /// How the user acted last in the window: <see cref="NavigationMethod.Pointer"/> after a press of the pointer, else <see cref="NavigationMethod.Tab"/>. A focus that a command moves (into the pane it opened) goes
    /// the same way, so it shows the ring of the keyboard only to who works with the keyboard.
    /// </summary>
    public NavigationMethod LastInput { get; private set; } = NavigationMethod.Tab;

    /// <summary>
    /// The field code of one side of the window (6 on the left, 7 on the right): it focuses <paramref name="pane"/> while that is open (and has something to focus)
    /// and <paramref name="index"/> otherwise, as F6 would in the ring of the window. The part it goes to carries <paramref name="code"/> for the badge, so the app
    /// does not set it.
    /// </summary>
    public static FieldCodeTarget SideTarget(string code, Pane pane, SideIndex index)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(pane);
        ArgumentNullException.ThrowIfNull(index);
        FieldCodeBadge.SetCode(pane, code);
        MarkIndex();
        pane.PropertyChanged += (_, e) =>
        {
            if (e.Property == Pane.IsOpenProperty)
            {
                MarkIndex();
            }
        };
        return new FieldCodeTarget(code, () => _ = FocusStop(pane) || FocusStop(index));

        void MarkIndex() => FieldCodeBadge.SetCode(index, pane.IsOpen ? null : code);

        static bool FocusStop(IPaneStop stop) =>
            stop.IsAvailable && ((TopLevel.GetTopLevel((Visual)stop) as Window)?.GetValue(RingProperty) is { } ring ? ring.Focus(stop) : stop.FocusFirst());
    }

    /// <summary>
    /// Adds a stop to the ring at <paramref name="index"/> (an app that makes a pane only when it is first needed). A running navigation ends first, because its position in the ring would shift.
    /// </summary>
    public void Insert(int index, IPaneStop stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        End();
        _stops.Insert(Math.Clamp(index, 0, _stops.Count), stop);
        Watch(stop);
    }

    /// <summary>
    /// Moves to the next stop (the previous one when <paramref name="backwards"/>) and focuses its first control.
    /// Returns false while a dialog is open or when no stop can take the focus.
    /// </summary>
    public bool Move(bool backwards)
    {
        if (IsDialogOpen())
        {
            return false;
        }

        var from = Start();
        for (var attempts = 0; attempts < _stops.Count; attempts++)
        {
            var next = backwards ? PaneRing.Previous(_stops, from) : PaneRing.Next(_stops, from);
            if (next is null)
            {
                return false;
            }

            if (FocusStop(next.Value))
            {
                return true;
            }

            // A stop with nothing to focus is passed over; the walk continues from it.
            from = next;
        }

        return false;
    }

    /// <summary>
    /// Moves the focus into <paramref name="stop"/> (as F6 would) and marks it. Returns false while a dialog is open, for a stop of
    /// another ring, or when the stop has nothing to focus.
    /// </summary>
    public bool Focus(IPaneStop stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        var index = _stops.IndexOf(stop);
        return index >= 0 && !IsDialogOpen() && FocusStop(index);
    }

    /// <summary>
    /// The app moves the keyboard focus to <paramref name="stop"/> itself (a pane it opened, the document after a pane closed): a running navigation goes there with it, or ends when the stop has
    /// nothing to focus, so the status bar never names the stop the focus has left. Does nothing while no navigation runs.
    /// </summary>
    public void Follow(IPaneStop stop)
    {
        ArgumentNullException.ThrowIfNull(stop);
        if (IsNavigating && !Focus(stop))
        {
            End();
        }
    }

    /// <summary>Ends the navigation: no stop is marked and the status bar names none. The keyboard focus stays where it is.</summary>
    public void End()
    {
        if (_current is { } index)
        {
            _stops[index].IsPaneFocused = false;
        }

        _current = null;
        _status.FocusPane = null;
    }

    /// <summary>Whether a stop or a control is in a window and visible there, with everything it stands in.</summary>
    internal static bool IsOnScreen(Visual stop) => stop.IsEffectivelyVisible && TopLevel.GetTopLevel(stop) is not null;

    /// <summary>The first control below <paramref name="root"/> that Tab could reach now, or null.</summary>
    internal static InputElement? FirstFocusable(Visual root) =>
        root.GetVisualDescendants().OfType<InputElement>()
            .FirstOrDefault(e => e.Focusable && e.IsTabStop && e.IsEffectivelyVisible && e.IsEffectivelyEnabled);

    private void Watch(IPaneStop stop)
    {
        var control = (Control)stop;
        control.AddHandler(
            InputElement.GotFocusEvent,
            (_, e) =>
            {
                // A popup of the stop raises its events here too; it is not the place the focus comes back to.
                if (e.Source is InputElement source && Contains(stop, source))
                {
                    _holder = source;
                    _holderStop = stop;
                    _holderMethod = e.NavigationMethod;
                    _holderDropped = false;
                    _pressed = null;
                }
            },
            handledEventsToo: true);
        control.PropertyChanged += (_, e) =>
        {
            // A pane closes by IsOpen (which hides it), an index or the bar by IsVisible.
            if (e.Property == (stop is Pane ? Pane.IsOpenProperty : Visual.IsVisibleProperty) && e.NewValue is false)
            {
                OnStopClosed(stop);
            }
            else if (e.Property == InputElement.IsKeyboardFocusWithinProperty && e.NewValue is false)
            {
                // The frame hid the stop with its slot (Start): the navigation is over. A stop that closed itself is the case above.
                if (control.IsVisible && !control.IsEffectivelyVisible)
                {
                    EndAt(stop);
                }

                _holderDropped |= _holder is { } holder && !CanTakeFocus(holder);
                QueueCheck();
            }
        };

        // The frame dropped the stop (Start shows, the window closes): the navigation is over. A focus it held is checked like any other that was lost: it goes to the document
        // unless the app places it.
        control.DetachedFromVisualTree += (_, _) => EndAt(stop);
    }

    // Where the walk starts: the stop of the last press, else the one that has the keyboard, else the one it went to last (the keyboard is in no stop, or nowhere).
    private int? Start()
    {
        if ((_pressed ?? (Focused() is { } focused ? StopOf(focused) : null)) is { } stop)
        {
            return _stops.IndexOf(stop);
        }

        return _current;
    }

    private IPaneStop? StopOf(Visual part) => _stops.Find(stop => Contains(stop, part));

    private bool IsCurrent(IPaneStop stop) => _current is { } index && ReferenceEquals(_stops[index], stop);

    private void EndAt(IPaneStop stop)
    {
        if (IsCurrent(stop))
        {
            End();
        }
    }

    private bool FocusStop(int index)
    {
        var stop = _stops[index];
        if (!stop.FocusFirst())
        {
            return false;
        }

        if (_current is { } previous && previous != index)
        {
            _stops[previous].IsPaneFocused = false;
        }

        _current = index;
        _pressed = null;
        stop.IsPaneFocused = true;
        _status.FocusPane = ShellStrings.FocusPane(stop.Name);
        return true;
    }

    private bool IsDialogOpen() => FrameDialogs.IsOpen(_window);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // The key tips take their keys before this handler sees them: they count as well.
        LastInput = NavigationMethod.Tab;
        if (e.Key is not (Key.F6 or Key.LeftShift or Key.RightShift))
        {
            _pressed = null;
        }

        if (e.Handled)
        {
            return;
        }

        if (e.Key == Key.F6 && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0)
        {
            e.Handled = true;
            Move((e.KeyModifiers & KeyModifiers.Shift) != 0);
        }
        else if (e.Key == Key.Escape && IsNavigating)
        {
            End();
        }
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        LastInput = NavigationMethod.Pointer;
        _pressed = e.Source is Visual source ? StopOf(source) : null;
        if (IsNavigating)
        {
            End();
        }
    }

    private void OnStopClosed(IPaneStop stop)
    {
        QueueCheck();
        if (!IsCurrent(stop))
        {
            return;
        }

        // A dialog keeps the focus, and so does another part that the app moved it to; only the mark goes.
        if (IsDialogOpen() || (Focused() is { } focused && !Contains(stop, focused)))
        {
            End();
            return;
        }

        // The stop that held the focus is gone: the navigation goes on at the document pane (else at whatever the ring offers).
        stop.IsPaneFocused = false;
        _current = null;
        var document = DocumentIndex();
        if (document >= 0 && FocusStop(document))
        {
            return;
        }

        if (!Move(backwards: false))
        {
            End();
        }
    }

    // A stop lost the focus or closed. The app may place the focus itself, also a little later, so the check waits until that is done.
    private void QueueCheck()
    {
        if (_checkQueued)
        {
            return;
        }

        _checkQueued = true;
        _window.Dispatcher.Post(
            () =>
            {
                _checkQueued = false;
                CheckFocus();
            },
            DispatcherPriority.ContextIdle);
    }

    // Finds the focus a new place when the control of a stop that held it last can no longer take it (closed, removed, disabled) and nothing else has it. A control that still can
    // gets it back when it could not for a moment; else it is left alone: the window lost the keyboard, or a popup is open, and the control gets the focus back from there.
    private void CheckFocus()
    {
        if (_holder is not { } holder || _holderStop is not { } stop)
        {
            return;
        }

        if (FrameDialogs.OpenHost(_window) is { } host)
        {
            CheckWhenClosed(host);
            return;
        }

        if (CanTakeFocus(holder))
        {
            // A popup that has the focus counts as well: it shares the focus manager of its window.
            if (_holderDropped && _window.IsActive)
            {
                _holderDropped = false;
                if (Focused() is null)
                {
                    holder.Focus(_holderMethod);
                }
            }

            return;
        }

        _holder = null;
        _holderStop = null;
        if (Focused() is not null)
        {
            return;
        }

        // Another tab of the same index, else the document. A navigation goes on there; without one the part gets no mark.
        var marked = IsCurrent(stop);
        if (!marked)
        {
            End();
        }

        if (!(stop is SideIndex && stop.IsAvailable && Place(_stops.IndexOf(stop), marked)) && !(DocumentIndex() is >= 0 and var document && Place(document, marked)))
        {
            End();
        }
    }

    // A window in the background gets no focus back; what was left open then is done now.
    private void OnActivated()
    {
        if (_holderDropped)
        {
            QueueCheck();
        }
    }

    private static bool CanTakeFocus(InputElement control) => IsOnScreen(control) && control is { Focusable: true, IsEffectivelyEnabled: true };

    private bool Place(int index, bool marked) =>
        marked
            ? FocusStop(index)
            : _stops[index] switch
            {
                Pane pane => pane.FocusFirst(NavigationMethod.Unspecified),
                SideIndex side => side.FocusFirst(NavigationMethod.Unspecified),
                var stop => stop.FocusFirst(),
            };

    // The dialog hands the focus back to the control that had it, and to nothing when that one is gone meanwhile.
    private void CheckWhenClosed(DialogHost host)
    {
        if (ReferenceEquals(_dialog, host))
        {
            return;
        }

        _dialog = host;
        host.PropertyChanged += OnDialogChanged;
    }

    private void OnDialogChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == DialogHost.ActiveDialogProperty && e.NewValue is null && sender is DialogHost host)
        {
            host.PropertyChanged -= OnDialogChanged;
            _dialog = null;
            QueueCheck();
        }
    }

    private Visual? Focused() => _window.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } focused ? focused : null;

    private static bool Contains(IPaneStop stop, Visual part) => ReferenceEquals(stop, part) || ((Visual)stop).IsVisualAncestorOf(part);

    private int DocumentIndex() => _stops.FindIndex(stop => stop is Pane { IsDocument: true } && stop.IsAvailable);
}
