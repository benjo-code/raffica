using Avalonia.Automation;
using Avalonia.Controls;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The corner arrow of a ribbon group (B1 spec 5, item 4; call 9 of milestone 1.3.2): an 18 px button at the right end of the group's name row
/// that runs <see cref="RibbonGroupDefinition.Launcher"/>, a command of the ribbon that opens the pane or card holding the rest of the group. It has
/// no code of its own: it takes the command's name as automation name and tooltip, is enabled exactly when the command is (the tooltip then names
/// the reason) and a click runs the command as the ribbon runs any other. The full band only; the compact band has none.
/// </summary>
internal sealed class RibbonLauncher : Button
{
    public RibbonLauncher(CommandDefinition command, Action<CommandDefinition> invoked)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(invoked);
        Target = command;
        Classes.Add("ribbon-launcher");
        Content = RibbonButton.CreateIcon("Raffica.Icon.MoveUpRight", 16);
        AutomationProperties.SetName(this, command.Name);
        ToolTip.SetTip(this, new TooltipContent { Title = command.Name, Shortcut = command.Shortcut, Description = command.Description });
        ToolTip.SetShowOnDisabled(this, true);
        Click += (_, _) => invoked(command);
        RefreshState();
    }

    /// <summary>The command the arrow runs.</summary>
    public CommandDefinition Target { get; }

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>Takes over the enabled state of the command; while it is disabled the tooltip names the reason.</summary>
    internal void RefreshState()
    {
        var enabled = Target.IsEnabled;
        IsEnabled = enabled;
        if (ToolTip.GetTip(this) is TooltipContent tip)
        {
            tip.Description = enabled ? Target.Description : Target.CurrentDisabledReason ?? Target.Description;
        }
    }
}
