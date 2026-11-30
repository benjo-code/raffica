using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// Where typed text goes at a link, as Word types it (<c>Docs/write-word-check.md</c>, "Typing and Enter at a link"): at the outer start or end of a link it goes outside it and does not take the link style (its direct
/// formatting stays); inside the link it stays inside, also when it replaces a selection that lies in the link. A selection that crosses an edge of a link is typed over as before.
/// </summary>
public sealed partial class TextEditor
{
    // The link a selection of one paragraph lies in, taken before the selection is deleted: the link, its place and the run whose formatting the new text takes.
    private sealed record HeldLink(Hyperlink Link, IList<Inline> Owner, int Index, Run Template);

    // True when the offset lies strictly inside a link: what is typed there is part of it, also where an Enter cuts it.
    private static bool InsideLink(ParagraphMap map, int offset)
    {
        if (!LinkSpans.HoldsLink(map.Paragraph.Inlines))
        {
            return false;
        }

        var spans = new LinkSpans(map);
        return spans.Links.Any(link => spans.Visible(link) is var (start, end) && offset > start && offset < end);
    }

    // The links a selection overlaps in its first and last paragraph: typing over it treats their edges as before.
    private HashSet<Hyperlink>? LinksOverlapping(Span span)
    {
        HashSet<Hyperlink>? found = null;
        Add(span.First, span.FirstOffset, span.FirstIndex == span.LastIndex ? span.LastOffset : int.MaxValue);
        if (span.FirstIndex != span.LastIndex)
        {
            Add(span.Last, 0, span.LastOffset);
        }

        return found;

        void Add(Paragraph paragraph, int from, int to)
        {
            if (!LinkSpans.HoldsLink(paragraph.Inlines))
            {
                return;
            }

            var spans = new LinkSpans(Map(span.Story, paragraph));
            foreach (var link in spans.Links)
            {
                if (spans.Visible(link) is var (start, end) && from < end && to > start)
                {
                    (found ??= new HashSet<Hyperlink>(ReferenceEqualityComparer.Instance)).Add((Hyperlink)link.Inline);
                }
            }
        }
    }

    // The outermost link that holds the whole selection of one paragraph, when it can be put back after the delete took all of its text (the lists around it are never removed by a delete); null otherwise.
    private HeldLink? LinkHolding(Span span)
    {
        if (span.FirstIndex != span.LastIndex || !LinkSpans.HoldsLink(span.First.Inlines))
        {
            return null;
        }

        var map = Map(span.Story, span.First);
        var from = Math.Clamp(span.FirstOffset, 0, map.Projection.Text.Length);
        var to = Math.Clamp(span.LastOffset, 0, map.Projection.Text.Length);
        EditRules.WidenToUnits(map.Projection, ref from, ref to);
        if (from >= to)
        {
            return null;
        }

        var spans = new LinkSpans(map);
        foreach (var link in spans.Links)
        {
            if (spans.Visible(link) is not var (start, end) || from < start || to > end || link.Ancestors().Any(a => a.Inline is not ContentControlInline))
            {
                continue;
            }

            if (map.Projection.Pieces.FirstOrDefault(p => p.Length > 0 && p.End > from)?.Run is not { } run)
            {
                return null;
            }

            return new HeldLink((Hyperlink)link.Inline, link.Owner, link.Owner.IndexOf(link.Inline), EmptyCopy(run));
        }

        return null;
    }

    // Where the text that replaces a selection inside a link goes: into the link, which is put back when the delete took it away with its last text.
    private InsertPoint IntoLink(StoryRef story, Paragraph paragraph, ref ParagraphMap map, HeldLink held, InsertPoint point, int offset)
    {
        if (!held.Owner.Contains(held.Link))
        {
            held.Owner.Insert(Math.Min(held.Index, held.Owner.Count), held.Link);
            map = Map(story, paragraph);
        }

        var spans = new LinkSpans(map);
        if (spans.Visible(spans.Of(held.Link)) is not var (start, _))
        {
            var at = 0;
            while (at < held.Link.Inlines.Count && held.Link.Inlines[at] is BookmarkStart or CommentRangeStart)
            {
                at++;
            }

            return new InsertPoint(PointKind.Between, at, 0, null, held.Template, held.Link.Inlines);
        }

        if (offset > start)
        {
            return point;
        }

        // In front of the first text that is left in the link.
        var piece = map.Projection.Pieces.First(p => p.Length > 0 && p.Start == start);
        var flat = map.FlatOf(piece);
        if (piece is AtomicPiece && map.FieldAt(flat) is { } field)
        {
            return field.Simple is { } simple
                ? new InsertPoint(PointKind.BeforeInline, flat, 0, simple, map.Items[flat].Run)
                : new InsertPoint(PointKind.BeforeContent, field.First, 0, null, map.Items[field.First].Run);
        }

        return new InsertPoint(piece is TextPiece { Content: TextContent } ? PointKind.InText : PointKind.BeforeContent, flat, 0, null, map.Items[flat].Run);
    }

    // A point at the outer start or end of a link, moved outside it. The links in <kept> are left alone (a selection that overlapped them is typed over as before). A link that holds a line break keeps what is typed at
    // its end: text typed behind a break never leaves the container of the break (AfterLineBreak), and the keys after the first one must go to the same place.
    private InsertPoint OutsideLink(ParagraphMap map, InsertPoint point, int offset, HashSet<Hyperlink>? kept)
    {
        if (point.Kind is PointKind.Empty or PointKind.Between || !LinkSpans.HoldsLink(map.Paragraph.Inlines))
        {
            return point;
        }

        var spans = new LinkSpans(map);
        Inline anchor = point.Kind is PointKind.AfterInline or PointKind.BeforeInline ? point.Simple!.Field : map.Items[point.Flat].Run;
        var link = spans.Of(anchor).Ancestors().FirstOrDefault(a => a.Inline is Hyperlink);
        if (link is null || kept?.Contains((Hyperlink)link.Inline) == true || spans.Visible(link) is not var (start, end))
        {
            return point;
        }

        var after = offset >= end && offset > 0;
        if (after ? HoldsLineBreak(map, link) : offset > start)
        {
            return point;
        }

        Run? template = null;
        if (point.Run is { } run)
        {
            template = EmptyCopy(run);
            if (template.Properties.StyleId is { } style && style == LinkStyle.Find(_document))
            {
                template.Properties.StyleId = null;
            }
        }

        return new InsertPoint(PointKind.Between, link.Owner.IndexOf(link.Inline) + (after ? 1 : 0), 0, null, template, link.Owner);
    }

    private static bool HoldsLineBreak(ParagraphMap map, InlineSpan link)
    {
        for (var i = link.First; i < link.End; i++)
        {
            if (map.Items[i].Content is BreakContent { Kind: BreakKind.TextWrapping })
            {
                return true;
            }
        }

        return false;
    }

    // A run with the properties of the given one and no content.
    private static Run EmptyCopy(Run run)
    {
        var copy = run.Clone();
        copy.Content.Clear();
        return copy;
    }
}
