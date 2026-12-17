using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Raffica.Shell.Frame;

/// <summary>The button of a switch or choice command as an automation button with the toggle pattern, so assistive technology hears whether it is on.</summary>
internal sealed class CommandToggleAutomationPeer(Button owner, Func<bool> isOn) : ControlAutomationPeer(owner), IToggleProvider
{
    public ToggleState ToggleState => isOn() ? ToggleState.On : ToggleState.Off;

    /// <summary>Runs the command as a click does.</summary>
    public void Toggle()
    {
        if (owner.IsEnabled)
        {
            owner.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    /// <summary>Tells the listeners that the command of <paramref name="button"/> turned on or off, if it has a peer.</summary>
    public static void NotifyChanged(Button button, bool on)
    {
        if (FromElement(button) is CommandToggleAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, on ? ToggleState.Off : ToggleState.On, on ? ToggleState.On : ToggleState.Off);
        }
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
}
