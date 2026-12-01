using System.Globalization;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// Whether a link may take another text than its own. A new text replaces the content: the visible range goes as a text delete takes it and one run with the formatting of the first character comes in front. The Link card offers
/// that in a box of one line, so it is allowed only over what such a box shows and the replace writes back: plain text and tabs. Everything else would be taken or flattened without the user seeing it, and so would not be
/// changed: note and comment references (a note's own mark too), pictures, drawings and objects, fields, line and page breaks, hidden text, tracked insertions and moved text, content controls, content Write does not understand
/// (a symbol, a soft or non-breaking hyphen, a positional tab, an equation) and characters one line does not hold. What the replace keeps as it is does not count: bookmarks, comment ranges, tracked deletions, proofing marks and
/// Word's note of a page break (which a delete takes, as Word writes it anew), and the formatting of the later characters, which the first one's replaces.
/// </summary>
public sealed partial class TextEditor
{
    /// <summary>
    /// Whether <see cref="InsertLink"/> refuses another text than <see cref="LinkSiteText"/> for <paramref name="selection"/> (<see cref="LinkRefusal.TextCannotBeChanged"/>). False for a caret, which replaces nothing, and where
    /// no link can be made. Nothing changes and the last refusals stay as they were. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public bool LinkTextIsFixed(TextRange selection)
    {
        var field = LastFieldRefusal;
        var site = JudgeSite(selection, prefixDocument: false).Site;
        LastFieldRefusal = field;
        return site is not null && HoldsMoreThanText(site);
    }

    /// <summary>
    /// Whether <see cref="EditLink"/> refuses another text for the link at <paramref name="at"/> (see <see cref="LinkAt"/>); false when there is none. Nothing changes. A stale position throws <see cref="StalePositionException"/>.
    /// </summary>
    public bool ExistingLinkTextIsFixed(TextPosition at) => FindLink(at) is { } found && HoldsMoreThanText(found);

    private bool HoldsMoreThanText(FoundLink found)
    {
        var hidden = HiddenRuns(found.Story, found.Map.Paragraph);
        return !FitsOneLine(found.Map.Projection.Text.AsSpan(found.Start, found.End - found.Start))
            || ((Hyperlink)found.Link.Inline).Inlines.Any(inline => TakesMoreThanText(inline, hidden));
    }

    // What the wrap would take into the link: the inlines of its plan, and of a run at an end that it cuts only the contents from the first to the last one taken.
    private bool HoldsMoreThanText(LinkSite site)
    {
        if (site.Start == site.End)
        {
            return false;
        }

        var map = Map(site.Story, site.Paragraph);
        if (!FitsOneLine(map.Projection.Text.AsSpan(site.Start, site.End - site.Start)))
        {
            return true;
        }

        JudgeWrap(map, site.Start, site.End, out var plan);
        var hidden = HiddenRuns(site.Story, site.Paragraph);
        var (first, last) = (plan.Items.First, plan.Items.Last);
        for (var i = plan.From; i <= plan.To; i++)
        {
            var holds = plan.Owner[i] is Run run
                ? run.Content.Any(content => map.IndexOf[content] >= first && map.IndexOf[content] <= last && TakesMoreThanText(run, content, hidden))
                : TakesMoreThanText(plan.Owner[i], hidden);
            if (holds)
            {
                return true;
            }
        }

        return false;
    }

    // Which runs of the paragraph are hidden. The host of a paragraph that is not laid out hides nothing, so the styles are asked too; an editor without an effective format knows the run's own switch.
    private Func<Run, bool> HiddenRuns(StoryRef story, Paragraph paragraph)
    {
        var host = _hosts(story, paragraph);
        var effective = _format?.RunsOf(story, paragraph);
        return run => host.IsHidden(run) || (effective is null ? run.Properties.GetFlag(W + "vanish") : effective(run).Hidden);
    }

    // Every mark, picture and break stands in the projection as a character a line of text does not hold, and so does a stored one.
    private static bool FitsOneLine(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            if (c == ParagraphProjection.ObjectChar || (c != '\t' && (char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TakesMoreThanText(Inline inline, Func<Run, bool> hidden) => inline switch
    {
        Run run => run.Content.Any(content => TakesMoreThanText(run, content, hidden)),
        BookmarkStart or BookmarkEnd or CommentRangeStart or CommentRangeEnd => false,
        UnknownInline unknown => unknown.Content.Element.Name.LocalName != "proofErr",

        // A tracked deletion stays, but content Write does not understand goes when it stands between two removed items.
        TrackedChange { Kind: TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom } gone => BookmarkOperations.InlinesOf(gone.Inlines).OfType<Run>().Any(run => run.Content.Any(IsKeptUnknown)),

        // A field, a content control, an insertion or moved text, a link.
        _ => true,
    };

    private static bool TakesMoreThanText(Run run, RunContent content, Func<Run, bool> hidden) => content switch
    {
        TextContent or TabContent => hidden(run),
        DeletedText => false,
        UnknownRunContent => IsKeptUnknown(content),

        // A reference, a picture, a break, a part of a field.
        _ => true,
    };

    // Content Write does not understand and would be a loss: all of it but Word's note of where it broke a page, which holds nothing.
    private static bool IsKeptUnknown(RunContent content) => content is UnknownRunContent { Content.Element.Name.LocalName: not "lastRenderedPageBreak" };
}
