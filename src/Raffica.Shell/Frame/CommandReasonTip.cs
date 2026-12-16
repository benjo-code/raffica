using Avalonia.Controls;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The tooltip of a control that runs a <see cref="CommandDefinition"/>: it exists only while the command is disabled and then names the
/// command's reason, so an enabled control (whose label is on show) builds none.
/// </summary>
internal static class CommandReasonTip
{
    /// <summary>Takes over the enabled state of <paramref name="command"/> and shows its reason, under the heading <paramref name="title"/>, while it is disabled.</summary>
    internal static void Apply(Control control, CommandDefinition command, string title)
    {
        var enabled = command.IsEnabled;
        control.IsEnabled = enabled;
        if (enabled)
        {
            if (ToolTip.GetTip(control) is not null)
            {
                ToolTip.SetTip(control, null);
            }
        }
        else if (ToolTip.GetTip(control) is TooltipContent tip)
        {
            tip.Description = command.CurrentDisabledReason;
        }
        else
        {
            ToolTip.SetTip(control, new TooltipContent { Title = title, Description = command.CurrentDisabledReason });
            ToolTip.SetShowOnDisabled(control, true);
        }
    }
}
