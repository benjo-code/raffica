using Raffica.Shell.Frame;

namespace Raffica.Sheets.Commands;

/// <summary>
/// The ribbon of the Sheets app: the tabs Home (H), Data (D) and View (V), built from <see cref="SheetsCommandCatalog"/>. There is one <see cref="CommandDefinition"/> per command; Start, the side
/// index and the status bar take theirs from here too.
/// </summary>
internal static class SheetsRibbon
{
    /// <param name="run">Runs a command by id.</param>
    /// <param name="rules">When a command may run, and why not.</param>
    /// <param name="isOn">Whether a switch is on now, by command id.</param>
    /// <param name="picker">The list of a command of the kind <see cref="CatalogKind.Picker"/>.</param>
    public static RibbonDefinition Create(Action<string> run, SheetsCommandRules rules, Func<string, bool> isOn, Func<string, PickerDefinition> picker)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(isOn);
        ArgumentNullException.ThrowIfNull(picker);
        var mac = OperatingSystem.IsMacOS();

        var definition = new RibbonDefinition(
            [.. SheetsCommandCatalog.Tabs.Select(tab => new RibbonTabDefinition(
                tab.Name,
                tab.Letter,
                [.. tab.Groups.Select(group => new RibbonGroupDefinition(group.Label, group.Digit, [.. group.Commands.Select(command => Define(command, group.IconsOnly))]))]))]);
        definition.Validate();
        return definition;

        CommandDefinition Define(CatalogCommand command, bool iconsOnly) => new(
            command.Id,
            command.Name,
            "Raffica.Icon." + command.Icon,
            command.FieldCode,
            // The ribbon runs the action of a chosen command, and a picker reports its choice itself: a command with a list has no action here.
            command.Kind == CatalogKind.Picker ? null : () => run(command.Id),
            command.Size,
            command.Compact,
            IconOnly: iconsOnly && command.Size == CommandSize.Small && command.Kind != CatalogKind.Picker,
            Shortcut: command.ShortcutFor(mac)?.Text(mac),
            Description: command.Description,
            EnabledWhen: () => rules.Allows(command.Id),
            DisabledReason: () => rules.ReasonFor(command.Id),
            CheckedWhen: command.Kind == CatalogKind.Switch ? () => isOn(command.Id) : null,
            Picker: command.Kind == CatalogKind.Picker ? picker(command.Id) : null);
    }
}
