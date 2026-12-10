using Raffica.Pdf.Commands;
using Raffica.Shell.Frame;

namespace Raffica.Pdf;

/// <summary>
/// The ribbon of the PDF app: the tabs Home (letter H), Annotate (letter A), Forms (letter F), Pages (letter P), Redact (letter R), Edit (letter E) and View (letter V), built from <see cref="PdfCommandCatalog"/>. The field codes follow
/// the scheme of the frame: the digit of the group plus the position in the group (13 is the third command of group 1), so the codes of a
/// tab never begin one another. A command is enabled when an action is wired in <see cref="PdfCommands"/> and the rules allow it (see
/// <see cref="PdfCommandRules"/>); a disabled command does nothing, is dimmed and is skipped by the field codes.
/// </summary>
internal static class PdfRibbon
{
    public const string HomeLetter = "H";
    public const string AnnotateLetter = "A";
    public const string FormsLetter = "F";
    public const string PagesLetter = "P";
    public const string RedactLetter = "R";
    public const string EditLetter = "E";
    public const string ViewLetter = "V";

    /// <summary>
    /// A width in px that the full band of the tab Home is not narrower than, in English and in German (the band of milestone 1.3.2 measures 1453 and 1710 px; a test pins this value
    /// against the real band): a window narrower than that, the default 1280 px window among them, starts with the compact band and never measures the full one
    /// (<see cref="RibbonTabDefinition.FullWidthAtLeast"/>).
    /// </summary>
    internal const double HomeFullWidthAtLeast = 1350;

    /// <summary>The ids of the quick-access buttons (Save, Undo, Redo), in order; their key tips are 1, 2 and 3 (call 3 of milestone 1.3.2).</summary>
    internal static readonly string[] QuickAccessIds = [PdfCommandIds.Save, PdfCommandIds.Undo, PdfCommandIds.Redo];

    /// <summary>The commands of the quick-access buttons of the title bar, in order: Save, Undo and Redo, the very definitions the ribbon shows (one command in Home and in quick access, call 1 of milestone 1.3.2).</summary>
    public static IReadOnlyList<CommandDefinition> QuickAccess(RibbonDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var all = definition.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).ToList();
        return [.. QuickAccessIds.Select(id => all.First(c => c.Id == id))];
    }

    /// <param name="commands">What the commands do.</param>
    /// <param name="rules">When they may run (null: whenever an action is wired).</param>
    /// <param name="isOn">Whether a switch or choice command (<see cref="CatalogCommand.Toggle"/>) is on now, by command id (null: none is).</param>
    public static RibbonDefinition Create(PdfCommands commands, PdfCommandRules? rules = null, Func<string, bool>? isOn = null)
    {
        ArgumentNullException.ThrowIfNull(commands);

        var mac = OperatingSystem.IsMacOS();
        CommandDefinition Cmd(CatalogCommand command)
        {
            var run = commands.RunOf(command.Id);
            return new CommandDefinition(
                command.Id,
                command.Name,
                "Raffica.Icon." + command.Icon,
                command.FieldCode,
                run,
                command.Size,
                CompactPlacement.Inline,
                IconOnly: false,
                Shortcut: command.Shortcut?.Text(mac),
                Description: command.Description,
                EnabledWhen: () => run is not null && (rules is null || rules.Allows(command.Id)),
                DisabledReason: () => rules?.ReasonFor(command.Id),
                CheckedWhen: command.Toggle ? () => isOn?.Invoke(command.Id) == true : null);
        }

        // One definition per command: a corner arrow and a quick-access button run the very object the ribbon shows, so its state and reason are the ribbon's.
        var definitions = PdfCommandCatalog.Commands.ToDictionary(c => c.Id, Cmd, StringComparer.Ordinal);
        var tabs = PdfCommandCatalog.Tabs
            .Select(tab => new RibbonTabDefinition(
                tab.Name,
                tab.Letter,
                tab.Groups.Select(group => new RibbonGroupDefinition(
                    group.Label,
                    group.Digit,
                    group.Commands.Select(c => definitions[c.Id]).ToList(),
                    group.Destructive,
                    Launcher: group.LauncherId is { } launcher ? definitions[launcher] : null)).ToList(),
                tab.Letter == HomeLetter ? HomeFullWidthAtLeast : 0))
            .ToList();

        var definition = new RibbonDefinition(tabs);
        definition.Validate();
        return definition;
    }
}
