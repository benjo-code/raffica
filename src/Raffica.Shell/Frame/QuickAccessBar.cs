using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The quick-access buttons of the title bar (B1 spec 5, item 1): Save, Undo and Redo, fixed after the spine label so they do not
/// leave with a tab. Each <see cref="Commands"/> entry is one icon-only button of 28 x 28 (<c>PART_Quick&lt;index&gt;</c>), 1 px apart, in the
/// order given; its automation name is the command's name and its tooltip the name and shortcut (<see cref="TooltipContent"/>). A
/// disabled command (<see cref="CommandDefinition.EnabledWhen"/>) is a disabled button whose tooltip gives the
/// <see cref="CommandDefinition.DisabledReason"/>; <see cref="RefreshStates"/> asks the commands again. A click runs the command and raises
/// <see cref="CommandInvoked"/>, as the ribbon does, so a command in the ribbon and here is one <see cref="CommandDefinition"/>. The buttons
/// take input inside the window's drag area, so each is a <see cref="WindowDecorationsElementRole.User"/> element; their hover is the
/// board's (<c>Raffica.Brush.Surface.DeskHover</c>, <c>Button.quick-access</c> in TitleBar.axaml).
/// </summary>
public sealed class QuickAccessBar : StackPanel
{
    private const int IconSize = 16;

    public QuickAccessBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 1;
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>Raised after a command of the bar ran (its <see cref="CommandDefinition.Run"/> has been called).</summary>
    public event Action<CommandDefinition>? CommandInvoked;

    /// <summary>The commands of the bar, one button each, in this order. Setting the list builds the buttons again.</summary>
    public IReadOnlyList<CommandDefinition> Commands
    {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
            Rebuild();
        }
    } = [];

    /// <summary>Asks every command again whether it is enabled and updates its button and the reason in its tooltip.</summary>
    public void RefreshStates()
    {
        foreach (var button in Children.OfType<Button>())
        {
            if (button.Tag is CommandDefinition command)
            {
                Apply(button, command);
            }
        }
    }

    private void Rebuild()
    {
        Children.Clear();
        for (var i = 0; i < Commands.Count; i++)
        {
            Children.Add(CreateButton(Commands[i], i));
        }
    }

    private Button CreateButton(CommandDefinition command, int index)
    {
        var button = new Button { Name = "PART_Quick" + index, Tag = command, Content = RibbonButton.CreateIcon(command.IconKey, IconSize) };
        button.Classes.Add("quick-access");
        AutomationProperties.SetName(button, command.Name);
        ToolTip.SetTip(button, new TooltipContent { Title = command.Name, Shortcut = command.Shortcut });
        ToolTip.SetShowOnDisabled(button, true);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        button.Click += (_, _) => Invoke(command);
        Apply(button, command);
        return button;
    }

    private void Invoke(CommandDefinition command)
    {
        if (!command.IsEnabled)
        {
            return;
        }

        command.Run?.Invoke();
        CommandInvoked?.Invoke(command);
    }

    private static void Apply(Button button, CommandDefinition command)
    {
        var enabled = command.IsEnabled;
        button.IsEnabled = enabled;
        if (ToolTip.GetTip(button) is TooltipContent tip)
        {
            tip.Description = enabled ? null : command.CurrentDisabledReason;
        }
    }
}
