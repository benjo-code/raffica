using Avalonia.Automation;
using Avalonia.Controls;

namespace Raffica.Write.Panes;

/// <summary>
/// The one rule for a control that may be disabled: it says why. The reason is the tooltip (shown on a disabled control too, so it reaches the mouse user) and the help text (so it reaches the keyboard and
/// screen reader user); a control with no reason carries neither.
/// </summary>
internal static class DisabledReason
{
    /// <summary>Enables the control when there is no reason and disables it with the reason when there is one.</summary>
    internal static void Apply(Control control, string? why) => Apply(control, why is null, why);

    /// <summary>Sets the enabled state the caller decided on and shows <paramref name="why"/> (null for none) as the tooltip and the help text.</summary>
    internal static void Apply(Control control, bool enabled, string? why)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.IsEnabled = enabled;
        ToolTip.SetTip(control, why);

        // A disabled control shows no tooltip unless it is told to: the reason must reach the mouse user as well as the keyboard and screen reader user.
        ToolTip.SetShowOnDisabled(control, true);
        AutomationProperties.SetHelpText(control, why ?? string.Empty);
    }
}
