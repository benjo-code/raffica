using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// Hyperlinks (milestone 4.5c): a link stays inside one paragraph, in any story that is edited. An address is the target of an external relationship (<see cref="WordDocument.Links"/>; an existing one is never rewritten), a place in
/// the document is an anchor that names a bookmark.
/// </summary>
public sealed partial class TextEditor
{
    /// <summary>
    /// Whether the editor may write and open an address (the gate of the application: web and e-mail addresses). Null accepts nothing, so no address is ever added. It is asked about the whole address as
    /// <see cref="LinkInfo.Address"/> shows it, without blanks around it.
    /// </summary>
    public Func<string, bool>? AcceptsAddress { get; init; }

    /// <summary>
    /// Why the last <see cref="InsertLink"/>, <see cref="EditLink"/> or <see cref="RemoveLink"/> returned null; null after one that did what it was asked, and also when there was no link to change or no id was left for the
    /// hidden bookmark of a heading.
    /// </summary>
    public LinkRefusal? LastLinkRefusal { get; private set; }

    /// <summary>
    /// The link at <paramref name="at"/>, or null: the one that holds the position strictly inside its text, else the one whose text starts there, else the one whose text ends there (a click on either half of the first or last
    /// character gives such a position). A link without visible text is not found. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public LinkInfo? LinkAt(TextPosition at) => FindLink(at) is { } found ? InfoOf(found) : null;

    /// <summary>
    /// <paramref name="selection"/> as a range of one paragraph where it is one, as the link operations take it: its ends in the order of the text, and an end at the start of the following paragraph as the end of this one.
    /// A selection over more comes back as it is. Nothing changes. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public TextRange InOneParagraph(TextRange selection)
    {
        if (OnOneParagraph(selection) is not var (story, _, _, start, end, toEnd))
        {
            return selection;
        }

        return new TextRange(start, toEnd ? start with { Offset = Map(story, start.Paragraph).Projection.Text.Length } : end);
    }

    /// <summary>The places in the document a link can point at: the headings, then the bookmarks the user may see. The labels of numbered headings come from <paramref name="host"/>.</summary>
    public IReadOnlyList<LinkPlace> LinkPlaces(IFieldHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var styles = new FieldStyles(_document);
        var places = CrossReferences.Targets(_document, host, CrossRefTargetKind.Heading).Where(t => IsLinkableHeading(t.Position, styles)).Select(t => new LinkPlace(LinkPlaceKind.Heading, t.Position, null, t.Display)).ToList();
        places.AddRange(CrossReferences.Targets(_document, host, CrossRefTargetKind.Bookmark).Select(t => new LinkPlace(LinkPlaceKind.Bookmark, t.Position, t.Display, t.Display)));
        return places;
    }

    /// <summary>
    /// Why a new link cannot be made of <paramref name="selection"/> (a collapsed one inserts new text), or null. The address and the new text are judged by <see cref="InsertLink"/> only. A selection that ends at the start of the
    /// next paragraph counts as the rest of the one paragraph. Nothing changes. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public LinkRefusal? RefusalForLink(TextRange selection, bool prefixDocument = false)
    {
        var field = LastFieldRefusal;
        var refusal = JudgeSite(selection, prefixDocument).Refusal;
        LastFieldRefusal = field;
        return refusal;
    }

    /// <summary>
    /// The text <see cref="InsertLink"/> compares its own with for <paramref name="selection"/> (the range widened to whole units, empty for a caret): given back unchanged, it wraps the selected content instead of replacing it.
    /// Null where no link can be made (<see cref="RefusalForLink"/> says why). Nothing changes. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public string? LinkSiteText(TextRange selection)
    {
        var field = LastFieldRefusal;
        var site = JudgeSite(selection, prefixDocument: false).Site;
        LastFieldRefusal = field;
        return site is null ? null : Map(site.Story, site.Paragraph).Projection.Text[site.Start..site.End];
    }

    /// <summary>
    /// Why the link at <paramref name="at"/> (see <see cref="LinkAt"/>) cannot be changed or removed, or null when it can or there is none. Nothing changes and the last refusals stay as they were. A stale position throws
    /// <see cref="StalePositionException"/>.
    /// </summary>
    public LinkRefusal? RefusalForExistingLink(TextPosition at, bool prefixDocument = false)
    {
        var (field, last) = (LastFieldRefusal, LastLinkRefusal);
        LastLinkRefusal = null;
        _ = ExistingLink(at, prefixDocument);
        var refusal = LastLinkRefusal;
        (LastFieldRefusal, LastLinkRefusal) = (field, last);
        return refusal;
    }

    /// <summary>
    /// Makes a link as one history step. With a selection and its own text as <paramref name="text"/> the selected content is wrapped and keeps its formatting; another text replaces it with the formatting of its first character
    /// (bookmark and comment marks and tracked deletions stay) and is refused over content that is more than text (<see cref="LinkTextIsFixed"/>); a collapsed selection inserts the text with the formatting at that place. The runs of the link take the character style named <c>Hyperlink</c>, which is added when
    /// the document lacks it (<see cref="EditResult.Style"/>). An address becomes a relationship target as a whole, <c>#</c> included; a heading gets a hidden <c>_Ref</c> bookmark as a cross-reference does
    /// (<see cref="EditResult.DerivedChanges"/>). The caret is at the end of the link. Null, with <see cref="LastLinkRefusal"/>, and nothing changed, where no link can be made. A stale position, or a place that is no longer
    /// there, throws <see cref="StalePositionException"/> before anything changes; a destination with both or neither of address and place throws <see cref="ArgumentException"/>.
    /// </summary>
    public EditResult? InsertLink(TextRange selection, string text, LinkDestination to, bool prefixDocument = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        Require(to);
        LastLinkRefusal = null;
        LastFieldRefusal = null;
        var (site, refusal) = JudgeSite(selection, prefixDocument);
        if (site is null)
        {
            return RefuseLink(refusal!.Value);
        }

        if (to.Address is { } address && !Accepted(address.Trim()))
        {
            return RefuseLink(LinkRefusal.AddressNotAccepted);
        }

        var shown = Map(site.Story, site.Paragraph).Projection.Text[site.Start..site.End];
        var replacement = site.Start < site.End && text == shown ? null : OneLine(text);
        if (replacement is { Length: 0 })
        {
            return RefuseLink(LinkRefusal.NoText);
        }

        if (replacement is not null && HoldsMoreThanText(site))
        {
            return RefuseLink(LinkRefusal.TextCannotBeChanged);
        }

        if (TargetOf(to) is not { } target)
        {
            return null;
        }

        var revision = History.BeginOperation();
        var paragraph = site.Paragraph;
        var old = paragraph.Clone();
        var derived = PlaceTarget(target, paragraph);
        var style = LinkStyle.Ensure(_document, out var styleId);
        var link = new Hyperlink();
        link.UnknownAttributes.Add(new XAttribute(W + "history", "1"));
        int end;
        if (site.Start == site.End)
        {
            InsertEmptyLink(site, link, replacement!);
            end = site.Start + replacement!.Length;
        }
        else
        {
            var owner = Wrap(site, link);
            end = replacement is null ? site.End : ReplaceText(site.Story, paragraph, owner, link, site.Start, site.End, replacement);
        }

        SetDestination(link, site.Story, target);
        if (styleId is not null)
        {
            foreach (var run in RunsOf(link.Inlines).Where(r => !r.Content.Any(c => c is FootnoteReference or EndnoteReference or CommentReference)))
            {
                run.Properties.StyleId = styleId;
            }
        }

        return FinishLink(new TextPosition(site.Story, paragraph, end), site.Container, site.Index, old, derived, revision, site.Start, style, keepSelection: false);
    }

    /// <summary>
    /// Changes the link at <paramref name="at"/> (see <see cref="LinkAt"/>) as one history step: another <paramref name="text"/> replaces its text with the formatting of its first character (refused over content that is more
    /// than text, <see cref="ExistingLinkTextIsFixed"/>), another destination replaces both the
    /// relationship and the anchor (an existing relationship is never rewritten; a changed address gets a new one). A destination equal to the link's own is no change, also for an address the editor does not accept. Nothing to
    /// change gives a result without changes and no step. Null, with <see cref="LastLinkRefusal"/>, where the link cannot be changed, and with no reason when there is no link at the place. Throws as <see cref="InsertLink"/> does.
    /// </summary>
    public EditResult? EditLink(TextPosition at, string text, LinkDestination to, bool prefixDocument = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        Require(to);
        LastLinkRefusal = null;
        LastFieldRefusal = null;
        if (ExistingLink(at, prefixDocument) is not { } found)
        {
            return null;
        }

        var info = InfoOf(found);
        var link = (Hyperlink)found.Link.Inline;
        var same = to.Address is { } wanted
            ? link.RelationshipId is not null && info.Address is { } current && wanted.Trim() == current.Trim()
            : to.Place is { Kind: LinkPlaceKind.Bookmark, Bookmark: { } name } && link.RelationshipId is null && string.Equals(link.Anchor, name, StringComparison.OrdinalIgnoreCase);
        if (!same && to.Address is { } address && !Accepted(address.Trim()))
        {
            return RefuseLink(LinkRefusal.AddressNotAccepted);
        }

        var replacement = text == found.Map.Projection.Text[found.Start..found.End] ? null : OneLine(text);
        if (replacement is { Length: 0 })
        {
            return RefuseLink(LinkRefusal.NoText);
        }

        if (replacement is not null && HoldsMoreThanText(found))
        {
            return RefuseLink(LinkRefusal.TextCannotBeChanged);
        }

        LinkTarget? target = null;
        if (!same)
        {
            if (TargetOf(to) is not { } resolved)
            {
                return null;
            }

            // A heading the link points at already, through its hidden bookmark.
            target = link.RelationshipId is null && resolved.Bookmark is { IsNew: false } bookmark && bookmark.Name == link.Anchor ? null : resolved;
        }

        if (target is null && replacement is null)
        {
            return NoChange(at);
        }

        var revision = History.BeginOperation();
        var paragraph = at.Paragraph;
        var old = paragraph.Clone();
        var derived = target is null ? [] : PlaceTarget(target, paragraph);
        if (target is not null)
        {
            SetDestination(link, at.Story, target);
        }

        var caret = at;
        if (replacement is not null)
        {
            caret = new TextPosition(at.Story, paragraph, ReplaceText(at.Story, paragraph, found.Link.Owner, link, found.Start, found.End, replacement));
        }

        return FinishLink(caret, found.Container, found.Index, old, derived, revision, at.Offset, null, keepSelection: replacement is null);
    }

    /// <summary>
    /// Removes the link at <paramref name="at"/> (see <see cref="LinkAt"/>) as one history step: its content stays where it was, the runs lose the character style named <c>Hyperlink</c> and keep everything else. Null, with
    /// <see cref="LastLinkRefusal"/>, where the link cannot be removed, and with no reason when there is no link at the place. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public EditResult? RemoveLink(TextPosition at, bool prefixDocument = false)
    {
        LastLinkRefusal = null;
        LastFieldRefusal = null;
        if (ExistingLink(at, prefixDocument) is not { } found)
        {
            return null;
        }

        var revision = History.BeginOperation();
        var old = at.Paragraph.Clone();
        var link = (Hyperlink)found.Link.Inline;
        var owner = found.Link.Owner;
        var index = owner.IndexOf(link);
        owner.RemoveAt(index);
        InsertRange(owner, index, link.Inlines);
        if (LinkStyle.Find(_document) is { } styleId)
        {
            foreach (var run in RunsOf(link.Inlines).Where(r => r.Properties.StyleId == styleId))
            {
                run.Properties.StyleId = null;
            }
        }

        return FinishLink(at, found.Container, found.Index, old, [], revision, at.Offset, null, keepSelection: true);
    }

    // The place of a new link: one paragraph and the range of it, offsets inside it and widened to whole units.
    private sealed record LinkSite(StoryRef Story, IList<Block> Container, int Index, Paragraph Paragraph, int Start, int End);

    // A link of a paragraph and where it is.
    private sealed record FoundLink(StoryRef Story, IList<Block> Container, int Index, ParagraphMap Map, InlineSpan Link, int Start, int End);

    // The items a wrap takes: the first and the last of them, and the characters of the first text that stay in front and of the last text that go along (-1 for all of an item).
    private readonly record struct WrapItems(int First, int FirstChars, int Last, int LastChars);

    // Where a link goes: an address, or the name of a bookmark with the heading it is still to be placed on.
    private sealed record LinkTarget(string? Address, string? Anchor, HiddenRef? Bookmark = null, Paragraph? Heading = null);

    private EditResult? RefuseLink(LinkRefusal refusal)
    {
        LastLinkRefusal = refusal;
        return null;
    }

    private bool Accepted(string address) => AcceptsAddress?.Invoke(address) == true;

    private static void Require(LinkDestination to)
    {
        ArgumentNullException.ThrowIfNull(to);
        if (to.Address is null == to.Place is null)
        {
            throw new ArgumentException("A link goes to an address or to a place.", nameof(to));
        }
    }

    // The text of a card as one line: line breaks become blanks, other control characters but the tab are dropped.
    private static string OneLine(string text) => string.Join(" ", TextBoundaries.Lines(text));

    private static IEnumerable<Run> RunsOf(IList<Inline> inlines) => BookmarkOperations.InlinesOf(inlines).OfType<Run>();

    // Where a destination leads, judged without changing anything. Null when the ids for the bookmark of a heading are used up.
    private LinkTarget? TargetOf(LinkDestination to)
    {
        if (to.Address is { } address)
        {
            return new LinkTarget(address.Trim(), null);
        }

        var place = to.Place!;
        if (place.Kind == LinkPlaceKind.Bookmark)
        {
            var found = BookmarkOperations.Scan(_document, _hosts).FirstOrDefault(f => string.Equals(f.Name, place.Bookmark, StringComparison.OrdinalIgnoreCase));
            return found is null ? throw new StalePositionException("The bookmark of the link is not in the document.") : new LinkTarget(null, found.Name);
        }

        if (place.Position is not { Paragraph: { } heading } position || !IsLinkableHeading(position, new FieldStyles(_document)) || FindIn(_document.Body.Blocks, heading) is not { } at)
        {
            throw new StalePositionException("The heading of the link is not in the document.");
        }

        return HiddenRefFor(heading, 0, heading, TextLengthOf(StoryRef.Body, at.Container, at.Index)) is { } bookmark ? new LinkTarget(null, bookmark.Name, bookmark, heading) : null;
    }

    // Whether a link can point at the heading at the position: a heading paragraph of the body outside every table of contents. The places that are listed and the places that are accepted are the same ones.
    private bool IsLinkableHeading(TextPosition position, FieldStyles styles) =>
        position is { Story.Kind: StoryKind.Body, Paragraph: { } heading } && FindIn(_document.Body.Blocks, heading) is { } at
            && _tocs.Around(at.Container, at.Index) is null && styles.HeadingLevel(heading) is not null;

    // Places the hidden bookmark of a heading that has none yet; the derived changes of the step.
    private List<BlockChange> PlaceTarget(LinkTarget target, Paragraph changed)
    {
        if (target is not { Bookmark: { } bookmark, Heading: { } heading })
        {
            return [];
        }

        var length = Map(StoryRef.Body, heading).Projection.Text.Length;
        return PlaceHiddenRef(bookmark, heading, 0, heading, length, changed);
    }

    // The address as a new relationship of the story's part (an existing one is never touched), or the anchor. Called only when the operation can no longer be refused.
    private void SetDestination(Hyperlink link, StoryRef story, LinkTarget target)
    {
        link.RelationshipId = target.Address is { } address ? _document.Links.Add(story, address) : null;
        link.Anchor = target.Anchor;

        // The place inside the old target belongs to the old destination.
        for (var i = link.UnknownAttributes.Count - 1; i >= 0; i--)
        {
            if (link.UnknownAttributes[i].Name == W + "docLocation")
            {
                link.UnknownAttributes.RemoveAt(i);
            }
        }
    }

    // The address of a relationship target and an anchor as one string, as Word reads it: a target that holds a # is the whole address and the anchor is left out.
    private static string CombinedAddress(string target, string? anchor) =>
        string.IsNullOrEmpty(anchor) || target.Contains('#', StringComparison.Ordinal) ? target : target + "#" + anchor;

    private LinkInfo InfoOf(FoundLink found)
    {
        var link = (Hyperlink)found.Link.Inline;
        var address = link.RelationshipId is { } id && _document.Links.TargetOf(found.Story, id) is { } target ? CombinedAddress(target, link.Anchor) : null;
        var anchor = link.RelationshipId is null && !string.IsNullOrEmpty(link.Anchor) ? link.Anchor : null;
        return new LinkInfo(found.Story, found.Map.Paragraph, found.Start, found.End, address, anchor, anchor is not null || (address is not null && Accepted(address.Trim())));
    }

    private FoundLink? FindLink(TextPosition at)
    {
        var (story, container, index) = Locate(at);
        if (!LinkSpans.HoldsLink(at.Paragraph.Inlines))
        {
            return null;
        }

        var map = Map(story, at.Paragraph);
        var spans = new LinkSpans(map);
        FoundLink? starting = null;
        FoundLink? ending = null;
        foreach (var link in spans.Links)
        {
            if (link.Visible is not var (start, end))
            {
                continue;
            }

            var found = new FoundLink(story, container, index, map, link, start, end);
            if (at.Offset > start && at.Offset < end)
            {
                return found;
            }

            starting ??= at.Offset == start ? found : null;
            ending ??= at.Offset == end ? found : null;
        }

        return starting ?? ending;
    }

    // The link at the place, when it may be changed; null with LastLinkRefusal when it may not, and with no reason when there is none.
    private FoundLink? ExistingLink(TextPosition at, bool prefixDocument)
    {
        if (prefixDocument)
        {
            LastLinkRefusal = LinkRefusal.PrefixDocument;
            return null;
        }

        if (FindLink(at) is not { } found)
        {
            return null;
        }

        if (IsInFieldAt(StoryOf(found.Story).Blocks, found.Container, found.Index, found.Index))
        {
            if (_tocs.Around(found.Container, found.Index) is not null)
            {
                LastFieldRefusal = new FieldRefusal(FieldRefusalKind.InsideToc);
            }

            LastLinkRefusal = LinkRefusal.InsideField;
            return null;
        }

        var (first, end) = (found.Link.First, found.Link.End);
        LastLinkRefusal = found.Link.Ancestors().Select(a => a.Inline).FirstOrDefault(i => i is TrackedChange or SimpleField) is { } around ? RefusalOfCut(around)
            : found.Map.ComplexFields.Any(f => f.Begin < end && f.End >= first && (f.Begin < first || f.End >= end)) ? LinkRefusal.CutsField
            : null;
        return LastLinkRefusal is null ? found : null;
    }

    // The one step of a link operation: the paragraph, and the paragraphs a new bookmark went to as derived changes.
    private EditResult FinishLink(TextPosition caret, IList<Block> container, int index, Block old, List<BlockChange> derived, int revision, int offsetBefore, StyleChange? style, bool keepSelection)
    {
        _document.Edits.Raise();
        var change = new BlockChange(caret.Story, container, index, 1, 1, [old]);
        var result = new EditResult(caret, [change], Style: style, KeepSelection: keepSelection, DerivedChanges: derived.Count > 0 ? derived : null);

        // One attribution call per raise.
        _document.Edits.Attribute([change, .. derived]);
        History.Record(result, new EditHistory.Point(index, Math.Max(0, offsetBefore)), revision, null);
        if (derived.Count > 0)
        {
            History.AttachDerived(new DerivedRecord(derived));
        }

        return result;
    }
}
