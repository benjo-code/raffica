using Avalonia.Automation;
using Avalonia.Controls;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The one rule for a control that may be disabled: it says why. The reason is the tooltip (shown on a disabled control too, so it reaches the mouse user) and the help text (so it reaches the keyboard and
/// screen reader user); a control with no reason carries neither, except that one with an icon alone keeps its name as the tooltip.
/// The parts of the frame that run a command (a side tab, the close button of a pane, the zoom menu) show the reason below a heading (<see cref="ApplyTitled"/>), the controls of a pane and its footer
/// show it alone. <see cref="StatusItem"/> follows the same rule itself, because its tooltip stands in for one the app has set.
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

    /// <summary>
    /// Takes over the enabled state of <paramref name="command"/>; while it is disabled the tooltip is its reason below the heading <paramref name="title"/>. An enabled control, whose label is on show, has no
    /// tooltip (none is built); one without a label asks for <paramref name="nameWhenEnabled"/> and keeps the heading.
    /// </summary>
    internal static void ApplyTitled(Control control, CommandDefinition command, string title, bool nameWhenEnabled = false)
    {
        var enabled = command.IsEnabled;
        var why = enabled ? null : command.CurrentDisabledReason;
        control.IsEnabled = enabled;
        AutomationProperties.SetHelpText(control, why ?? string.Empty);
        if (enabled && !nameWhenEnabled)
        {
            ToolTip.SetTip(control, null);
        }
        else if (ToolTip.GetTip(control) is TooltipContent tip)
        {
            tip.Title = title;
            tip.Description = why;
        }
        else
        {
            ToolTip.SetTip(control, new TooltipContent { Title = title, Description = why });
            ToolTip.SetShowOnDisabled(control, true);
        }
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
