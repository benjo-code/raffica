using Avalonia.Automation;
using Avalonia.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The one rule for a control that may be disabled: it says why. The reason is the tooltip (shown on a disabled control too, so it reaches the mouse user) and the help text (so it reaches the keyboard and
/// screen reader user); a control with no reason carries neither, except that one with an icon alone keeps its name as the tooltip.
/// </summary>
public static class DisabledReason
{
    /// <summary>Enables the control when there is no reason and disables it with the reason when there is one.</summary>
    public static void Apply(Control control, string? why) => Apply(control, why is null, why);

    /// <summary>Sets the enabled state the caller decided on and shows <paramref name="why"/> (null for none) as the tooltip and the help text.</summary>
    public static void Apply(Control control, bool enabled, string? why) => Apply(control, enabled, why, null);

    /// <summary>As <see cref="Apply(Control, string?)"/> for a button with an icon alone: while nothing stands in the way its tooltip is <paramref name="name"/>.</summary>
    public static void ApplyToIcon(Control control, string name, string? why) => Apply(control, why is null, why, name);

    /// <summary>As <see cref="ApplyToIcon(Control, string, string?)"/> with the name, the state and the reason of <paramref name="command"/>.</summary>
    public static void ApplyToIcon(Control control, CommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Apply(control, command.IsEnabled, command.CurrentDisabledReason, command.Name);
    }

    private static void Apply(Control control, bool enabled, string? why, string? name)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.IsEnabled = enabled;
        ToolTip.SetTip(control, why ?? name);

        // A disabled control shows no tooltip unless it is told to: the reason must reach the mouse user as well as the keyboard and screen reader user.
        ToolTip.SetShowOnDisabled(control, true);
        AutomationProperties.SetHelpText(control, why ?? string.Empty);
    }
}
