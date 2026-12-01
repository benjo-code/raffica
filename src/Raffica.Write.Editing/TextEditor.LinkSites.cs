using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>Where a new link may stand, judged without changing anything, and how its content gets there: the runs cut at the ends of the range, the content moved into the link, its text replaced.</summary>
public sealed partial class TextEditor
{
    private (LinkSite? Site, LinkRefusal? Refusal) JudgeSite(TextRange selection, bool prefixDocument)
    {
        if (prefixDocument)
        {
            return (null, LinkRefusal.PrefixDocument);
        }

        if (OnOneParagraph(selection) is not var (story, container, index, from, to, toEnd))
        {
            return (null, LinkRefusal.SeveralParagraphs);
        }

        if (IsInFieldAt(StoryOf(story).Blocks, container, index, index))
        {
            if (_tocs.Around(container, index) is not null)
            {
                LastFieldRefusal = new FieldRefusal(FieldRefusalKind.InsideToc);
            }

            return (null, LinkRefusal.InsideField);
        }

        if (InSingleParagraphControl(StoryOf(story).Blocks, container))
        {
            return (null, LinkRefusal.RestrictedControl);
        }

        var paragraph = from.Paragraph;
        var map = Map(story, paragraph);
        var length = map.Projection.Text.Length;
        var start = Math.Clamp(from.Offset, 0, length);
        var end = toEnd ? length : Math.Clamp(to.Offset, 0, length);
        foreach (var offset in new[] { start, end })
        {
            if (map.Projection.AtomicAt(offset) is { } atom && atom.Start < offset && IsFieldAt(map, atom.Start))
            {
                return (null, LinkRefusal.CutsField);
            }
        }

        LinkRefusal? refusal;
        if (start == end)
        {
            start = end = EditRules.Snap(map, start);
            refusal = JudgeCaret(map, start, out _);
        }
        else
        {
            EditRules.WidenToUnits(map.Projection, ref start, ref end);
            refusal = JudgeWrap(map, start, end, out _);
        }

        return refusal is null ? (new LinkSite(story, container, index, paragraph, start, end), null) : (null, refusal);
    }

    // A selection of one paragraph, its two ends in the order of the text; ToEnd: it runs to the start of the following paragraph, which counts as the end of this one (a drag or Shift with an arrow can leave a selection
    // there). Null for a selection over more.
    private (StoryRef Story, IList<Block> Container, int Index, TextPosition From, TextPosition To, bool ToEnd)? OnOneParagraph(TextRange selection)
    {
        var (story, container, index) = Locate(selection.Start);
        var (endStory, endContainer, endIndex) = Locate(selection.End);
        if (story != endStory || !ReferenceEquals(container, endContainer))
        {
            return null;
        }

        var (from, to) = (selection.Start, selection.End);
        if (endIndex < index || (endIndex == index && to.Offset < from.Offset))
        {
            (from, to) = (to, from);
            (index, endIndex) = (endIndex, index);
        }

        var toEnd = endIndex == index + 1 && to.Offset <= 0;
        return endIndex == index || toEnd ? (story, container, index, from, to, toEnd) : null;
    }

    private static bool IsFieldAt(ParagraphMap map, int offset) =>
        map.Projection.Pieces.FirstOrDefault(p => p.Length > 0 && p.Start == offset) is { } piece && map.FlatOf(piece) is >= 0 and var flat && map.FieldAt(flat) is not null;

    // Whether a link can be inserted at the offset, and the container it must stand beside (a tracked change, a simple field or a link the caret is at an edge of), or null for the place typing would take.
    private static LinkRefusal? JudgeCaret(ParagraphMap map, int offset, out (InlineSpan Span, bool After)? beside)
    {
        beside = null;
        var spans = new LinkSpans(map);
        if (spans.Links.Any(l => l.Visible is var (s, e) && offset > s && offset < e))
        {
            return LinkRefusal.CutsLink;
        }

        var point = ResolvePoint(map, offset);
        if (point.Kind == PointKind.Empty)
        {
            // Without a run to stand beside (a field whose value is shown but that holds no text of its own) the link would go to the end of the paragraph: that is the caret's place only there.
            return offset < map.Projection.Text.Length ? LinkRefusal.CutsField : null;
        }

        Inline anchor = point.Kind is PointKind.AfterInline or PointKind.BeforeInline ? point.Simple!.Field : map.Items[point.Flat].Run;
        foreach (var around in spans.Of(anchor).Ancestors())
        {
            if (around.Inline is ContentControlInline control)
            {
                if (TakesPlainTextOnly(control))
                {
                    return LinkRefusal.RestrictedControl;
                }

                continue;
            }

            var visible = around.Visible;
            if (visible is var (start, end) && offset > start && offset < end)
            {
                return RefusalOfCut(around.Inline);
            }

            beside = (around, offset > 0 && offset >= (visible?.End ?? 0));
            break;
        }

        return null;
    }

    // Whether the visible range [start, end) can be wrapped in a link. The items are what the wrap takes: whole fields, and the characters of a text the range starts or ends in.
    private static LinkRefusal? JudgeWrap(ParagraphMap map, int start, int end, out (WrapItems Items, IList<Inline> Owner, int From, int To) plan)
    {
        plan = default;
        var inside = map.Projection.Pieces.Where(p => p.Length > 0 && p.End > start && p.Start < end).ToList();
        if (inside.Count == 0)
        {
            return LinkRefusal.NoText;
        }

        var (head, tail) = (inside[0], inside[^1]);
        var first = map.FlatOf(head);
        var last = map.FlatOf(tail);
        if (first < 0 || last < 0)
        {
            // A field whose value is shown but that holds no text of its own stands for no run content: a wrap cannot start or end on it.
            return LinkRefusal.CutsField;
        }

        var firstChars = head is TextPiece && head.Start < start ? start - head.Start : 0;
        var lastChars = tail is TextPiece && tail.End > end ? end - tail.Start : -1;
        if (map.FieldAt(first) is { } opening)
        {
            (first, firstChars) = (Math.Min(first, opening.First), 0);
        }

        if (map.FieldAt(last) is { } closing)
        {
            (last, lastChars) = (Math.Max(last, closing.Last), -1);
        }

        if (map.ComplexFields.Any(f => f.Begin <= last && f.End >= first && (f.Begin < first || f.End > last)))
        {
            return LinkRefusal.CutsField;
        }

        var spans = new LinkSpans(map);
        if (spans.Links.Any(l => l.First <= last && l.End > first))
        {
            return LinkRefusal.CutsLink;
        }

        bool Covered(InlineSpan span) => span.Visible is var (s, e) && s >= start && e <= end;
        var firstRun = spans.Of(map.Items[first].Run);
        var lastRun = spans.Of(map.Items[last].Run);
        var firstPath = firstRun.Ancestors();
        var lastPath = lastRun.Ancestors();

        // The link goes into the innermost content control both ends are in; a tracked change or a simple field both are in is taken whole, or the selection cuts it.
        var depth = 0;
        for (; depth < firstPath.Count && depth < lastPath.Count && ReferenceEquals(firstPath[depth].Inline, lastPath[depth].Inline); depth++)
        {
            if (firstPath[depth].Inline is ContentControlInline control)
            {
                if (TakesPlainTextOnly(control))
                {
                    return LinkRefusal.RestrictedControl;
                }
            }
            else if (Covered(firstPath[depth]))
            {
                break;
            }
            else
            {
                return RefusalOfCut(firstPath[depth].Inline);
            }
        }

        if (firstPath.Skip(depth).Concat(lastPath.Skip(depth)).FirstOrDefault(s => !Covered(s)) is { } cut)
        {
            return RefusalOfCut(cut.Inline);
        }

        var from = depth < firstPath.Count ? firstPath[depth] : firstRun;
        var to = depth < lastPath.Count ? lastPath[depth] : lastRun;
        var (at, until) = (from.Owner.IndexOf(from.Inline), to.Owner.IndexOf(to.Inline));
        if (LinkSpans.HoldsLink([.. from.Owner.Skip(at).Take(until - at + 1)]))
        {
            return LinkRefusal.CutsLink;
        }

        if (map.Projection.Text[start..end].All(c => c == ParagraphProjection.ObjectChar))
        {
            return LinkRefusal.NoText;
        }

        plan = (new WrapItems(first, firstChars, last, lastChars), from.Owner, at, until);
        return null;
    }

    private static LinkRefusal RefusalOfCut(Inline container) => container switch
    {
        Hyperlink => LinkRefusal.CutsLink,
        TrackedChange => LinkRefusal.CutsTrackedChange,
        SimpleField => LinkRefusal.CutsField,
        _ => LinkRefusal.RestrictedControl,
    };

    // The kinds of content control that hold plain text, a list choice or a date: Word puts no link into them.
    private static bool TakesPlainTextOnly(ContentControlInline control) =>
        control.Properties.Children.Any(c => c.Name.Namespace == W && s_singleParagraphKinds.Contains(c.Name.LocalName));

    // Puts the link with its new text at the caret of the site, in the formatting at that place.
    private void InsertEmptyLink(LinkSite site, Hyperlink link, string text)
    {
        var map = Map(site.Story, site.Paragraph);
        JudgeCaret(map, site.Start, out var beside);
        var near = site.Start > 0 || map.Projection.Text.Length > 0 ? ResolvePoint(map, site.Start).Run : null;
        if (near is not null && near.Content.Any(c => c is FootnoteReference or EndnoteReference or CommentReference or Picture))
        {
            near = null;
        }

        var run = MakeRun(site.Paragraph, near);
        InsertRange(run.Content, 0, Contents(text));
        link.Inlines.Add(run);
        if (beside is var (around, after))
        {
            around.Owner.Insert(around.Owner.IndexOf(around.Inline) + (after ? 1 : 0), link);
        }
        else
        {
            PlaceRun(site.Paragraph, map, site.Start, link);
        }
    }

    // Moves the content of the site's range into the link, cutting the runs at its two ends, and puts the link where the content was. Returns the list it stands in.
    private IList<Inline> Wrap(LinkSite site, Hyperlink link)
    {
        var map = Map(site.Story, site.Paragraph);
        JudgeWrap(map, site.Start, site.End, out var plan);

        // The end first: the items in front of it keep their numbers.
        var items = plan.Items;
        var last = map.Items[items.Last];
        if (items.LastChars >= 0)
        {
            SplitRunAt(last, last.Index, items.LastChars);
        }
        else
        {
            SplitRunAt(last, last.Index + 1, 0);
        }

        map = Map(site.Story, site.Paragraph);
        var first = map.Items[items.First];
        SplitRunAt(first, first.Index, items.FirstChars);

        map = Map(site.Story, site.Paragraph);
        if (JudgeWrap(map, site.Start, site.End, out plan) is not null)
        {
            throw new InvalidOperationException("The range of the link changed while its runs were cut.");
        }

        // Taken out of the list in one go: one by one would move the rest of the list for every inline.
        var owner = plan.Owner;
        var count = plan.To - plan.From + 1;
        AppendAll(link.Inlines, owner.Skip(plan.From).Take(count));
        RemoveRange(owner, plan.From, count);
        owner.Insert(plan.From, link);
        return owner;
    }

    // Cuts the run of an item in two in front of its content <paramref name="content"/>, or <paramref name="chars"/> characters into that text. A cut at an end of the run does nothing.
    private static void SplitRunAt(FlatItem item, int content, int chars)
    {
        var run = item.Run;
        if (chars > 0 && run.Content[content] is TextContent text && chars < text.Text.Length)
        {
            var rest = text.Clone();
            rest.Text = text.Text[chars..];
            text.Text = text.Text[..chars];
            run.Content.Insert(++content, rest);
        }

        if (content <= 0 || content >= run.Content.Count)
        {
            return;
        }

        var tail = EmptyCopy(run);
        while (run.Content.Count > content)
        {
            tail.Content.Add(run.Content[content]);
            run.Content.RemoveAt(content);
        }

        item.Owner.Insert(item.Owner.IndexOf(run) + 1, tail);
    }

    // Replaces the visible text of a link, the range [start, end) of its paragraph, with the formatting of the first replaced character; the caller has made sure that it is text only (HoldsMoreThanText). What a text delete keeps (marks, tracked deletions) stays. Returns the offset behind the new text.
    private int ReplaceText(StoryRef story, Paragraph paragraph, IList<Inline> owner, Hyperlink link, int start, int end, string text)
    {
        var map = Map(story, paragraph);
        var template = map.Projection.Pieces.FirstOrDefault(p => p.Length > 0 && p.End > start)?.Run is { } first ? EmptyCopy(first) : null;
        var index = owner.IndexOf(link);
        var from = start;
        DeleteInParagraph(map, ref from, end);
        if (!owner.Contains(link))
        {
            owner.Insert(Math.Min(index, owner.Count), link);
        }

        var at = 0;
        while (at < link.Inlines.Count && link.Inlines[at] is BookmarkStart or CommentRangeStart)
        {
            at++;
        }

        var run = MakeRun(paragraph, template);
        InsertRange(run.Content, 0, Contents(text));
        link.Inlines.Insert(at, run);
        var after = Map(story, paragraph);
        var spans = new LinkSpans(after);
        return spans.Of(run).Visible?.End ?? from + text.Length;
    }
}
