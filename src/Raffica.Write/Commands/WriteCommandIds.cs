using Raffica.Write.Editing;

namespace Raffica.Write.Commands;

/// <summary>The ids of the commands of Write (the ids are the ones the command search and the field codes use).</summary>
internal static class WriteCommandIds
{
    public const string New = "file.new";
    public const string Open = "file.open";
    public const string Save = "file.save";
    public const string SaveAs = "file.saveAs";
    public const string ExportPdf = "file.exportPdf";
    public const string Print = "file.print";
    public const string CloseTab = "file.close";
    public const string Settings = "app.settings";
    public const string Search = "app.search";
    public const string About = "app.about";
    public const string MakeDefaultApp = "app.default";
    public const string Update = "app.update";
    public const string PageView = "view.page";
    public const string WritingView = "view.writing";
    public const string ZoomIn = "view.zoomIn";
    public const string ZoomOut = "view.zoomOut";
    public const string ActualSize = "view.actualSize";
    public const string FitWidth = "view.fitWidth";
    public const string FitPage = "view.fitPage";
    public const string Outline = "view.outline";
    public const string Undo = EditingKeys.UndoCommand;
    public const string Redo = EditingKeys.RedoCommand;
    public const string Cut = EditingKeys.CutCommand;
    public const string Copy = EditingKeys.CopyCommand;
    public const string Paste = EditingKeys.PasteCommand;
    public const string SelectAll = "edit.selectAll";
    public const string FormattingPane = "view.formatting";
    public const string SectionsPane = "view.sections";
    public const string Bold = "format.bold";
    public const string Italic = "format.italic";
    public const string Underline = "format.underline";
    public const string Strike = "format.strike";
    public const string Superscript = "format.superscript";
    public const string Subscript = "format.subscript";
    public const string SmallCaps = "format.smallCaps";
    public const string AllCaps = "format.allCaps";
    public const string AlignLeft = "format.alignLeft";
    public const string AlignCenter = "format.alignCenter";
    public const string AlignRight = "format.alignRight";
    public const string Justify = "format.justify";
    public const string IndentMore = "format.indentMore";
    public const string IndentLess = "format.indentLess";
    public const string KeepNext = "format.keepNext";
    public const string KeepLines = "format.keepLines";
    public const string PageBreakBefore = "format.pageBreakBefore";
    public const string WidowControl = "format.widowControl";
    public const string ClearDirect = "format.clearDirect";
    public const string UpdateStyle = "format.updateStyle";
    public const string Font = "format.font";
    public const string Size = "format.size";
    public const string SizeUp = "format.sizeUp";
    public const string SizeDown = "format.sizeDown";
    public const string Color = "format.color";
    public const string Highlight = "format.highlight";
    public const string SpaceBefore = "format.spaceBefore";
    public const string SpaceAfter = "format.spaceAfter";
    public const string LineSpacing = "format.lineSpacing";
    public const string ParagraphStyle = "format.paragraphStyle";
    public const string CharacterStyle = "format.characterStyle";
    public const string NumberHeadings = "structure.numberHeadings";
    public const string Bullets = "list.bullets";
    public const string Numbers = "list.numbers";
    public const string RestartNumbering = "list.restart";
    public const string ContinueNumbering = "list.continue";
    public const string MoveUp = "outline.moveUp";
    public const string MoveDown = "outline.moveDown";
    public const string Promote = "outline.promote";
    public const string Demote = "outline.demote";
    public const string NumberPagesFrom = "section.numberFrom";
    public const string SectionBreak = "section.break";
    public const string RemoveSection = "section.remove";
    public const string DifferentFirstPage = "section.firstPage";
    public const string LeftRightPages = "section.leftRight";
    public const string PageSize = "page.size";
    public const string PageMargins = "page.margins";
    public const string PageOrientation = "page.orientation";
    public const string PageColumns = "page.columns";
    public const string PageSetup = "page.setup";
    public const string InsertPageNumber = "insert.pageNumber";
    public const string PageBreak = EditingKeys.PageBreakCommand;
    public const string LinkInsert = EditingKeys.LinkCommand;
    public const string LinkOpen = "link.open";
    public const string LinkRemove = "link.remove";
    public const string NoteFootnote = "note.footnote";
    public const string NoteEndnote = "note.endnote";
    public const string NoteBack = "note.back";
    public const string TableInsert = "table.insert";
    public const string TableRowAbove = "table.rowAbove";
    public const string TableRowBelow = "table.rowBelow";
    public const string TableColumnLeft = "table.colLeft";
    public const string TableColumnRight = "table.colRight";
    public const string TableDeleteRows = "table.deleteRows";
    public const string TableDeleteColumns = "table.deleteColumns";
    public const string TableDelete = "table.delete";
    public const string TableMerge = "table.merge";
    public const string TableSplit = "table.split";
    public const string TableBorders = "table.borders";
    public const string TableShading = "table.shading";
    public const string TableHeaderRow = "table.headerRow";
    public const string TableProperties = "table.properties";
    public const string TableDistributeColumns = "table.distributeColumns";
    public const string TableRowUp = "table.rowUp";
    public const string TableRowDown = "table.rowDown";
    public const string TableSelectRow = "table.selectRow";
    public const string TableSelectColumn = "table.selectColumn";
    public const string TableSelectTable = "table.selectTable";
    public const string PictureInsert = "picture.insert";
    public const string PictureProperties = "picture.properties";
    public const string PictureWrap = "picture.wrap";
    public const string PictureReset = "picture.reset";
    public const string PictureDelete = "picture.delete";
    public const string BookmarkInsert = "bookmark.insert";
    public const string CaptionInsert = "caption.insert";
    public const string CrossReferenceInsert = "xref.insert";
    public const string TocInsert = "toc.insert";
    public const string TocRemove = "toc.remove";
    public const string FindOpen = "find.open";
    public const string FindReplace = "find.replace";
    public const string FindNext = "find.next";
    public const string FindPrevious = "find.previous";
    public const string ShowMarkup = "review.showMarkup";
    public const string RevisionsPane = "review.revisionsPane";
    public const string AcceptChange = "review.accept";
    public const string RejectChange = "review.reject";
    public const string AcceptAll = "review.acceptAll";
    public const string RejectAll = "review.rejectAll";
    public const string AcceptAuthor = "review.acceptAuthor";
    public const string RejectAuthor = "review.rejectAuthor";
    public const string NextChange = "review.next";
    public const string PreviousChange = "review.previous";
    public const string CommentAdd = "comment.add";
    public const string CommentReply = "comment.reply";
    public const string CommentResolve = "comment.resolve";
    public const string CommentDelete = "comment.delete";
    public const string CommentNext = "comment.next";
    public const string CommentPrevious = "comment.previous";
    public const string CommentPane = "comment.pane";
    public const string CommentAuthorName = "comment.authorName";

    /// <summary>Turns the spell check on or off (the setting <c>Spelling</c>); a switch of the Proofing group of the Review tab.</summary>
    public const string SpellOn = "spell.on";

    /// <summary>Sets the language of the selection or of the word at the caret (a picker; the payload is a language tag).</summary>
    public const string SpellLanguage = "spell.language";

    /// <summary>Goes to the next word marked as misspelled.</summary>
    public const string SpellNext = "spell.next";

    /// <summary>Opens the suggestions of the misspelled word at the caret.</summary>
    public const string SpellSuggestions = "spell.suggestions";

    /// <summary>Stops marking the word at the caret until Write is closed.</summary>
    public const string SpellIgnoreAll = "spell.ignoreAll";

    /// <summary>Adds the word at the caret to the user dictionary.</summary>
    public const string SpellAdd = "spell.add";

    /// <summary>Whether the command belongs to the text (undo, redo, the clipboard and select all): the page view owns their keys, so the window never matches them itself.</summary>
    public static bool IsEditing(string id) => id.StartsWith("edit.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command formats the text (character, paragraph and style commands, <c>format.*</c>): like the edit commands they act on the selection of the page view, which owns their keys
    /// (a text box in a pane keeps its own Ctrl+B), so the window never matches them itself. The Formatting pane switch (<see cref="FormattingPane"/>) is a view command and not one of them.
    /// </summary>
    public static bool IsFormatting(string id) => id.StartsWith("format.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is one of the structure commands: the heading numbering switch, the list commands and the outline commands (move, promote, demote). Their keys (Alt+Shift with the arrows,
    /// Tab in a list) belong to the page view like the formatting keys, so the window never matches them itself; the facts that enable them are read through <see cref="StructureFacts"/>.
    /// </summary>
    public static bool IsStructure(string id) => id.StartsWith("structure.", StringComparison.Ordinal) || id.StartsWith("list.", StringComparison.Ordinal) || id.StartsWith("outline.", StringComparison.Ordinal);

    /// <summary>Whether the command is one of the four outline commands (they act on a heading: the one of the selected outline row, or the one at the caret).</summary>
    public static bool IsOutline(string id) => id.StartsWith("outline.", StringComparison.Ordinal);

    /// <summary>Whether the command is a value command: the ribbon picker that chooses the value passes it to the action as the payload (<see cref="CatalogCommand.TakesPayload"/>).</summary>
    public static bool TakesPayload(string id) => id is Font or Size or SizeUp or SizeDown or Color or Highlight or SpaceBefore or SpaceAfter or LineSpacing or ParagraphStyle or CharacterStyle
        or SectionBreak or PageSize or PageMargins or PageOrientation or PageColumns or InsertPageNumber
        or TableInsert or TableBorders or TableShading or TableProperties or PictureWrap or SpellLanguage;

    /// <summary>
    /// Whether the command is one of the section commands of the Layout tab: the page numbering, the section breaks, the header and footer switches, the page setup and the page number. They have no keys
    /// (the page view owns none of them); the facts that enable them are read through <see cref="SectionFactsSource"/>.
    /// </summary>
    public static bool IsSection(string id) => id.StartsWith("section.", StringComparison.Ordinal) || id.StartsWith("page.", StringComparison.Ordinal) || id == InsertPageNumber;

    /// <summary>
    /// Whether the command is one of the link commands (<c>link.*</c>: the Links group of the Insert tab): insert or edit, open and remove. The key of the first belongs to the page view, so the window never matches it itself;
    /// the facts that enable them are read through <see cref="LinkFactsSource"/>.
    /// </summary>
    public static bool IsLink(string id) => id.StartsWith("link.", StringComparison.Ordinal);

    /// <summary>Whether the command is a break command of the Insert tab (<c>insert.pageBreak</c>): its key belongs to the page view, so the window never matches it itself.</summary>
    public static bool IsBreak(string id) => id == PageBreak;

    /// <summary>
    /// Whether the command is one of the note commands of the Insert tab: a footnote, an endnote and Back to the text. They have no keys (Esc in a note and a double click on a reference or a note number
    /// do the same as Back and the jump); the facts that enable them are read through <see cref="ObjectFactsSource"/>.
    /// </summary>
    public static bool IsNote(string id) => id.StartsWith("note.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is one of the table commands (<c>table.*</c>: the grid of the Insert tab and the Table tab). They have no keys of their own (Tab and Shift+Tab in a cell belong to the page view); the facts
    /// that enable them are read through <see cref="TableFactsSource"/>.
    /// </summary>
    public static bool IsTable(string id) => id.StartsWith("table.", StringComparison.Ordinal);

    /// <summary>Whether the command needs the widths the page layout draws (Distribute columns and Table properties): the writing view draws a table at another width, so these two need the page view.</summary>
    public static bool NeedsDrawnWidths(string id) => id is TableDistributeColumns or TableProperties;

    /// <summary>
    /// Whether the command is one of the picture commands (<c>picture.*</c>: the Picture group of the Insert tab). They have no keys of their own (Delete and Backspace with a picture selected, the arrows and Esc belong to the page view);
    /// the facts that enable them are read through <see cref="PictureFactsSource"/>.
    /// </summary>
    public static bool IsPicture(string id) => id.StartsWith("picture.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is one of the bookmark commands (<c>bookmark.*</c>: the Links group of the References tab). They have no keys; the facts that enable them are read through <see cref="ObjectFactsSource"/>
    /// (a prefix document is the only place that refuses, the card says the rest).
    /// </summary>
    public static bool IsBookmark(string id) => id.StartsWith("bookmark.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is the caption command (<c>caption.insert</c>: the Captions group of the References tab). It has no key; the facts that enable it (a prefix document, a caret in a table of contents or a place that takes no
    /// caption) are read through <see cref="FieldFactsSource"/>.
    /// </summary>
    public static bool IsCaption(string id) => id.StartsWith("caption.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is the cross-reference command (<c>xref.insert</c>: the Links group of the References tab). It has no key; the facts that enable it (a prefix document, a caret in a table of contents or in a one-line
    /// content control) are read through <see cref="FieldFactsSource"/>.
    /// </summary>
    public static bool IsCrossReference(string id) => id.StartsWith("xref.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is one of the table of contents commands (<c>toc.insert</c> and <c>toc.remove</c>: the Table of contents group of the References tab). They have no keys; the facts that enable them (a prefix document, a caret in
    /// a table of contents or a place that takes none, a caret outside one for Remove) are read through <see cref="FieldFactsSource"/>.
    /// </summary>
    public static bool IsToc(string id) => id.StartsWith("toc.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is one of the find commands (<c>find.*</c>: the Search group of the View tab): find, find and replace, the next and the previous hit. Their keys are the window's, so they also work from the
    /// find bar; they need no facts of the selection.
    /// </summary>
    public static bool IsFind(string id) => id.StartsWith("find.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the command is one of the Review commands (<c>review.*</c>: the Changes group of the Review tab). They have no keys; the facts that enable the eight that act on revisions are read through
    /// <see cref="ReviewFactsSource"/>, and the two switches (show markup, the revisions pane) need a document only (the pane also its own readiness).
    /// </summary>
    public static bool IsReview(string id) => id.StartsWith("review.", StringComparison.Ordinal);

    /// <summary>Whether the command is one of the two switches of the Review tab (the markup and the revisions pane): they change what is shown, never the document.</summary>
    public static bool IsReviewSwitch(string id) => id is ShowMarkup or RevisionsPane;

    /// <summary>
    /// Whether the command is one of the comment commands (<c>comment.*</c>: the Comments group of the Review tab). They have no keys; the facts that enable the six that act on the document are read through
    /// <see cref="CommentFactsSource"/>, and the two that do not (the comments pane, the author's name) need a document only.
    /// </summary>
    public static bool IsComment(string id) => id.StartsWith("comment.", StringComparison.Ordinal);

    /// <summary>Whether the command is one of the two comment commands that change no document: the comments pane and the author's name.</summary>
    public static bool IsCommentSwitch(string id) => id is CommentPane or CommentAuthorName;

    /// <summary>Whether the command is one of the spelling commands (<c>spell.*</c>: the Proofing group of the Review tab). They have no keys (the page view opens the menu on the platform's context keys); the facts that enable them are read through <see cref="SpellFactsSource"/>.</summary>
    public static bool IsSpell(string id) => id.StartsWith("spell.", StringComparison.Ordinal);

    /// <summary>Whether the command is one of the spelling commands that change no document: the switch.</summary>
    public static bool IsSpellSwitch(string id) => id == SpellOn;
}
