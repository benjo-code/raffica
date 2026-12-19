using Raffica.Shell.Frame;
using Raffica.Write.Commands;

namespace Raffica.Write;

/// <summary>
/// The ribbon of the Write app: the tabs Home (letter H), Insert (letter I), Table (letter T), Layout (letter P), References (letter R), Review (letter E) and View (letter V), built from <see cref="WriteCommandCatalog"/>. The field codes follow the scheme of the
/// frame: the digit of the group plus the position in the group, so the codes of a tab never begin one another. A command is enabled when an action is wired and the
/// rules allow it (<see cref="WriteCommandRules"/>); a disabled command does nothing, is dimmed, tells its reason and is skipped by the field codes.
/// </summary>
internal static class WriteRibbon
{
    public const string HomeLetter = "H";
    public const string InsertLetter = "I";
    public const string TableLetter = "T";
    public const string LayoutLetter = "P";
    public const string ReferencesLetter = "R";
    public const string ReviewLetter = "E";
    public const string ViewLetter = "V";

    /// <summary>
    /// A width in px that the full band of the tab Home is not narrower than, in English and in German (it measures about 1730 px in English and 1810 in German with the icon-only buttons; a test pins this value against the real band): a
    /// window narrower than that starts with the compact band and never measures the full one (<see cref="RibbonTabDefinition.FullWidthAtLeast"/>).
    /// </summary>
    internal const double HomeFullWidthAtLeast = 1600;

    /// <summary>The ids of the quick-access buttons (Save, Undo, Redo), in order; their key tips are 1, 2 and 3 (call 3 of milestone 1.3.2).</summary>
    internal static readonly string[] QuickAccessIds = [WriteCommandIds.Save, WriteCommandIds.Undo, WriteCommandIds.Redo];

    /// <summary>The commands of the quick-access buttons of the title bar, in order: Save, Undo and Redo, the very definitions the ribbon shows (one command in Home and in quick access, call 1 of milestone 1.3.2).</summary>
    public static IReadOnlyList<CommandDefinition> QuickAccess(RibbonDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var all = definition.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).ToList();
        return [.. QuickAccessIds.Select(id => all.First(c => c.Id == id))];
    }

    /// <param name="actions">What the commands do, by command id; a command with no entry is disabled.</param>
    /// <param name="rules">When they may run (null: whenever an action is wired).</param>
    /// <param name="isOn">Whether a switch or choice command (<see cref="CatalogCommand.Toggle"/>) is on now, by command id (null: none is).</param>
    /// <param name="pickers">The picker of a value command (font, size, colour, highlight, spacing, line spacing, styles) by command id, or null for a command that is a button; null: every command is a button.</param>
    public static RibbonDefinition Create(IReadOnlyDictionary<string, Action> actions, WriteCommandRules? rules = null, Func<string, bool>? isOn = null, Func<string, PickerDefinition?>? pickers = null)
    {
        ArgumentNullException.ThrowIfNull(actions);

        var mac = OperatingSystem.IsMacOS();

        // The small commands of Home show their icon only (the name is the tooltip and the automation name): Home holds about 70 commands and with a label each the full band
        // was about 3000 px wide, so every window below that fell back to the 40 px compact band and its scroll arrows. A picker keeps its box and a large tile its label.
        var homeIconOnly = WriteCommandCatalog.Tabs
            .Where(tab => tab.Letter == HomeLetter)
            .SelectMany(tab => tab.Groups)
            .SelectMany(group => group.Commands)
            .Where(command => command.Size == CommandSize.Small)
            .Select(command => command.Id)
            .ToHashSet(StringComparer.Ordinal);

        CommandDefinition Cmd(CatalogCommand command)
        {
            var run = actions.GetValueOrDefault(command.Id);
            var picker = command.TakesPayload ? pickers?.Invoke(command.Id) : null;
            return new CommandDefinition(
                command.Id,
                command.Name,
                "Raffica.Icon." + command.Icon,
                command.FieldCode,
                // The ribbon runs the action of a chosen command, and a picker reports its choice itself: a command with a list has no action here (the menu runs it by id).
                picker is null ? run : null,
                command.Size,
                CompactPlacement.Inline,
                IconOnly: picker is null && homeIconOnly.Contains(command.Id),
                Shortcut: command.ShortcutFor(mac)?.Text(mac),
                Description: command.Description,
                EnabledWhen: () => (run is not null || picker is not null) && (rules is null || rules.Allows(command.Id)),
                DisabledReason: () => rules?.ReasonFor(command.Id),
                CheckedWhen: command.Toggle ? () => isOn?.Invoke(command.Id) == true : null,
                Picker: picker);
        }

        // One definition per command: a corner arrow and a quick-access button run the very object the ribbon shows, so its state and reason are the ribbon's.
        var commands = WriteCommandCatalog.Commands.ToDictionary(c => c.Id, Cmd, StringComparer.Ordinal);
        var tabs = WriteCommandCatalog.Tabs
            .Select(tab => new RibbonTabDefinition(
                tab.Name,
                tab.Letter,
                tab.Groups.Select(group => new RibbonGroupDefinition(
                    group.Label,
                    group.Digit,
                    group.Commands.Select(c => commands[c.Id]).ToList(),
                    Destructive: false,
                    Launcher: group.LauncherId is { } launcher ? commands[launcher] : null)).ToList(),
                tab.Letter == HomeLetter ? HomeFullWidthAtLeast : 0))
            .ToList();

        var definition = new RibbonDefinition(tabs);
        definition.Validate();
        return definition;
    }
}
