using Avalonia.Input;
using Raffica.Shell.Frame;

namespace Raffica.Sheets.Commands;

/// <summary>Which modifier a shortcut starts with.</summary>
internal enum ShortcutBase
{
    /// <summary>The modifier the platform uses for everyday commands: Ctrl, Cmd on macOS.</summary>
    Command,

    /// <summary>The Ctrl key on every system, macOS included (the sheet keys, as in Excel for the Mac).</summary>
    Control,

    /// <summary>No modifier: the function keys.</summary>
    None,
}

/// <summary>A shortcut of the catalog. Keys are matched as keys, not as text, so a German keyboard (Ctrl and the plus key) works like an English one.</summary>
/// <param name="Key">The main key.</param>
/// <param name="Token">How the key is written in the shortcut text (<c>O</c>, <c>+</c>).</param>
/// <param name="Base">The modifier the shortcut starts with.</param>
/// <param name="AnyShift">Whether Shift is accepted but not required (Ctrl and the plus key is Ctrl+Shift+= on an English keyboard).</param>
/// <param name="Alternates">Keys that do the same as <paramref name="Key"/> (the number pad).</param>
/// <param name="AllowsRepeat">Whether holding the key repeats the command; every other shortcut runs once per press.</param>
/// <param name="Shift">Whether Shift is part of it.</param>
/// <param name="Symbol">
/// The character that it is, whatever key types it: Ctrl and the semicolon is Ctrl+Shift+, on a German keyboard. <paramref name="Key"/> and <paramref name="Shift"/> are the key of a
/// US keyboard then, and count only when nobody says what was typed.
/// </param>
internal sealed record SheetsShortcut(
    Key Key,
    string Token,
    ShortcutBase Base = ShortcutBase.Command,
    bool AnyShift = false,
    Key[]? Alternates = null,
    bool AllowsRepeat = false,
    bool Shift = false,
    string? Symbol = null)
{
    private const KeyModifiers Relevant = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta;

    /// <summary>The main key and its alternates.</summary>
    public IEnumerable<Key> Keys => Alternates is null ? [Key] : [Key, .. Alternates];

    /// <summary>The shortcut written with English names, the way the shell reads them (<c>Ctrl+O</c>, <c>Meta+O</c> on macOS, <c>F5</c>).</summary>
    public string Text(bool macOs) => Base switch
    {
        ShortcutBase.None => string.Empty,
        ShortcutBase.Command when macOs => "Meta+",
        _ => "Ctrl+",
    } + (Shift && Symbol is null ? "Shift+" : string.Empty) + Token;

    /// <summary>The key equivalent in the menu bar of macOS.</summary>
    public KeyGesture MacGesture => new(Key, ModifiersOf(KeyModifiers.Meta));

    /// <summary>Whether a key press is this shortcut. <paramref name="command"/> is the command modifier of the platform; any modifier the shortcut does not name makes it no match.</summary>
    /// <param name="symbol">The character that the key types, null when nobody knows.</param>
    public bool Matches(Key key, KeyModifiers modifiers, KeyModifiers command, string? symbol = null)
    {
        var actual = modifiers & Relevant;
        if (Symbol is not null && !string.IsNullOrWhiteSpace(symbol) && !char.IsControl(symbol[0]))
        {
            // With or without Shift is a matter of the keyboard.
            return symbol == Symbol && (actual & ~KeyModifiers.Shift) == (ModifiersOf(command) & ~KeyModifiers.Shift);
        }

        return Keys.Contains(key) && (AnyShift ? actual & ~KeyModifiers.Shift : actual) == ModifiersOf(command);
    }

    private KeyModifiers ModifiersOf(KeyModifiers command) => Base switch
    {
        ShortcutBase.None => KeyModifiers.None,
        ShortcutBase.Control => KeyModifiers.Control,
        _ => command,
    } | (Shift ? KeyModifiers.Shift : KeyModifiers.None);
}

/// <summary>A ribbon tab of the catalog; <paramref name="Letter"/> is its field-code letter.</summary>
internal sealed record CatalogTab(string NameKey, string Letter, IReadOnlyList<CatalogGroup> Groups)
{
    public string Name => SheetsStrings.Get(NameKey);
}

/// <summary>A group of commands in a tab; its digit is the first character of the field codes of its commands.</summary>
/// <param name="IconsOnly">Whether its small buttons show no name, which their tooltip has: with every name the band of Home would not fit the default window.</param>
internal sealed record CatalogGroup(string LabelKey, string Digit, IReadOnlyList<CatalogCommand> Commands, bool IconsOnly = false)
{
    public string Label => SheetsStrings.Get(LabelKey);
}

/// <summary>What a command is in the ribbon.</summary>
internal enum CatalogKind
{
    /// <summary>A button that runs the command.</summary>
    Button,

    /// <summary>A button that shows whether it is on.</summary>
    Switch,

    /// <summary>A list; the chosen value is the payload of the command.</summary>
    Picker,
}

/// <summary>One command: id, name, icon, field code and shortcut, in one place.</summary>
/// <param name="Id">The id (<see cref="SheetsCommandIds"/>).</param>
/// <param name="NameKey">The string key of the name.</param>
/// <param name="Icon">The icon in the icon set of the shell (<c>Raffica.Icon.&lt;name&gt;</c>).</param>
/// <param name="FieldCode">The field code inside its tab: the group digit plus the position.</param>
/// <param name="Shortcut">The shortcut, or null.</param>
/// <param name="Kind">What the command is in the ribbon.</param>
/// <param name="Size">The size of its button.</param>
/// <param name="DescriptionKey">The string key of the long wording, or null.</param>
/// <param name="MacShortcut">The shortcut on macOS where it is another key, or null.</param>
/// <param name="Compact">Where it goes in the compact band, in which a list is as wide as elsewhere.</param>
internal sealed record CatalogCommand(
    string Id,
    string NameKey,
    string Icon,
    string FieldCode,
    SheetsShortcut? Shortcut = null,
    CatalogKind Kind = CatalogKind.Button,
    CommandSize Size = CommandSize.Small,
    string? DescriptionKey = null,
    SheetsShortcut? MacShortcut = null,
    CompactPlacement Compact = CompactPlacement.Inline)
{
    public string Name => SheetsStrings.Get(NameKey);

    public string? Description => DescriptionKey is null ? null : SheetsStrings.Get(DescriptionKey);

    public SheetsShortcut? ShortcutFor(bool macOs) => macOs && MacShortcut is not null ? MacShortcut : Shortcut;
}

/// <summary>
/// The single source of every command of Sheets: the ribbon, the keys of the window, the command search and the tests read this list. The command search itself (Alt+Q, on macOS Shift+Cmd+K)
/// belongs to the frame and is no command here.
/// </summary>
internal static class SheetsCommandCatalog
{
    public const string HomeLetter = "H";
    public const string DataLetter = "D";
    public const string ViewLetter = "V";

    /// <summary>The characters that are shortcuts themselves (<see cref="SheetsShortcut.Symbol"/>).</summary>
    public const string Symbols = ";:";

    /// <summary>The tabs of the ribbon, in order.</summary>
    public static IReadOnlyList<CatalogTab> Tabs { get; } =
    [
        new("TabHome", HomeLetter,
        [
            new("GroupFile", "1",
            [
                new(SheetsCommandIds.Open, "CmdOpen", "FolderOpen", "11", new(Key.O, "O"), Size: CommandSize.Large),
                new(SheetsCommandIds.Save, "CmdSave", "Save", "12", new(Key.S, "S")),
                new(SheetsCommandIds.SaveAs, "CmdSaveAs", "SaveAll", "13", new(Key.S, "S", Shift: true)),
                new(SheetsCommandIds.New, "CmdNew", "FilePlus", "14", new(Key.N, "N"), DescriptionKey: "DescNew"),
                new(SheetsCommandIds.CloseTab, "CmdCloseTab", "X", "15", new(Key.W, "W")),
                new(SheetsCommandIds.Settings, "CmdSettings", "Settings", "16", new(Key.OemComma, ",")),
                new(SheetsCommandIds.About, "CmdAbout", "Info", "17", DescriptionKey: "DescAbout"),
            ], IconsOnly: true),
            new("GroupEdit", "2",
            [
                new(SheetsCommandIds.Undo, "CmdUndo", "Undo2", "21", new(Key.Z, "Z", AllowsRepeat: true), DescriptionKey: "DescUndo"),
                new(SheetsCommandIds.Redo, "CmdRedo", "Redo2", "22", new(Key.Y, "Y", AllowsRepeat: true), DescriptionKey: "DescRedo", MacShortcut: new(Key.Z, "Z", AllowsRepeat: true, Shift: true)),
                new(SheetsCommandIds.EditCell, "CmdEditCell", "SquarePen", "23", new(Key.F2, "F2", ShortcutBase.None), DescriptionKey: "DescEditCell"),
                new(SheetsCommandIds.ClearContents, "CmdClearContents", "Eraser", "24", new(Key.Delete, "Delete", ShortcutBase.None), DescriptionKey: "DescClearContents"),
                new(SheetsCommandIds.FillDown, "CmdFillDown", "ArrowDownFromLine", "25", new(Key.D, "D"), DescriptionKey: "DescFillDown"),
                new(SheetsCommandIds.FillRight, "CmdFillRight", "ArrowRightFromLine", "26", new(Key.R, "R"), DescriptionKey: "DescFillRight"),

                // On the Mac as in Excel: Control and the semicolon, and Cmd for the time.
                new(SheetsCommandIds.Today, "CmdToday", "CalendarDays", "27", new(Key.OemSemicolon, ";", Symbol: ";"), DescriptionKey: "DescToday", MacShortcut: new(Key.OemSemicolon, ";", ShortcutBase.Control, Symbol: ";")),
                new(SheetsCommandIds.TimeNow, "CmdTimeNow", "Clock", "28", new(Key.OemSemicolon, ":", Shift: true, Symbol: ":"), DescriptionKey: "DescTimeNow", MacShortcut: new(Key.OemSemicolon, ";", Symbol: ";")),
            ], IconsOnly: true),
            new("GroupClipboard", "5",
            [
                new(SheetsCommandIds.Cut, "CmdCut", "Scissors", "51", new(Key.X, "X"), DescriptionKey: "DescCut"),
                new(SheetsCommandIds.Copy, "CmdCopy", "Copy", "52", new(Key.C, "C"), DescriptionKey: "DescCopy"),
                new(SheetsCommandIds.Paste, "CmdPaste", "ClipboardPaste", "53", new(Key.V, "V"), DescriptionKey: "DescPaste"),
                new(SheetsCommandIds.PasteSpecial, "CmdPasteSpecial", "ClipboardList", "54", Kind: CatalogKind.Picker, DescriptionKey: "DescPasteSpecial", Compact: CompactPlacement.Overflow),
            ], IconsOnly: true),
            new("GroupGoTo", "3",
            [
                new(SheetsCommandIds.GoTo, "CmdGoTo", "CornerDownRight", "31", new(Key.F5, "F5", ShortcutBase.None), Size: CommandSize.Large, DescriptionKey: "DescGoTo"),
                new(SheetsCommandIds.PreviousSheet, "CmdPreviousSheet", "ArrowLeftToLine", "32", new(Key.PageUp, "PageUp", ShortcutBase.Control, AllowsRepeat: true)),
                new(SheetsCommandIds.NextSheet, "CmdNextSheet", "ArrowRightToLine", "33", new(Key.PageDown, "PageDown", ShortcutBase.Control, AllowsRepeat: true)),
                new(SheetsCommandIds.SelectAll, "CmdSelectAll", "TextSelect", "34", new(Key.A, "A"), DescriptionKey: "DescSelectAll"),
                new(SheetsCommandIds.OpenLink, "CmdOpenLink", "ExternalLink", "35", DescriptionKey: "DescOpenLink"),
            ]),
            new("GroupCells", "4",
            [
                new(SheetsCommandIds.InsertCells, "CmdInsertCells", "Grid2x2Plus", "41", Kind: CatalogKind.Picker, DescriptionKey: "DescInsertCells", Compact: CompactPlacement.Overflow),
                new(SheetsCommandIds.DeleteCells, "CmdDeleteCells", "Grid2x2X", "42", Kind: CatalogKind.Picker, DescriptionKey: "DescDeleteCells", Compact: CompactPlacement.Overflow),
                new(SheetsCommandIds.HideRows, "CmdHideRows", "FoldVertical", "43"),
                new(SheetsCommandIds.ShowRows, "CmdShowRows", "UnfoldVertical", "44", DescriptionKey: "DescShowRows"),
                new(SheetsCommandIds.HideColumns, "CmdHideColumns", "FoldHorizontal", "45"),
                new(SheetsCommandIds.ShowColumns, "CmdShowColumns", "UnfoldHorizontal", "46", DescriptionKey: "DescShowColumns"),
            ], IconsOnly: true),
            new("GroupSheet", "6",
            [
                new(SheetsCommandIds.AddSheet, "CmdAddSheet", "Plus", "61", new(Key.F11, "F11", ShortcutBase.None, Shift: true), DescriptionKey: "DescAddSheet"),
                new(SheetsCommandIds.RenameSheet, "CmdRenameSheet", "TextCursorInput", "62", DescriptionKey: "DescRenameSheet"),
                new(SheetsCommandIds.DeleteSheet, "CmdDeleteSheet", "Trash2", "63", DescriptionKey: "DescDeleteSheet"),
                new(SheetsCommandIds.MoveSheetLeft, "CmdMoveSheetLeft", "MoveLeft", "64"),
                new(SheetsCommandIds.MoveSheetRight, "CmdMoveSheetRight", "MoveRight", "65"),
            ], IconsOnly: true),
        ]),
        new("TabData", DataLetter,
        [
            new("GroupTextFile", "1",
            [
                new(SheetsCommandIds.CsvSeparator, "CmdSeparator", "Columns3", "11", Kind: CatalogKind.Picker, DescriptionKey: "DescSeparator"),
                new(SheetsCommandIds.CsvDecimalMark, "CmdDecimalMark", "Hash", "12", Kind: CatalogKind.Picker, DescriptionKey: "DescDecimalMark"),
                new(SheetsCommandIds.CsvColumnType, "CmdColumnType", "Type", "13", Kind: CatalogKind.Picker, DescriptionKey: "DescColumnType"),
                new(SheetsCommandIds.CsvBar, "CmdTextFileBar", "PanelTop", "14", Kind: CatalogKind.Switch, DescriptionKey: "DescTextFileBar"),
            ]),
            new("GroupCalculation", "2",
            [
                new(SheetsCommandIds.CalculateNow, "CmdCalculateNow", "Calculator", "21", new(Key.F9, "F9", ShortcutBase.None), DescriptionKey: "DescCalculateNow"),
                new(SheetsCommandIds.CalculateManually, "CmdCalculateManually", "Hand", "22", Kind: CatalogKind.Switch, DescriptionKey: "DescCalculateManually"),
            ]),
        ]),
        new("TabView", ViewLetter,
        [
            new("GroupZoom", "1",
            [
                new(SheetsCommandIds.ZoomIn, "CmdZoomIn", "ZoomIn", "11", new(Key.OemPlus, "+", AnyShift: true, Alternates: [Key.Add], AllowsRepeat: true)),
                new(SheetsCommandIds.ZoomOut, "CmdZoomOut", "ZoomOut", "12", new(Key.OemMinus, "-", Alternates: [Key.Subtract], AllowsRepeat: true)),
                new(SheetsCommandIds.ZoomReset, "CmdZoomReset", "Percent", "13", new(Key.D0, "0", Alternates: [Key.NumPad0])),
            ]),
            new("GroupPanes", "2",
            [
                new(SheetsCommandIds.Navigator, "CmdNavigator", "ListTree", "21", Kind: CatalogKind.Switch, DescriptionKey: "DescNavigator"),
            ]),
        ]),
    ];

    /// <summary>Every command, in ribbon order.</summary>
    public static IReadOnlyList<CatalogCommand> Commands { get; } = [.. Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands)];

    /// <summary>The command a key press stands for, or null.</summary>
    /// <param name="symbol">The character that the key types, null when nobody knows.</param>
    public static CatalogCommand? Find(Key key, KeyModifiers modifiers, KeyModifiers command, string? symbol = null) =>
        Commands.FirstOrDefault(c => c.ShortcutFor(command == KeyModifiers.Meta)?.Matches(key, modifiers, command, symbol) == true);
}
