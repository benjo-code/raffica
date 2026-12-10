using Avalonia.Input;
using Raffica.Shell.Frame;

namespace Raffica.Write.Commands;

/*
 * Icons: command id -> Lucide icon (tag 1.63.0, key Raffica.Icon.<PascalCase>, the set of the shell). One glyph per meaning; WriteCommandTests.EveryCommandHasItsOwnIcon pins it.
 *   file.open -> folder-open
 *   file.save -> save
 *   file.saveAs -> save-all
 *   file.close -> x
 *   app.settings -> settings
 *   app.search -> search
 *   app.default -> file-input, app.about -> info
 *   view.zoomIn -> zoom-in
 *   view.zoomOut -> zoom-out
 *   view.actualSize -> percent
 *   view.fitWidth -> move-horizontal
 *   view.fitPage -> maximize
 *   view.page -> file
 *   view.writing -> pen-line
 *   view.outline -> list-tree
 *   edit.undo -> undo-2
 *   edit.redo -> redo-2
 *   edit.cut -> scissors
 *   edit.copy -> copy
 *   edit.paste -> clipboard-paste
 *   edit.selectAll -> text-select
 *   format.bold -> bold, format.italic -> italic, format.underline -> underline, format.strike -> strikethrough
 *   format.superscript -> superscript, format.subscript -> subscript, format.smallCaps -> case-sensitive, format.allCaps -> case-upper
 *   format.alignLeft -> text-align-start (the key AlignLeft), format.alignCenter -> text-align-center, format.alignRight -> text-align-end, format.justify -> text-align-justify
 *   format.indentMore -> list-indent-increase, format.indentLess -> list-indent-decrease
 *   format.keepNext -> link, format.keepLines -> pin, format.pageBreakBefore -> file-up, format.widowControl -> list-end
 *   format.clearDirect -> remove-formatting, format.updateStyle -> refresh-cw
 *   format.font -> type, format.size -> a-large-small, format.sizeUp -> a-arrow-up, format.sizeDown -> a-arrow-down, format.color -> palette, format.highlight -> highlighter
 *   format.spaceBefore -> arrow-up-to-line, format.spaceAfter -> arrow-down-to-line, format.lineSpacing -> list-chevrons-up-down
 *   format.paragraphStyle -> pilcrow, format.characterStyle -> baseline
 *   structure.numberHeadings -> heading, list.bullets -> list, list.numbers -> list-ordered, list.restart -> list-restart, list.continue -> list-start
 *   outline.moveUp -> chevrons-up, outline.moveDown -> chevrons-down, outline.promote -> arrow-left-to-line, outline.demote -> arrow-right-to-line
 *   view.formatting -> panel-right
 *   page.size -> ruler, page.margins -> frame, page.orientation -> rotate-ccw-square, page.columns -> columns-2, page.setup -> file-sliders
 *   section.numberFrom -> arrow-down-0-1, section.break -> separator-horizontal, section.remove -> fold-vertical, section.firstPage -> panel-top, section.leftRight -> book-open-text
 *   insert.pageNumber -> hash, insert.pageBreak -> scissors-line-dashed
 *   link.insert -> link-2, link.open -> mouse-pointer-click, link.remove -> unlink
 *   note.footnote -> asterisk, note.endnote -> book-open, note.back -> corner-left-up
 *   table.insert -> table, table.rowAbove -> between-vertical-start, table.rowBelow -> between-vertical-end, table.colLeft -> between-horizontal-start, table.colRight -> between-horizontal-end
 *   table.deleteRows -> list-x, table.deleteColumns -> delete, table.delete -> trash-2, table.merge -> table-cells-merge, table.split -> table-cells-split
 *   table.borders -> grid-3x3, table.shading -> paint-bucket, table.headerRow -> panel-top-dashed, table.properties -> table-properties, table.distributeColumns -> columns-3
 *   table.rowUp -> move-up, table.rowDown -> move-down, table.selectRow -> grip-horizontal, table.selectColumn -> grip-vertical, table.selectTable -> grid-2x2
 *   picture.insert -> image-plus, picture.properties -> sliders-horizontal, picture.wrap -> text-wrap, picture.reset -> image-upscale, picture.delete -> image-off
 *   bookmark.insert -> bookmark, caption.insert -> captions, xref.insert -> external-link, toc.insert -> table-of-contents, toc.remove -> list-minus
 *   review.showMarkup -> eye, review.revisionsPane -> file-diff, review.accept -> check, review.reject -> circle-x, review.acceptAll -> check-check, review.rejectAll -> file-x
 *   review.acceptAuthor -> user-check, review.rejectAuthor -> user-x, review.next -> skip-forward, review.previous -> skip-back
 *   comment.add -> message-square-plus, comment.reply -> reply, comment.resolve -> message-square-check, comment.delete -> message-square-x
 *   comment.next -> square-chevron-right, comment.previous -> square-chevron-left, comment.pane -> message-square-text, comment.authorName -> user-pen
 *   spell.on -> spell-check, spell.language -> languages, spell.next -> arrow-down-to-dot, spell.suggestions -> lightbulb, spell.ignoreAll -> eye-off, spell.add -> book-plus
 *   find.open -> text-search, find.replace -> replace, find.next -> chevron-down, find.previous -> chevron-up
 */

/// <summary>Which modifier a shortcut starts with: the command key of the platform (Ctrl, Cmd on macOS) or Alt.</summary>
internal enum WriteShortcutBase
{
    /// <summary>The modifier the platform uses for everyday commands: Ctrl, Cmd on macOS.</summary>
    Command,

    /// <summary>The Alt key (the command search, which the frame handles itself).</summary>
    Alt,

    /// <summary>No modifier of its own: the function keys (F3 finds the next hit).</summary>
    None,
}

/// <summary>
/// A shortcut of the catalog: its main key (and the keys that mean the same, such as the number pad), the modifier and the text the user reads. Keys are matched
/// as keys, not as text, so a German keyboard (Ctrl and the plus key) works like an English one.
/// </summary>
/// <param name="Key">The main key.</param>
/// <param name="Token">How the key is written in the shortcut text (<c>O</c>, <c>+</c>).</param>
/// <param name="Base">The modifier the shortcut starts with.</param>
/// <param name="AnyShift">Whether Shift is accepted but not required (Ctrl and the plus key is Ctrl+Shift+= on an English keyboard).</param>
/// <param name="Alternates">Keys that do the same as <paramref name="Key"/> (number pad keys).</param>
/// <param name="AllowsRepeat">Whether holding the key repeats the command (zoom); every other shortcut runs once per press.</param>
/// <param name="Shift">Whether Shift is part of the shortcut (redo on macOS is Cmd+Shift+Z).</param>
/// <param name="Option">Whether Option is part of the shortcut besides its modifier. Only for the macOS shortcut of a command (Option+Cmd+F): on Windows and Linux Ctrl with Alt is AltGr and types text.</param>
internal sealed record WriteShortcut(Key Key, string Token, WriteShortcutBase Base = WriteShortcutBase.Command, bool AnyShift = false, Key[]? Alternates = null, bool AllowsRepeat = false, bool Shift = false, bool Option = false)
{
    private const KeyModifiers Relevant = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta;

    /// <summary>The main key and its alternates.</summary>
    public IEnumerable<Key> Keys => Alternates is null ? [Key] : [Key, .. Alternates];

    /// <summary>The shortcut written with English names, the way the shell reads them (<c>Ctrl+O</c>, <c>Meta+O</c> on macOS, <c>Alt+Q</c>).</summary>
    public string Text(bool macOs)
    {
        var parts = new List<string>(4);
        if (Base != WriteShortcutBase.None)
        {
            parts.Add(Base == WriteShortcutBase.Alt ? "Alt" : macOs ? "Meta" : "Ctrl");
        }

        if (Option)
        {
            parts.Add("Alt");
        }

        if (Shift)
        {
            parts.Add("Shift");
        }

        parts.Add(Token);
        return string.Join('+', parts);
    }

    /// <summary>Whether a key press is this shortcut. <paramref name="command"/> is the command modifier of the platform; any modifier the shortcut does not name makes it no match.</summary>
    public bool Matches(Key key, KeyModifiers modifiers, KeyModifiers command)
    {
        if (!Keys.Contains(key))
        {
            return false;
        }

        var actual = modifiers & Relevant;
        if (AnyShift)
        {
            actual &= ~KeyModifiers.Shift;
        }

        var wanted = Base switch
        {
            WriteShortcutBase.Alt => KeyModifiers.Alt,
            WriteShortcutBase.None => KeyModifiers.None,
            _ => command,
        };
        return actual == (wanted | (Option ? KeyModifiers.Alt : KeyModifiers.None) | (Shift ? KeyModifiers.Shift : KeyModifiers.None));
    }
}

/// <summary>A ribbon tab of the catalog.</summary>
internal sealed class CatalogTab(string nameKey, string letter)
{
    private readonly List<CatalogGroup> _groups = [];

    public string NameKey { get; } = nameKey;

    /// <summary>The field-code letter of the tab.</summary>
    public string Letter { get; } = letter;

    public string Name => WriteStrings.Get(NameKey);

    public IReadOnlyList<CatalogGroup> Groups => _groups;

    internal CatalogGroup Group(string labelKey, string digit)
    {
        var group = new CatalogGroup(this, labelKey, digit);
        _groups.Add(group);
        return group;
    }
}

/// <summary>A group of commands in a tab; its digit is the first character of the field codes of its commands.</summary>
internal sealed class CatalogGroup(CatalogTab tab, string labelKey, string digit)
{
    private readonly List<CatalogCommand> _commands = [];

    public CatalogTab Tab { get; } = tab;

    public string LabelKey { get; } = labelKey;

    public string Digit { get; } = digit;

    public string Label => WriteStrings.Get(LabelKey);

    public IReadOnlyList<CatalogCommand> Commands => _commands;

    /// <summary>The id of the command the corner arrow of the group runs (call 9 of milestone 1.3.2: the pane or card that holds the rest of the group), or null for a group without one.</summary>
    public string? LauncherId { get; private set; }

    /// <summary>Gives the group a corner arrow that runs the command <paramref name="commandId"/> of the catalog (any tab; never a picker or a menu command).</summary>
    internal CatalogGroup Launcher(string commandId)
    {
        LauncherId = commandId;
        return this;
    }

    internal CatalogGroup Add(string id, string nameKey, string icon, string code, WriteShortcut? shortcut = null, CommandSize size = CommandSize.Small, bool toggle = false, WriteShortcut? macShortcut = null, bool describe = false, bool noMacShortcut = false)
    {
        _commands.Add(new CatalogCommand(this, id, nameKey, icon, code, shortcut, size, toggle, macShortcut, describe ? "Desc" + nameKey[3..] : null, WriteCommandIds.TakesPayload(id), noMacShortcut));
        return this;
    }
}

/// <summary>One command: id, name (a string key), icon, field code and shortcut, in one place.</summary>
internal sealed class CatalogCommand(CatalogGroup group, string id, string nameKey, string icon, string fieldCode, WriteShortcut? shortcut, CommandSize size, bool toggle, WriteShortcut? macShortcut, string? descriptionKey, bool takesPayload, bool noMacShortcut = false)
{
    public CatalogGroup Group { get; } = group;

    public CatalogTab Tab => Group.Tab;

    public string Id { get; } = id;

    public string NameKey { get; } = nameKey;

    public string Name => WriteStrings.Get(NameKey);

    /// <summary>The key of the long wording of the command (<c>Desc&lt;Name&gt;</c>, shown as its description), or null when it has none.</summary>
    public string? DescriptionKey { get; } = descriptionKey;

    /// <summary>The long wording of the command in the UI language, or null.</summary>
    public string? Description => DescriptionKey is null ? null : WriteStrings.Get(DescriptionKey);

    /// <summary>The name of the icon in the icon set of the shell (<c>Raffica.Icon.&lt;name&gt;</c>).</summary>
    public string Icon { get; } = icon;

    /// <summary>The field code inside its tab: the group digit plus the position (<c>11</c> is the first command of the first group).</summary>
    public string FieldCode { get; } = fieldCode;

    /// <summary>The shortcut of this system.</summary>
    public WriteShortcut? Shortcut => ShortcutFor(OperatingSystem.IsMacOS());

    /// <summary>The shortcut on a system: the macOS one when the command has its own there, else the default.</summary>
    public WriteShortcut? ShortcutFor(bool macOs) => macOs ? macShortcut ?? (noMacShortcut ? null : shortcut) : shortcut;

    public CommandSize Size { get; } = size;

    /// <summary>Whether the command is a switch or a choice that shows its state (pressed, and the UIA Toggle state): the zoom fit modes, the two views and the outline.</summary>
    public bool Toggle { get; } = toggle;

    /// <summary>
    /// Whether the command is a value command (font, size, colour, spacing, style): the picker that chooses the value passes it to the action as the payload of
    /// <c>WriteWindow.RunCommand(string, object?)</c>; a command without a payload is run by its id alone.
    /// </summary>
    public bool TakesPayload { get; } = takesPayload;
}

/// <summary>
/// The single source of every command of Write: id, name, icon, field code, shortcut and where it sits in the ribbon. The ribbon (<see cref="WriteRibbon"/>), the key
/// handling of the window, the macOS menu and the tests read this list.
/// </summary>
internal static class WriteCommandCatalog
{
    static WriteCommandCatalog()
    {
        var home = new CatalogTab("TabHome", "H");
        home.Group("GroupFile", "1")
            .Add(WriteCommandIds.New, "CmdNew", "FilePlus", "16", Cmd(Key.N, "N"), describe: true)
            .Add(WriteCommandIds.Open, "CmdOpen", "FolderOpen", "11", Cmd(Key.O, "O"), CommandSize.Large)
            .Add(WriteCommandIds.Save, "CmdSave", "Save", "14", Cmd(Key.S, "S"))
            .Add(WriteCommandIds.SaveAs, "CmdSaveAs", "SaveAll", "15", new WriteShortcut(Key.S, "S", Shift: true))
            .Add(WriteCommandIds.ExportPdf, "CmdExportPdf", "FileDown", "18", describe: true)
            .Add(WriteCommandIds.Print, "CmdPrint", "Printer", "17", Cmd(Key.P, "P"), describe: true)
            .Add(WriteCommandIds.CloseTab, "CmdCloseTab", "X", "12", Cmd(Key.W, "W"))
            .Add(WriteCommandIds.Settings, "CmdSettings", "Settings", "13", Cmd(Key.OemComma, ","))
            .Add(WriteCommandIds.MakeDefaultApp, "CmdMakeDefaultApp", "FileInput", "19", describe: true)
            .Add(WriteCommandIds.About, "CmdAbout", "Info", "1A", describe: true)
            .Add(WriteCommandIds.Update, "CmdCheckForUpdates", "CircleArrowUp", "1B", describe: true);
        home.Group("GroupUndo", "3")
            .Add(WriteCommandIds.Undo, "CmdUndo", "Undo2", "31", Cmd(Key.Z, "Z"), describe: true)
            .Add(WriteCommandIds.Redo, "CmdRedo", "Redo2", "32", Cmd(Key.Y, "Y"), macShortcut: new WriteShortcut(Key.Z, "Z", Shift: true), describe: true);
        home.Group("GroupClipboard", "4")
            .Add(WriteCommandIds.Paste, "CmdPaste", "ClipboardPaste", "41", Cmd(Key.V, "V"), CommandSize.Large, describe: true)
            .Add(WriteCommandIds.Cut, "CmdCut", "Scissors", "42", Cmd(Key.X, "X"), describe: true)
            .Add(WriteCommandIds.Copy, "CmdCopy", "Copy", "43", Cmd(Key.C, "C"), describe: true)
            .Add(WriteCommandIds.SelectAll, "CmdSelectAll", "TextSelect", "44", Cmd(Key.A, "A"), describe: true);
        home.Group("GroupFont", "5")
            .Add(WriteCommandIds.Font, "CmdFormatFont", "Type", "51")
            .Add(WriteCommandIds.Size, "CmdFormatSize", "ALargeSmall", "52")
            .Add(WriteCommandIds.SizeUp, "CmdFormatSizeUp", "AArrowUp", "53")
            .Add(WriteCommandIds.SizeDown, "CmdFormatSizeDown", "AArrowDown", "54")
            .Add(WriteCommandIds.Bold, "CmdFormatBold", "Bold", "55", Cmd(Key.B, "B"), toggle: true)
            .Add(WriteCommandIds.Italic, "CmdFormatItalic", "Italic", "56", Cmd(Key.I, "I"), toggle: true)
            .Add(WriteCommandIds.Underline, "CmdFormatUnderline", "Underline", "57", Cmd(Key.U, "U"), toggle: true)
            .Add(WriteCommandIds.Strike, "CmdFormatStrike", "Strikethrough", "58", null, toggle: true)
            .Add(WriteCommandIds.Superscript, "CmdFormatSuperscript", "Superscript", "59", null, toggle: true)
            .Add(WriteCommandIds.Subscript, "CmdFormatSubscript", "Subscript", "5A", null, toggle: true)
            .Add(WriteCommandIds.SmallCaps, "CmdFormatSmallCaps", "CaseSensitive", "5B", null, toggle: true)
            .Add(WriteCommandIds.AllCaps, "CmdFormatAllCaps", "CaseUpper", "5C", null, toggle: true)
            .Add(WriteCommandIds.Color, "CmdFormatColor", "Palette", "5D")
            .Add(WriteCommandIds.Highlight, "CmdFormatHighlight", "Highlighter", "5E")
            .Add(WriteCommandIds.ClearDirect, "CmdFormatClearDirect", "RemoveFormatting", "5F")
            .Launcher(WriteCommandIds.FormattingPane);
        home.Group("GroupParagraph", "6")
            .Add(WriteCommandIds.AlignLeft, "CmdFormatAlignLeft", "AlignLeft", "61", Cmd(Key.L, "L"), toggle: true)
            .Add(WriteCommandIds.AlignCenter, "CmdFormatAlignCenter", "AlignCenter", "62", Cmd(Key.E, "E"), toggle: true)
            .Add(WriteCommandIds.AlignRight, "CmdFormatAlignRight", "AlignRight", "63", Cmd(Key.R, "R"), toggle: true)
            .Add(WriteCommandIds.Justify, "CmdFormatJustify", "AlignJustify", "64", Cmd(Key.J, "J"), toggle: true)
            .Add(WriteCommandIds.IndentLess, "CmdFormatIndentLess", "ListIndentDecrease", "65")
            .Add(WriteCommandIds.IndentMore, "CmdFormatIndentMore", "ListIndentIncrease", "66")
            .Add(WriteCommandIds.LineSpacing, "CmdFormatLineSpacing", "ListChevronsUpDown", "67")
            .Add(WriteCommandIds.SpaceBefore, "CmdFormatSpaceBefore", "ArrowUpToLine", "68")
            .Add(WriteCommandIds.SpaceAfter, "CmdFormatSpaceAfter", "ArrowDownToLine", "69")
            .Add(WriteCommandIds.KeepNext, "CmdFormatKeepNext", "Link", "6A", null, toggle: true)
            .Add(WriteCommandIds.KeepLines, "CmdFormatKeepLines", "Pin", "6B", null, toggle: true)
            .Add(WriteCommandIds.PageBreakBefore, "CmdFormatPageBreakBefore", "FileUp", "6C", null, toggle: true)
            .Add(WriteCommandIds.WidowControl, "CmdFormatWidowControl", "ListEnd", "6D", null, toggle: true)
            .Launcher(WriteCommandIds.FormattingPane);
        home.Group("GroupStyles", "7")
            .Add(WriteCommandIds.ParagraphStyle, "CmdFormatParagraphStyle", "Pilcrow", "71")
            .Add(WriteCommandIds.CharacterStyle, "CmdFormatCharacterStyle", "Baseline", "72")
            .Add(WriteCommandIds.UpdateStyle, "CmdFormatUpdateStyle", "RefreshCw", "73");
        home.Group("GroupLists", "8")
            .Add(WriteCommandIds.Bullets, "CmdBullets", "List", "81", null, toggle: true, describe: true)
            .Add(WriteCommandIds.Numbers, "CmdNumbers", "ListOrdered", "82", null, toggle: true, describe: true)
            .Add(WriteCommandIds.RestartNumbering, "CmdRestartNumbering", "ListRestart", "83", null, describe: true)
            .Add(WriteCommandIds.ContinueNumbering, "CmdContinueNumbering", "ListStart", "84", null, describe: true)
            .Add(WriteCommandIds.NumberHeadings, "CmdNumberHeadings", "Heading", "85", null, toggle: true, describe: true);
        home.Group("GroupOutline", "9")
            .Add(WriteCommandIds.MoveUp, "CmdMoveUp", "ChevronsUp", "91", AltShift(Key.Up, "Up"), describe: true, noMacShortcut: true)
            .Add(WriteCommandIds.MoveDown, "CmdMoveDown", "ChevronsDown", "92", AltShift(Key.Down, "Down"), describe: true, noMacShortcut: true)
            .Add(WriteCommandIds.Promote, "CmdPromote", "ArrowLeftToLine", "93", AltShift(Key.Left, "Left"), describe: true, noMacShortcut: true)
            .Add(WriteCommandIds.Demote, "CmdDemote", "ArrowRightToLine", "94", AltShift(Key.Right, "Right"), describe: true, noMacShortcut: true)
            .Launcher(WriteCommandIds.Outline);
        home.Group("GroupSearch", "2")
            .Add(WriteCommandIds.Search, "CmdSearch", "Search", "21", new WriteShortcut(Key.Q, "Q", WriteShortcutBase.Alt), CommandSize.Large, macShortcut: new WriteShortcut(Key.K, "K", Shift: true));

        var layout = new CatalogTab("TabLayout", WriteRibbon.LayoutLetter);
        layout.Group("GroupPageSetup", "1")
            .Add(WriteCommandIds.PageSize, "CmdPageSize", "Ruler", "11", describe: true)
            .Add(WriteCommandIds.PageMargins, "CmdPageMargins", "Frame", "12", describe: true)
            .Add(WriteCommandIds.PageOrientation, "CmdPageOrientation", "RotateCcwSquare", "13", describe: true)
            .Add(WriteCommandIds.PageColumns, "CmdPageColumns", "Columns2", "14", describe: true)
            .Add(WriteCommandIds.PageSetup, "CmdPageSetup", "FileSliders", "15", describe: true)
            .Launcher(WriteCommandIds.PageSetup);
        layout.Group("GroupSections", "2")
            .Add(WriteCommandIds.NumberPagesFrom, "CmdNumberPagesFrom", "ArrowDown01", "21", size: CommandSize.Large, describe: true)
            .Add(WriteCommandIds.SectionBreak, "CmdSectionBreak", "SeparatorHorizontal", "22", describe: true)
            .Add(WriteCommandIds.RemoveSection, "CmdRemoveSection", "FoldVertical", "23", describe: true)
            .Launcher(WriteCommandIds.SectionsPane);
        layout.Group("GroupHeaderFooter", "3")
            .Add(WriteCommandIds.InsertPageNumber, "CmdInsertPageNumber", "Hash", "31", describe: true)
            .Add(WriteCommandIds.DifferentFirstPage, "CmdDifferentFirstPage", "PanelTop", "32", toggle: true, describe: true)
            .Add(WriteCommandIds.LeftRightPages, "CmdLeftRightPages", "BookOpenText", "33", toggle: true, describe: true);

        // The Insert tab: the group Table (digit 1) has the grid, the group Picture (digit 2) the picture commands, the notes are digit 3, the links digit 4, the page break digit 5.
        var insert = new CatalogTab("TabInsert", WriteRibbon.InsertLetter);
        insert.Group("GroupTable", "1")
            .Add(WriteCommandIds.TableInsert, "CmdTableInsert", "Table", "11", size: CommandSize.Large, describe: true);
        insert.Group("GroupPicture", "2")
            .Add(WriteCommandIds.PictureInsert, "CmdPictureInsert", "ImagePlus", "21", size: CommandSize.Large, describe: true)
            .Add(WriteCommandIds.PictureProperties, "CmdPictureProperties", "SlidersHorizontal", "22", describe: true)
            .Add(WriteCommandIds.PictureWrap, "CmdPictureWrap", "TextWrap", "23", describe: true)
            .Add(WriteCommandIds.PictureReset, "CmdPictureReset", "ImageUpscale", "24", describe: true)
            .Add(WriteCommandIds.PictureDelete, "CmdPictureDelete", "ImageOff", "25", describe: true)
            .Launcher(WriteCommandIds.PictureProperties);
        insert.Group("GroupNotes", "3")
            .Add(WriteCommandIds.NoteFootnote, "CmdFootnote", "Asterisk", "31", describe: true)
            .Add(WriteCommandIds.NoteEndnote, "CmdEndnote", "BookOpen", "32", describe: true)
            .Add(WriteCommandIds.NoteBack, "CmdNoteBack", "CornerLeftUp", "33", describe: true);
        insert.Group("GroupLinks", "4")
            .Add(WriteCommandIds.LinkInsert, "CmdLinkInsert", "Link2", "41", Cmd(Key.K, "K"), describe: true)
            .Add(WriteCommandIds.LinkOpen, "CmdLinkOpen", "MousePointerClick", "42", describe: true)
            .Add(WriteCommandIds.LinkRemove, "CmdLinkRemove", "Unlink", "43", describe: true);
        insert.Group("GroupBreaks", "5")
            .Add(WriteCommandIds.PageBreak, "CmdPageBreak", "ScissorsLineDashed", "51", Cmd(Key.Enter, "Enter"), describe: true);

        // The Table tab (key tip T): always present, its commands disabled with a reason outside a table (the Layout tab's way: no tab appears or goes away).
        var table = new CatalogTab("TabTable", WriteRibbon.TableLetter);
        table.Group("GroupTableRows", "1")
            .Add(WriteCommandIds.TableRowAbove, "CmdTableRowAbove", "BetweenVerticalStart", "11", describe: true)
            .Add(WriteCommandIds.TableRowBelow, "CmdTableRowBelow", "BetweenVerticalEnd", "12", describe: true)
            .Add(WriteCommandIds.TableDeleteRows, "CmdTableDeleteRows", "ListX", "13", describe: true)
            .Add(WriteCommandIds.TableRowUp, "CmdTableRowUp", "MoveUp", "14", describe: true)
            .Add(WriteCommandIds.TableRowDown, "CmdTableRowDown", "MoveDown", "15", describe: true)
            .Add(WriteCommandIds.TableSelectRow, "CmdTableSelectRow", "GripHorizontal", "16", describe: true);
        table.Group("GroupTableColumns", "2")
            .Add(WriteCommandIds.TableColumnLeft, "CmdTableColumnLeft", "BetweenHorizontalStart", "21", describe: true)
            .Add(WriteCommandIds.TableColumnRight, "CmdTableColumnRight", "BetweenHorizontalEnd", "22", describe: true)
            .Add(WriteCommandIds.TableDeleteColumns, "CmdTableDeleteColumns", "Delete", "23", describe: true)
            .Add(WriteCommandIds.TableDistributeColumns, "CmdTableDistribute", "Columns3", "24", describe: true)
            .Add(WriteCommandIds.TableSelectColumn, "CmdTableSelectColumn", "GripVertical", "25", describe: true);
        table.Group("GroupTableCells", "3")
            .Add(WriteCommandIds.TableMerge, "CmdTableMerge", "TableCellsMerge", "31", describe: true)
            .Add(WriteCommandIds.TableSplit, "CmdTableSplit", "TableCellsSplit", "32", describe: true)
            .Add(WriteCommandIds.TableBorders, "CmdTableBorders", "Grid3x3", "33", describe: true)
            .Add(WriteCommandIds.TableShading, "CmdTableShading", "PaintBucket", "34", describe: true);
        table.Group("GroupTableWhole", "4")
            .Add(WriteCommandIds.TableProperties, "CmdTableProperties", "TableProperties", "41", describe: true)
            .Add(WriteCommandIds.TableHeaderRow, "CmdTableHeaderRow", "PanelTopDashed", "42", toggle: true, describe: true)
            .Add(WriteCommandIds.TableSelectTable, "CmdTableSelectTable", "Grid2x2", "43", describe: true)
            .Add(WriteCommandIds.TableDelete, "CmdTableDelete", "Trash2", "44", describe: true)
            .Launcher(WriteCommandIds.TableProperties);

        var view = new CatalogTab("TabView", "V");
        view.Group("GroupZoom", "1")
            .Add(WriteCommandIds.ZoomIn, "CmdZoomIn", "ZoomIn", "11", Cmd(Key.OemPlus, "+", anyShift: true, alternates: [Key.Add], repeat: true))
            .Add(WriteCommandIds.ZoomOut, "CmdZoomOut", "ZoomOut", "12", Cmd(Key.OemMinus, "-", anyShift: true, alternates: [Key.Subtract], repeat: true))
            .Add(WriteCommandIds.ActualSize, "CmdActualSize", "Percent", "13", Cmd(Key.D0, "0", alternates: [Key.NumPad0]), toggle: true)
            .Add(WriteCommandIds.FitWidth, "CmdFitWidth", "MoveHorizontal", "14", Cmd(Key.D1, "1", alternates: [Key.NumPad1]), toggle: true)
            .Add(WriteCommandIds.FitPage, "CmdFitPage", "Maximize", "15", Cmd(Key.D2, "2", alternates: [Key.NumPad2]), toggle: true);
        view.Group("GroupViews", "2")
            .Add(WriteCommandIds.PageView, "CmdPageView", "File", "21", toggle: true)
            .Add(WriteCommandIds.WritingView, "CmdWritingView", "PenLine", "22", toggle: true);
        view.Group("GroupPanes", "3")
            .Add(WriteCommandIds.Outline, "CmdOutline", "ListTree", "31", toggle: true)
            .Add(WriteCommandIds.FormattingPane, "CmdFormatting", "PanelRight", "32", toggle: true)
            .Add(WriteCommandIds.SectionsPane, "CmdSections", "Rows3", "33", toggle: true);
        view.Group("GroupSearch", "4")
            .Add(WriteCommandIds.FindOpen, "CmdFind", "TextSearch", "41", Cmd(Key.F, "F"), describe: true)
            .Add(WriteCommandIds.FindReplace, "CmdFindReplace", "Replace", "42", Cmd(Key.H, "H"), macShortcut: new WriteShortcut(Key.F, "F", Option: true), describe: true)
            .Add(WriteCommandIds.FindNext, "CmdFindNext", "ChevronDown", "43", new WriteShortcut(Key.F3, "F3", WriteShortcutBase.None, AllowsRepeat: true), macShortcut: new WriteShortcut(Key.G, "G", AllowsRepeat: true), describe: true)
            .Add(WriteCommandIds.FindPrevious, "CmdFindPrevious", "ChevronUp", "44", new WriteShortcut(Key.F3, "F3", WriteShortcutBase.None, AllowsRepeat: true, Shift: true), macShortcut: new WriteShortcut(Key.G, "G", AllowsRepeat: true, Shift: true), describe: true);

        // The References tab (key tip R): the group Captions (digit 2) holds the caption command and the group Links (digit 3) the bookmark and the cross-reference commands; the group Table of contents (digit 1) holds the two table of contents commands.
        var references = new CatalogTab("TabReferences", WriteRibbon.ReferencesLetter);
        references.Group("GroupToc", "1")
            .Add(WriteCommandIds.TocInsert, "CmdToc", "TableOfContents", "11", size: CommandSize.Large, describe: true)
            .Add(WriteCommandIds.TocRemove, "CmdTocRemove", "ListMinus", "12", describe: true);
        references.Group("GroupCaptions", "2")
            .Add(WriteCommandIds.CaptionInsert, "CmdCaption", "Captions", "21", size: CommandSize.Large, describe: true);
        references.Group("GroupLinks", "3")
            .Add(WriteCommandIds.BookmarkInsert, "CmdBookmark", "Bookmark", "31", size: CommandSize.Large, describe: true)
            .Add(WriteCommandIds.CrossReferenceInsert, "CmdCrossReference", "ExternalLink", "32", size: CommandSize.Large, describe: true);

        // The Review tab (key tip E, before View): the group Changes (digit 1) holds the two switches, accept and reject (one change, all, one author's) and the walk through the changes.
        var review = new CatalogTab("TabReview", WriteRibbon.ReviewLetter);
        review.Group("GroupChanges", "1")
            .Add(WriteCommandIds.ShowMarkup, "CmdShowMarkup", "Eye", "11", toggle: true, describe: true)
            .Add(WriteCommandIds.RevisionsPane, "CmdRevisionsPane", "FileDiff", "12", toggle: true, describe: true)
            .Add(WriteCommandIds.AcceptChange, "CmdAcceptChange", "Check", "13", describe: true)
            .Add(WriteCommandIds.RejectChange, "CmdRejectChange", "CircleX", "14", describe: true)
            .Add(WriteCommandIds.AcceptAll, "CmdAcceptAll", "CheckCheck", "15", describe: true)
            .Add(WriteCommandIds.RejectAll, "CmdRejectAll", "FileX", "16", describe: true)
            .Add(WriteCommandIds.AcceptAuthor, "CmdAcceptAuthor", "UserCheck", "17", describe: true)
            .Add(WriteCommandIds.RejectAuthor, "CmdRejectAuthor", "UserX", "18", describe: true)
            .Add(WriteCommandIds.NextChange, "CmdNextChange", "SkipForward", "19", describe: true)
            .Add(WriteCommandIds.PreviousChange, "CmdPreviousChange", "SkipBack", "1A", describe: true)
            .Launcher(WriteCommandIds.RevisionsPane);

        // The group Comments (digit 2): a new comment, a reply, resolve or reopen, delete, the walk through the threads, the comments pane and the author's name.
        review.Group("GroupComments", "2")
            .Add(WriteCommandIds.CommentAdd, "CmdCommentAdd", "MessageSquarePlus", "21", size: CommandSize.Large, describe: true)
            .Add(WriteCommandIds.CommentReply, "CmdCommentReply", "Reply", "22", describe: true)
            .Add(WriteCommandIds.CommentResolve, "CmdCommentResolve", "MessageSquareCheck", "23", describe: true)
            .Add(WriteCommandIds.CommentDelete, "CmdCommentDelete", "MessageSquareX", "24", describe: true)
            .Add(WriteCommandIds.CommentNext, "CmdCommentNext", "SquareChevronRight", "25", describe: true)
            .Add(WriteCommandIds.CommentPrevious, "CmdCommentPrevious", "SquareChevronLeft", "26", describe: true)
            .Add(WriteCommandIds.CommentPane, "CmdCommentPane", "MessageSquareText", "27", toggle: true, describe: true)
            .Add(WriteCommandIds.CommentAuthorName, "CmdCommentAuthorName", "UserPen", "28", describe: true)
            .Launcher(WriteCommandIds.CommentPane);

        // The group Proofing (digit 3): the spell check switch, the language of the selection, the walk through the marks, the suggestions of the word at the caret, Ignore all and Add to dictionary.
        review.Group("GroupProofing", "3")
            .Add(WriteCommandIds.SpellOn, "CmdSpellOn", "SpellCheck", "31", size: CommandSize.Large, toggle: true, describe: true)
            .Add(WriteCommandIds.SpellLanguage, "CmdSpellLanguage", "Languages", "32", describe: true)
            .Add(WriteCommandIds.SpellNext, "CmdSpellNext", "ArrowDownToDot", "33", describe: true)
            .Add(WriteCommandIds.SpellSuggestions, "CmdSpellSuggestions", "Lightbulb", "34", describe: true)
            .Add(WriteCommandIds.SpellIgnoreAll, "CmdSpellIgnoreAll", "EyeOff", "35", describe: true)
            .Add(WriteCommandIds.SpellAdd, "CmdSpellAdd", "BookPlus", "36", describe: true);

        Tabs = [home, insert, table, layout, references, review, view];
        Commands = Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).ToList();
    }

    /// <summary>The tabs of the ribbon, in order.</summary>
    public static IReadOnlyList<CatalogTab> Tabs { get; }

    /// <summary>Every command, in ribbon order.</summary>
    public static IReadOnlyList<CatalogCommand> Commands { get; }

    /// <summary>The command a key press stands for, or null. The command search is the frame's (it handles its own key) and the keys of undo, redo, the clipboard, select all, the page break, the link and the formatting commands are the page view's (a text box has its own Ctrl+C), so none of them is ever returned.</summary>
    public static CatalogCommand? Find(Key key, KeyModifiers modifiers, KeyModifiers command, bool? macOs = null)
    {
        var mac = macOs ?? OperatingSystem.IsMacOS();
        foreach (var candidate in Commands)
        {
            if (candidate.Id != WriteCommandIds.Search && !WriteCommandIds.IsEditing(candidate.Id) && !WriteCommandIds.IsFormatting(candidate.Id) && !WriteCommandIds.IsStructure(candidate.Id) && !WriteCommandIds.IsTable(candidate.Id) && !WriteCommandIds.IsPicture(candidate.Id) && !WriteCommandIds.IsBreak(candidate.Id) && !WriteCommandIds.IsLink(candidate.Id) && !WriteCommandIds.IsReview(candidate.Id) && !WriteCommandIds.IsComment(candidate.Id) && !WriteCommandIds.IsSpell(candidate.Id) && candidate.ShortcutFor(mac) is { } shortcut && shortcut.Matches(key, modifiers, command))
            {
                return candidate;
            }
        }

        return null;
    }

    // Alt and Shift with an arrow: the outline keys of Windows and Linux (never Ctrl+Alt, which is AltGr there); the Mac has none (see the decision of milestone 4.4a).
    private static WriteShortcut AltShift(Key key, string token) => new(key, token, WriteShortcutBase.Alt, Shift: true);

    private static WriteShortcut Cmd(Key key, string token, bool anyShift = false, Key[]? alternates = null, bool repeat = false) =>
        new(key, token, WriteShortcutBase.Command, anyShift, alternates, repeat);
}
