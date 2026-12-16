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
/// the frame hides), and moves the keyboard focus to the first control of the stop. While it runs the stop is marked
/// (<see cref="IPaneStop.IsPaneFocused"/>) and the status bar shows "Focus: stop". A pointer press anywhere and Esc end the
/// navigation. A pane or an index that closes with the focus inside hands it to the document pane, whether a navigation runs or
/// not. While a <see cref="DialogHost"/> of the window shows a dialog F6 is consumed and does nothing.
/// </summary>
public sealed class PaneFocus
{
    // The ring of a window, for the field codes of its sides (SideTarget).
    private static readonly AttachedProperty<PaneFocus?> RingProperty = AvaloniaProperty.RegisterAttached<PaneFocus, Window, PaneFocus?>("Ring");

    private readonly Window _window;
    private readonly List<IPaneStop> _stops;
    private readonly StatusBar _status;
    private int? _current;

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

        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        foreach (var stop in stops)
        {
            Watch(stop);
        }
    }

    /// <summary>Whether F6 navigation is active (a stop is marked and the status bar shows it).</summary>
    public bool IsNavigating => _current is not null;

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

        var from = _current;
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

    /// <summary>Ends the navigation: no stop is marked and the status cell is empty. The keyboard focus stays where it is.</summary>
    public void End()
    {
        if (_current is { } index)
        {
            _stops[index].IsPaneFocused = false;
        }

        _current = null;
        _status.FocusPane = null;
    }

    /// <summary>Whether a stop is in a window and visible there, with everything it stands in.</summary>
    internal static bool IsOnScreen(Control stop) => stop.IsEffectivelyVisible && TopLevel.GetTopLevel(stop) is not null;

    /// <summary>The first control below <paramref name="root"/> that Tab could reach now, or null.</summary>
    internal static InputElement? FirstFocusable(Visual root) =>
        root.GetVisualDescendants().OfType<InputElement>()
            .FirstOrDefault(e => e.Focusable && e.IsTabStop && e.IsEffectivelyVisible && e.IsEffectivelyEnabled);

    private void Watch(IPaneStop stop)
    {
        var control = (Control)stop;
        control.PropertyChanged += (_, e) =>
        {
            // A pane closes by IsOpen (which hides it), an index or the bar by IsVisible.
            if (e.Property == (stop is Pane ? Pane.IsOpenProperty : Visual.IsVisibleProperty) && e.NewValue is false)
            {
                OnStopClosed(stop);
            }
            else if (e.Property == InputElement.IsKeyboardFocusWithinProperty && e.NewValue is false && !control.IsEffectivelyVisible)
            {
                // Hiding the stop took the focus it held away. A stop that closed itself was the case above; here the frame hid it with its slot (Start).
                if (control.IsVisible)
                {
                    EndAt(stop);
                }

                HandOver();
            }
        };

        // The frame took the stop out (Start shows, the window closes): whoever did that places the focus.
        control.DetachedFromVisualTree += (_, _) => EndAt(stop);
    }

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
        stop.IsPaneFocused = true;
        _status.FocusPane = ShellStrings.FocusPane(stop.Name);
        return true;
    }

    private bool IsDialogOpen() => FrameDialogs.IsOpen(_window);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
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
        if (IsNavigating)
        {
            End();
        }
    }

    private void OnStopClosed(IPaneStop stop)
    {
        if (!IsCurrent(stop))
        {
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

    // A stop that held the focus closed outside a navigation (a click on its close button ends one): the focus it held goes to the document, without a mark. The app may place the focus
    // itself, also a little later, so this waits until that is done and acts only when the focus is still nowhere.
    private void HandOver() =>
        _window.Dispatcher.Post(
            () =>
            {
                if (_window.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } || IsDialogOpen() || DocumentIndex() is not (>= 0 and var document))
                {
                    return;
                }

                ((Pane)_stops[document]).FocusFirst(NavigationMethod.Unspecified);
            },
            DispatcherPriority.ContextIdle);

    private int DocumentIndex() => _stops.FindIndex(stop => stop is Pane { IsDocument: true } && stop.IsAvailable);
}
