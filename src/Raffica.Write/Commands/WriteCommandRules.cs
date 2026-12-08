using Raffica.Core.Viewing;
using Raffica.Write.Editing;

namespace Raffica.Write.Commands;

/// <summary>
/// When a command may run: Open, Settings, the command search, About, the default app and the update check always; the others need a document. The zoom commands also have limits (the range of
/// <see cref="ZoomSteps"/>) and the outline waits for its pane; each disabled command has its reason, so nothing is dimmed silently. The window gives the
/// questions; the rules themselves know nothing of the UI.
/// </summary>
/// <remarks>
/// The edit commands (undo, redo, cut, copy, paste, select all) follow <see cref="EditCommandState"/>. While the document is still opening or editing failed all of them are
/// disabled. While a save runs undo, redo and paste stay enabled (they are operations of the session and are queued like typing, replayed in order when the save ends);
/// cut, copy and select all are disabled because they read the selection now and a queued one could not tell the clipboard what it took. Cut and copy need a selection (a
/// caret is none); undo and redo need a step. An empty clipboard is no disabled state: the clipboard is read asynchronously, so paste is always offered when the document can be
/// edited and does nothing when there is nothing to paste. The formatting commands (<see cref="WriteCommandIds.IsFormatting"/>) are blocked in the same way and queue during a save like typing;
/// beyond that Update style to match needs one defined style and something to move, the paragraph and character style pickers need styles in the file and Clear direct formatting needs
/// formatting to clear. The Formatting pane switch needs a document only.
/// </remarks>
/// <param name="hasDocument">Whether a document tab is open.</param>
/// <param name="zoom">The zoom of the view of the active tab (1 = 100 %).</param>
/// <param name="outlineAvailable">Whether the outline pane exists (the step that builds it says yes).</param>
/// <param name="editState">What the edit commands need to know of the active tab; null reads as a tab that can be edited, with a selection and history.</param>
/// <param name="saveState">What Save and Save as need to know of the active tab; null reads as a document with changes that can be saved.</param>
/// <param name="isClosing">Whether the window is closing (New document is the only command that then says so; null: never).</param>
/// <param name="formatFacts">The facts about the selection that Clear direct formatting, the style pickers and Update style to match need; asked only when one of those commands is (and only while editing is not blocked), so the state of the other commands never pays for them; null keeps the facts of <paramref name="editState"/>.</param>
/// <param name="structureFacts">The facts a structure command (lists, heading numbering, outline) needs for the selection, by command id (only that command's part is filled, so the other reads never happen); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="sectionFacts">The facts a section command of the Layout tab needs at the caret, by command id (the caret's section, a prefix document, where the caret is); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="objectFacts">The facts a note command of the Insert tab needs at the caret, by command id (the writing view, a prefix document, where the caret is); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="breakFacts">Why the page break is refused at the selection (see <see cref="BreakFactsSource"/>); asked only when that command is (and only while editing is not blocked); null reads as a document where it is offered.</param>
/// <param name="linkFacts">Why a link command is refused at the selection, by command id (see <see cref="LinkFactsSource"/>); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="tableFacts">The facts a table command needs at the caret or on the selected cells, by command id (a prefix document, the writing view for the width commands, the cell the caret is in, the refusal of the editor); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="pictureFacts">The facts a picture command of the Insert tab needs at the caret or on the selected picture, by command id (a prefix document, whether a picture is selected, the refusal of the editor); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="reviewFacts">Why a Review command that acts on revisions cannot run at the caret, by command id (see <see cref="ReviewFactsSource"/>); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="commentFacts">What stands in the way of a comment command that acts on the document, by command id (see <see cref="CommentFactsSource"/>); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="spellFacts">Why a spelling command cannot run at the caret, by command id (see <see cref="SpellFactsSource"/>); asked only when one of those commands is (and only while editing is not blocked); null reads as a document where every one of them is offered.</param>
/// <param name="exportState">What Export as PDF and Print need to know: a fault of the tab, a running save, a running print or export of the window; null reads as a document that can be exported and printed.</param>
/// <param name="printAvailable">Whether the system can print (false: CUPS is missing); null reads as a system that can.</param>
internal sealed class WriteCommandRules(Func<bool> hasDocument, Func<double> zoom, Func<bool>? outlineAvailable = null, Func<EditCommandState>? editState = null, Func<SaveCommandState>? saveState = null, Func<FormatFacts>? formatFacts = null, Func<bool>? isClosing = null, Func<string, StructureFacts>? structureFacts = null, Func<string, SectionCommandFacts>? sectionFacts = null, Func<string, ObjectCommandFacts>? objectFacts = null, Func<string, TableCommandFacts>? tableFacts = null, Func<string, PictureCommandFacts>? pictureFacts = null, Func<BreakRefusal?>? breakFacts = null, Func<string, LinkBlock>? linkFacts = null, Func<string, ReviewRefusal?>? reviewFacts = null, Func<string, CommentAsk>? commentFacts = null, Func<string, Spelling.SpellRefusal>? spellFacts = null, Func<ExportCommandState>? exportState = null, Func<bool>? printAvailable = null)
{
    private const double Tolerance = 1e-9;

    private EditCommandState State => editState?.Invoke() ?? new EditCommandState(null, true, true, true);

    // The state for a formatting command: the facts are read only for the commands that need them and only while editing is not blocked (a save queues formatting, so the model is not read then).
    private EditCommandState FormatState(string id)
    {
        var state = State;
        if (formatFacts is null || state.Blocked is not null || id is not (WriteCommandIds.ClearDirect or WriteCommandIds.ParagraphStyle or WriteCommandIds.CharacterStyle or WriteCommandIds.UpdateStyle))
        {
            return state;
        }

        var facts = formatFacts();
        return state with { HasStylesPart = facts.HasStylesPart, StyleDefined = facts.StyleDefined, StyleMixed = facts.StyleMixed, HasOverrides = facts.HasOverrides, CanUpdateStyle = facts.CanUpdateStyle };
    }

    private SaveCommandState SaveState => saveState?.Invoke() ?? new SaveCommandState(hasDocument(), false, false, false, false, true);

    private ExportCommandState ExportState => exportState?.Invoke() ?? new ExportCommandState(hasDocument(), false, false, false);

    /// <summary>Whether the command may run now (not counting whether an action is wired behind it).</summary>
    public bool Allows(string id) => id switch
    {
        WriteCommandIds.New => isClosing?.Invoke() != true,
        WriteCommandIds.Open or WriteCommandIds.Settings or WriteCommandIds.Search or WriteCommandIds.About or WriteCommandIds.Update or WriteCommandIds.MakeDefaultApp => true,
        WriteCommandIds.ZoomIn => hasDocument() && zoom() < ZoomSteps.Max - Tolerance,
        WriteCommandIds.ZoomOut => hasDocument() && zoom() > ZoomSteps.Min + Tolerance,
        WriteCommandIds.Outline => hasDocument() && outlineAvailable?.Invoke() == true,
        WriteCommandIds.Save => SaveState.Refusal(saveAs: false) is null,
        WriteCommandIds.SaveAs => SaveState.Refusal(saveAs: true) is null,
        WriteCommandIds.ExportPdf => hasDocument() && ExportState.Reason() is null,
        WriteCommandIds.Print => hasDocument() && ExportState.PrintReason(printAvailable?.Invoke() ?? true) is null,
        _ when WriteCommandIds.IsEditing(id) => hasDocument() && EditReason(id, State) is null,
        _ when WriteCommandIds.IsFormatting(id) => hasDocument() && FormatReason(id, FormatState(id)) is null,
        _ when WriteCommandIds.IsStructure(id) => hasDocument() && StructureReason(id) is null,
        _ when WriteCommandIds.IsSection(id) => hasDocument() && SectionReason(id) is null,
        _ when WriteCommandIds.IsBreak(id) => hasDocument() && BreakReason() is null,
        _ when WriteCommandIds.IsLink(id) => hasDocument() && LinkReason(id) is null,
        _ when WriteCommandIds.IsNote(id) => hasDocument() && NoteReason(id) is null,
        _ when WriteCommandIds.IsBookmark(id) => hasDocument() && BookmarkReason(id) is null,
        _ when WriteCommandIds.IsCaption(id) => hasDocument() && CaptionReason(id) is null,
        _ when WriteCommandIds.IsCrossReference(id) => hasDocument() && CrossReferenceReason(id) is null,
        _ when WriteCommandIds.IsToc(id) => hasDocument() && TocReason(id) is null,
        _ when WriteCommandIds.IsFind(id) => hasDocument() && FindReason(id) is null,
        _ when WriteCommandIds.IsReview(id) => hasDocument() && ReviewReason(id) is null,
        _ when WriteCommandIds.IsComment(id) => hasDocument() && CommentReason(id) is null,
        _ when WriteCommandIds.IsSpell(id) => hasDocument() && SpellReason(id) is null,
        _ when WriteCommandIds.IsTable(id) => hasDocument() && TableReason(id) is null,
        _ when WriteCommandIds.IsPicture(id) => hasDocument() && PictureReason(id) is null,
        _ => hasDocument(),
    };

    /// <summary>
    /// Why the command is disabled, in the UI language, when there is something to tell (null otherwise). With a document open every disabled command has a
    /// reason; without one the start view shows no commands, so nothing is told.
    /// </summary>
    public string? ReasonFor(string id)
    {
        if (id == WriteCommandIds.New)
        {
            return Allows(id) ? null : WriteStrings.ReasonClosing;
        }

        if (!hasDocument() || Allows(id))
        {
            return null;
        }

        if (WriteCommandIds.IsEditing(id))
        {
            return EditReason(id, State);
        }

        if (WriteCommandIds.IsFormatting(id))
        {
            return FormatReason(id, FormatState(id));
        }

        if (WriteCommandIds.IsStructure(id))
        {
            return StructureReason(id);
        }

        if (WriteCommandIds.IsSection(id))
        {
            return SectionReason(id);
        }

        if (WriteCommandIds.IsBreak(id))
        {
            return BreakReason();
        }

        if (WriteCommandIds.IsLink(id))
        {
            return LinkReason(id);
        }

        if (WriteCommandIds.IsNote(id))
        {
            return NoteReason(id);
        }

        if (WriteCommandIds.IsBookmark(id))
        {
            return BookmarkReason(id);
        }

        if (WriteCommandIds.IsCaption(id))
        {
            return CaptionReason(id);
        }

        if (WriteCommandIds.IsCrossReference(id))
        {
            return CrossReferenceReason(id);
        }

        if (WriteCommandIds.IsToc(id))
        {
            return TocReason(id);
        }

        if (WriteCommandIds.IsFind(id))
        {
            return FindReason(id);
        }

        if (WriteCommandIds.IsComment(id))
        {
            return CommentReason(id);
        }

        if (WriteCommandIds.IsSpell(id))
        {
            return SpellReason(id);
        }

        if (WriteCommandIds.IsReview(id))
        {
            return ReviewReason(id);
        }

        if (WriteCommandIds.IsTable(id))
        {
            return TableReason(id);
        }

        if (WriteCommandIds.IsPicture(id))
        {
            return PictureReason(id);
        }

        return id switch
        {
            WriteCommandIds.Save => SaveReason(SaveState.Refusal(saveAs: false), saveAs: false),
            WriteCommandIds.SaveAs => SaveReason(SaveState.Refusal(saveAs: true), saveAs: true),
            WriteCommandIds.ExportPdf => ExportState.Reason(),
            WriteCommandIds.Print => ExportState.PrintReason(printAvailable?.Invoke() ?? true),
            WriteCommandIds.ZoomIn => WriteStrings.ReasonZoomMax,
            WriteCommandIds.ZoomOut => WriteStrings.ReasonZoomMin,
            WriteCommandIds.Outline => WriteStrings.ReasonOutlineSoon,
            _ => null,
        };
    }

    /// <summary>The words for a refusal of Save or Save as in the UI language (null for none and for "no document", which the start view needs no words for).</summary>
    internal static string? SaveReason(SaveRefusal? refusal, bool saveAs) => refusal switch
    {
        SaveRefusal.StillOpening => WriteStrings.ReasonEditOpening,
        SaveRefusal.Running => WriteStrings.ReasonEditSaving,
        SaveRefusal.Printing => WriteStrings.ReasonEditPrinting,
        SaveRefusal.NothingToSave => WriteStrings.ReasonNothingToSave,
        SaveRefusal.Unavailable => saveAs ? WriteStrings.ReasonSaveAsFaulted : WriteStrings.ReasonSaveFaulted,
        _ => null,
    };

    // The reason a formatting command is disabled, or null when it may run. The block comes first (a save queues formatting like typing, so it never disables it), then the facts of the selection.
    private static string? FormatReason(string id, EditCommandState state)
    {
        switch (state.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            default:
                break;
        }

        return id switch
        {
            WriteCommandIds.ClearDirect when !state.HasOverrides => WriteStrings.ReasonNoFormattingToClear,
            WriteCommandIds.ParagraphStyle or WriteCommandIds.CharacterStyle when !state.HasStylesPart => WriteStrings.ReasonNoStyles,
            WriteCommandIds.UpdateStyle when state.StyleMixed => WriteStrings.ReasonStyleMixed,
            WriteCommandIds.UpdateStyle when !state.HasStylesPart || !state.StyleDefined => WriteStrings.ReasonStyleNotDefined,
            WriteCommandIds.UpdateStyle when !state.CanUpdateStyle => WriteStrings.ReasonNothingToUpdate,
            _ => null,
        };
    }

    // The reason a structure command (lists, heading numbering, outline) is disabled, or null when it may run. The block comes first, a save included (the target of an outline command is read from
    // the model as it is now), then the facts of the selection; the facts are read only while editing is not blocked.
    private string? StructureReason(string id)
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        var facts = structureFacts?.Invoke(id) ?? StructureFacts.Permissive;
        var list = facts.List;
        return id switch
        {
            WriteCommandIds.Bullets or WriteCommandIds.Numbers when list.ToggleReason != ListReason.None => StructureWording.ListReasonText(list.ToggleReason),
            WriteCommandIds.RestartNumbering when !list.CanRestart => StructureWording.ListReasonText(list.RestartReason),
            WriteCommandIds.ContinueNumbering when !list.CanContinue => StructureWording.ListReasonText(list.ContinueReason),
            WriteCommandIds.NumberHeadings when facts.Headings == HeadingNumberingState.Unavailable => WriteStrings.ReasonNoHeadingStyles,
            WriteCommandIds.MoveUp when facts.MoveUp != OutlineReason.None => StructureWording.OutlineReasonText(facts.MoveUp, id),
            WriteCommandIds.MoveDown when facts.MoveDown != OutlineReason.None => StructureWording.OutlineReasonText(facts.MoveDown, id),
            WriteCommandIds.Promote when facts.Promote != OutlineReason.None => StructureWording.OutlineReasonText(facts.Promote, id),
            WriteCommandIds.Demote when facts.Demote != OutlineReason.None => StructureWording.OutlineReasonText(facts.Demote, id),
            _ => null,
        };
    }

    // The reason a section command of the Layout tab is disabled, or null when it may run. The block comes first, a save included (the commands read the caret's section from the model as it is now),
    // then what the caret's place says (a prefix document, a caret outside the body, no marker to remove); the facts are read only while editing is not blocked.
    private string? SectionReason(string id)
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return SectionWording.ReasonText((sectionFacts?.Invoke(id) ?? SectionCommandFacts.Permissive).Block);
    }

    // The reason a link command is disabled, or null when it may run. The block comes first, a save included (the commands read the link of the selection from the model as it is now), then what the selection says
    // (no link to open or remove, or the editor's refusal); the facts are read only while editing is not blocked.
    private string? LinkReason(string id)
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        var block = linkFacts?.Invoke(id) ?? default;
        return block.Refusal is { } refusal ? LinkWording.ReasonText(refusal) : block.NoLink ? WriteStrings.ReasonLinkNone : null;
    }

    // The reason the page break is disabled, or null when it may run. The block comes first, a save included (a page break is placed from the model as it is now; the line break of Shift+Enter is typing and is queued),
    // then what the selection says; the facts are read only while editing is not blocked.
    private string? BreakReason()
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return breakFacts?.Invoke() is { } refusal ? BreakWording.ReasonText(refusal) : null;
    }

    // The reason a note command of the Insert tab is disabled, or null when it may run. The block comes first, a save included (the commands read the caret's place from the model as it is now), then what
    // the place says (the writing view, a prefix document, a header, a footer, a comment, a note or a plain-text control for a new note; a caret outside a note for Back); the facts are read only while editing is not blocked.
    private string? NoteReason(string id)
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return ObjectWording.ReasonText((objectFacts?.Invoke(id) ?? ObjectCommandFacts.Permissive).Block);
    }

    // The reason the bookmark command (the Links group of the References tab) is disabled, or null when it may run. The block comes first, a save included (the card lists and changes the bookmarks of the model as it is
    // now), then the prefix document; what a name or a selection lacks is the card's to say, never a disabled command.
    private string? BookmarkReason(string id)
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return ObjectWording.ReasonText((objectFacts?.Invoke(id) ?? ObjectCommandFacts.Permissive).Block);
    }

    // The reason the caption command (the Captions group of the References tab) is disabled, or null when it may run. The same ladder as the bookmark command: the block first, a save included (the caption is placed
    // from the model as it is now), then what the place says (a prefix document, a caret in a table of contents, a header, a footer, a note, a comment or a one-line content control); the facts are read only while editing
    // is not blocked. What the card asks (the label, the text, the chapter number) is the card's to say, never a disabled command.
    private string? CaptionReason(string id) => BookmarkReason(id);

    // The reason the cross-reference command (the Links group of the References tab) is disabled, or null when it may run: the same ladder (the block first, a save included, then what the place says); what the card asks for
    // (a type, a target, a choice) is the card's to say, never a disabled command.
    private string? CrossReferenceReason(string id) => BookmarkReason(id);

    // The reason a table of contents command (the Table of contents group of the References tab) is disabled, or null when it may run: the same ladder (the block first, a save included, then what the place says: a prefix
    // document, a caret in a table of contents or a place that takes none for Insert, a caret outside a table of contents for Remove); what the card asks for (the levels, the kind) is the card's to say, never a disabled command.
    private string? TocReason(string id) => BookmarkReason(id);

    // The reason a find command is disabled, or null when it may run. A failed session takes none. Find itself is offered while the file is still opening (the bar waits for it) and while a save runs; going to a hit
    // moves the selection and so waits for the end of a save, and the replace row is offered only where the document can be edited now.
    private string? FindReason(string id) => State.Blocked switch
    {
        EditBlockedReason.Faulted => WriteStrings.EditUnavailable,
        EditBlockedReason.StillOpening when id == WriteCommandIds.FindReplace => WriteStrings.ReasonEditOpening,
        EditBlockedReason.Saving when id != WriteCommandIds.FindOpen => WriteStrings.ReasonEditSaving,
        EditBlockedReason.Printing when id != WriteCommandIds.FindOpen => WriteStrings.ReasonEditPrinting,
        _ => null,
    };

    // The reason a Review command is disabled, or null when it may run. The two switches (the markup and the pane) change what is shown and need a document only. The commands that resolve changes or walk through them
    // read the model as it is now: the block comes first, a save included, then what the caret and the document say (a prefix document, no change in the document, no change at the caret); the facts are read only while editing is not blocked.
    private string? ReviewReason(string id)
    {
        if (id is WriteCommandIds.ShowMarkup or WriteCommandIds.RevisionsPane)
        {
            return null;
        }

        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return reviewFacts?.Invoke(id) is { } refusal ? ReviewWording.ReasonText(refusal) : null;
    }

    // The reason a comment command is disabled, or null when it may run. The pane and the author's name change what is shown or the settings, never the document, and need a document only. The others read the model as it is now:
    // the block comes first, a save included, then what the editor and the document say (a prefix document, where a comment cannot go, no comment, none at the caret); the facts are read only while editing is not blocked.
    private string? CommentReason(string id)
    {
        if (WriteCommandIds.IsCommentSwitch(id))
        {
            return null;
        }

        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return commentFacts is null ? null : CommentAskWording.ReasonText(commentFacts(id));
    }

    // The reason a spelling command is disabled, or null when it may run. The switch changes a setting and needs a document only. The others come after the block (a save included: the commands read the model as it is
    // now), then what the place says (a prefix document, the check off, a caret that is in no marked word or touches no word); the facts are read only while editing is not blocked.
    private string? SpellReason(string id)
    {
        if (WriteCommandIds.IsSpellSwitch(id))
        {
            return null;
        }

        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return spellFacts is null ? null : Spelling.SpellWording.ReasonText(spellFacts(id));
    }

    // The reason a table command (the grid of the Insert tab and the Table tab) is disabled, or null when it may run. The block comes first, a save included (the commands read the cells from the model as it is
    // now), then what the place says (a prefix document, the writing view for the width commands, a caret outside a table, the editor's refusal); the facts are read only while editing is not blocked.
    private string? TableReason(string id)
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return TableWording.ReasonText(tableFacts?.Invoke(id) ?? TableCommandFacts.Permissive);
    }

    // The reason a picture command (the Picture group of the Insert tab) is disabled, or null when it may run. The block comes first, a save included (the commands read the picture from the model as it is now),
    // then what the place says (a prefix document, no picture selected, the editor refusal); the facts are read only while editing is not blocked.
    private string? PictureReason(string id)
    {
        switch (State.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return PictureWording.ReasonText(pictureFacts?.Invoke(id) ?? PictureCommandFacts.Permissive);
    }

    // The reason an edit command is disabled, or null when it may run. The block comes first (it holds for every command), then what the command itself needs.
    private static string? EditReason(string id, EditCommandState state)
    {
        var queued = id is WriteCommandIds.Undo or WriteCommandIds.Redo or WriteCommandIds.Paste;
        switch (state.Blocked)
        {
            case EditBlockedReason.StillOpening:
                return WriteStrings.ReasonEditOpening;
            case EditBlockedReason.Faulted:
                return WriteStrings.EditUnavailable;
            case EditBlockedReason.Saving when !queued:
                return WriteStrings.ReasonEditSaving;
            case EditBlockedReason.Printing when !queued:
                return WriteStrings.ReasonEditPrinting;
            default:
                break;
        }

        return id switch
        {
            WriteCommandIds.Undo when !state.CanUndo => WriteStrings.ReasonNothingToUndo,
            WriteCommandIds.Redo when !state.CanRedo => WriteStrings.ReasonNothingToRedo,
            WriteCommandIds.Cut or WriteCommandIds.Copy when !state.HasSelection => WriteStrings.ReasonNoSelection,
            _ => null,
        };
    }
}
