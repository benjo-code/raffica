using Avalonia;
using Avalonia.Input;
using Raffica.Core.Text;
using Raffica.Hosting;
using Raffica.Write.Commands;
using Raffica.Write.Editing;
using Raffica.Write.Model;
using DocumentLayout = Raffica.Write.Layout.DocumentLayout;
using TextPosition = Raffica.Write.Model.TextPosition;

namespace Raffica.Write.Viewing;

/// <summary>What the Link card was opened for: its content and the selection of the moment as <see cref="TextEditor.InOneParagraph"/> gives it (a link that is changed is the one that holds it).</summary>
internal sealed record LinkCardPlan(LinkEditContext Context, TextRange Selection);

/// <summary>
/// The links of the page view: the Link card's content and its answer (each change is one <see cref="EditSession.Apply"/> through <see cref="ApplyGuarded"/>), Open link and Remove link, and following a link with the pointer.
/// </summary>
/// <remarks>
/// A click follows a link only with the command key (Ctrl, Cmd on macOS) and only on its characters: the hit test snaps to the nearest place, so the point is checked against the boxes of the link's text. A place in the
/// document is shown at once; an address that Write opens is shown in full first (<see cref="ConfirmOpenLink"/>) and reaches <see cref="LinkLauncher"/> only after Open; every other target says that Write does not open it.
/// While a confirmation is up no second one is asked. The hand cursor shows while the command key is held over a link; a pointer that moves without the key reads nothing of the model. While a save runs or the document
/// cannot be edited, a command click is an ordinary click. A command that finds nothing to do says why through <see cref="StructureNote"/>, never silently, and no note holds an address or text of the document.
/// </remarks>
internal sealed partial class PageView
{
    private bool _followKeyHeld;
    private bool _confirmingLink;
    private (WordDocument Model, TextEditor Editor)? _linkReader;

    /// <summary>Shows an address in full and answers whether to open it; the window sets it. Null (a view alone): nothing is opened.</summary>
    internal Func<ExternalLink, Task<bool>>? ConfirmOpenLink { get; set; }

    /// <summary>Opens an address with the system; a test puts its own in. It is called only for a confirmed address, with exactly the string that was shown.</summary>
    internal Action<Uri> LinkLauncher { get; set; } = SystemLauncher.Open;

    /// <summary>How many times the model was asked for the link under a point (tests; 0 while the pointer moves without the command key).</summary>
    internal int LinkLookups { get; private set; }

    private KeyModifiers FollowModifier => MacOsKeys ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>What the Link card shows for the selection, read from the model now; null where no link can be made or changed (a note says why).</summary>
    internal LinkCardPlan? PrepareLinkCard()
    {
        if (LinkCommandSession() is not { } found)
        {
            return null;
        }

        var (session, selection) = found;
        try
        {
            var editor = session.Editor;
            var link = LinkFactsSource.LinkOf(editor, selection);
            var refusal = link is null ? editor.RefusalForLink(selection) : editor.RefusalForExistingLink(selection.Start);
            if (refusal is { } refused)
            {
                StructureNote?.Invoke(LinkWording.ReasonText(refused));
                return null;
            }

            // The labels of numbered headings come from the field host of the tab; a tab that follows no fields (a measurement run) offers no places.
            var places = _tab.RefreshesFields ? editor.LinkPlaces(_tab.EnsureFields().Host) : [];
            var context = link is null
                ? new LinkEditContext(editor.LinkSiteText(selection) ?? string.Empty, string.Empty, null, Editing: false, places, editor.LinkTextIsFixed(selection))
                : new LinkEditContext(
                    ParagraphProjection.Build(link.Paragraph, session.ProjectionHostFor(link.Story, link.Paragraph)).Text[link.Start..link.End], link.Address ?? string.Empty, link.Anchor, Editing: true, places,
                    editor.ExistingLinkTextIsFixed(selection.Start));
            return new LinkCardPlan(context, selection);
        }
        catch (StalePositionException)
        {
            StructureNote?.Invoke(WriteStrings.NoteStructureFailed);
            return null;
        }
    }

    /// <summary>Runs the answer of the Link card for what it was opened for; true when it was taken (also when it changed nothing), false for a released view.</summary>
    internal bool RunLinkCommand(LinkCardPlan card, LinkEditRequest request)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(request);
        if (_released)
        {
            return false;
        }

        if (LinkCommandSession() is not { } found)
        {
            return true;
        }

        var at = card.Selection.Start;
        ApplyLink(found.Session, editor =>
        {
            if (request.Action == LinkEditAction.Remove)
            {
                return editor.RemoveLink(at);
            }

            var to = new LinkDestination(request.Address, request.Place);
            return card.Context.Editing ? editor.EditLink(at, request.Text, to) : editor.InsertLink(card.Selection, request.Text, to);
        });
        return true;
    }

    /// <summary>Removes the link of the selection and keeps its text; true when the command was taken.</summary>
    internal bool RunRemoveLinkCommand()
    {
        if (_released)
        {
            return false;
        }

        if (LinkCommandSession() is { } found && LinkOfSelection(found.Session, found.Selection) is not null)
        {
            ApplyLink(found.Session, editor => editor.RemoveLink(found.Selection.Start));
        }

        return true;
    }

    /// <summary>Follows the link of the selection (the keyboard's way of a command click); true when the command was taken.</summary>
    internal bool RunOpenLinkCommand()
    {
        if (_released)
        {
            return false;
        }

        if (LinkCommandSession() is { } found && LinkOfSelection(found.Session, found.Selection) is { } link)
        {
            FollowLink(found.Session, link);
        }

        return true;
    }

    // The session and the selection a link command works on (as TextEditor.InOneParagraph gives it): null (with a note where there is something to tell) for a prefix document, a document that cannot be edited and while a save runs.
    private (EditSession Session, TextRange Selection)? LinkCommandSession()
    {
        if (_released)
        {
            return null;
        }

        if (IsPrefixDocument)
        {
            StructureNote?.Invoke(WriteStrings.ReasonLinkPrefix);
            return null;
        }

        if (SessionForCommand() is not { } session)
        {
            return null;
        }

        if (session.BlockedReason is EditBlockedReason.Saving or EditBlockedReason.Printing)
        {
            StructureNote?.Invoke(session.BlockedReason == EditBlockedReason.Printing ? WriteStrings.ReasonEditPrinting : WriteStrings.ReasonEditSaving);
            return null;
        }

        session.SetObjectSelection(null);
        try
        {
            if (session.Selection is { } selection)
            {
                return (session, session.Editor.InOneParagraph(selection));
            }
        }
        catch (StalePositionException)
        {
            // A selection that does not belong to the model any more: the note below says the command did nothing.
        }

        StructureNote?.Invoke(WriteStrings.NoteStructureFailed);
        return null;
    }

    private LinkInfo? LinkOfSelection(EditSession session, TextRange selection)
    {
        try
        {
            if (LinkFactsSource.LinkOf(session.Editor, selection) is { } link)
            {
                return link;
            }

            StructureNote?.Invoke(WriteStrings.ReasonLinkNone);
        }
        catch (StalePositionException)
        {
            StructureNote?.Invoke(WriteStrings.NoteStructureFailed);
        }

        return null;
    }

    // One link operation of the editor; one that is refused says why (a table of contents has said so already, through ApplyGuarded).
    private void ApplyLink(EditSession session, Func<TextEditor, EditResult?> operation)
    {
        LinkRefusal? refused = null;
        var inToc = false;
        var result = ApplyGuarded(session, editor =>
        {
            var made = operation(editor);
            refused = editor.LastLinkRefusal;
            inToc = editor.LastFieldRefusal is not null;
            return made;
        });

        if (result is null && !inToc && session.BlockedReason is null)
        {
            StructureNote?.Invoke(refused is { } reason ? LinkWording.ReasonText(reason) : WriteStrings.NoteStructureFailed);
        }
    }

    // A command click: follows the link whose characters are under the point. True when there is one (the press then does nothing else).
    private bool TryFollowAt(DocumentLayout layout, int page, float x, float y, KeyModifiers modifiers)
    {
        if (modifiers != FollowModifier || LinkUnder(layout, page, x, y) is not { } link)
        {
            return false;
        }

        var session = _tab.EnsureEditor();
        AttachSession(session);
        SyncActiveMode();
        FollowLink(session, link);
        return true;
    }

    // The link whose characters are under a point of a page, or null: also for a point beside the text, behind a line end or in blank space, for header or footer text that is not being edited, and while the document cannot
    // be edited. Before the first caret a reader of the model answers, so that looking makes no editing session.
    private LinkInfo? LinkUnder(DocumentLayout layout, int page, float x, float y)
    {
        LinkLookups++;
        var hit = (_story is null ? null : layout.HitTestHeaderFooter(page, x, y)) ?? layout.HitTest(page, x, y);
        if (hit is not { } found || (_story is null && found.Position.Story.Kind == StoryKind.HeaderFooter) || LinkReader() is not { } reader)
        {
            return null;
        }

        try
        {
            // The place the hit snapped to and the character in front of it: one of the two is the character under the point.
            var at = found.Position;
            for (var offset = at.Offset; offset >= Math.Max(0, at.Offset - 1); offset--)
            {
                if (reader.LinkAt(at with { Offset = offset }) is not { } link)
                {
                    continue;
                }

                var text = new TextRange(new TextPosition(link.Story, link.Paragraph, link.Start), new TextPosition(link.Story, link.Paragraph, link.End));
                foreach (var box in layout.SelectionBoxes(text, page))
                {
                    if (x >= box.X && x < box.X + box.Width && y >= box.Y && y < box.Y + box.Height)
                    {
                        return link;
                    }
                }
            }
        }
        catch (StalePositionException)
        {
            // A page that is older than the model: the next look finds the place again.
        }

        return null;
    }

    private TextEditor? LinkReader()
    {
        if (_tab.Editor is { } session)
        {
            return session.CanEdit ? session.Editor : null;
        }

        var model = _tab.Docx.Model;
        if (_linkReader is not { } reader || !ReferenceEquals(reader.Model, model))
        {
            reader = (model, new TextEditor(model, (story, paragraph) => _builtLayout!.ProjectionHost(story, paragraph)) { AcceptsAddress = EditSession.OpensAddress });
            _linkReader = reader;
        }

        return reader.Editor;
    }

    private bool IsOverLink(Point point) =>
        ActiveLayout() is { } layout && TryMapPoint(point, out var page, out var x, out var y) && LinkUnder(layout, page, x, y) is not null;

    // The command key went down or up while the pointer rests over the view: the cursor follows it.
    private void FollowKeyChanged(Key key, bool held)
    {
        var follow = MacOsKeys ? key is Key.LWin or Key.RWin : key is Key.LeftCtrl or Key.RightCtrl;
        if (!follow)
        {
            return;
        }

        _followKeyHeld = held;
        if (IsPointerOver && _dragAnchor is null)
        {
            UpdateCursor(_lastPointer);
        }
    }

    private void FollowLink(EditSession session, LinkInfo link)
    {
        if (link.Anchor is { } anchor)
        {
            GoToBookmark(session, anchor);
        }
        else if (link.Address is { } address && ExternalLink.TryParse(address, out var external))
        {
            _ = ConfirmAndOpenAsync(external);
        }
        else
        {
            StructureNote?.Invoke(WriteStrings.NoteLinkNotOpened);
        }
    }

    private async Task ConfirmAndOpenAsync(ExternalLink link)
    {
        // A second click while the confirmation is up (or waits) must not queue a second one.
        if (_confirmingLink || ConfirmOpenLink is not { } confirm)
        {
            return;
        }

        _confirmingLink = true;
        try
        {
            if (await confirm(link))
            {
                // The string that was shown, nothing else: the Uri keeps it as the original string.
                LinkLauncher(new Uri(link.Url, UriKind.Absolute));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The card could not be shown, or the system has no browser or mail program: nothing is opened, and the address stays in the document to be copied.
        }
        finally
        {
            _confirmingLink = false;
        }
    }
}
