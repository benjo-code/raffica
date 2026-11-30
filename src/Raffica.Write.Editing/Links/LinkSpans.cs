using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>One inline of a paragraph with its place: the list it sits in, the flat items of its runs (<c>[First, End)</c>, the order of <see cref="ParagraphMap.Items"/>) and the inline that holds it.</summary>
internal sealed record InlineSpan(Inline Inline, IList<Inline> Owner, int First, int End, InlineSpan? Parent)
{
    /// <summary>The containers around the inline, the outermost first.</summary>
    public List<InlineSpan> Ancestors()
    {
        var found = new List<InlineSpan>();
        for (var parent = Parent; parent is not null; parent = parent.Parent)
        {
            found.Add(parent);
        }

        found.Reverse();
        return found;
    }
}

/// <summary>The inline tree of a paragraph as the link operations see it: where each run and container stands, and which part of the visible text it shows.</summary>
internal sealed class LinkSpans
{
    private readonly Dictionary<Inline, InlineSpan> _spans = new(ReferenceEqualityComparer.Instance);
    private readonly ParagraphMap _map;

    public LinkSpans(ParagraphMap map)
    {
        _map = map;
        var items = 0;
        Walk(map.Paragraph.Inlines, null, ref items);
    }

    /// <summary>The links of the paragraph, an outer one before the ones inside it.</summary>
    public List<InlineSpan> Links { get; } = [];

    public InlineSpan Of(Inline inline) => _spans[inline];

    /// <summary>The range of visible text the inline shows, or null when it shows none.</summary>
    public (int Start, int End)? Visible(InlineSpan span)
    {
        var start = int.MaxValue;
        var end = -1;
        foreach (var piece in _map.Projection.Pieces)
        {
            if (piece.Length == 0)
            {
                continue;
            }

            var flat = _map.FlatOf(piece);
            if (flat >= span.First && flat < span.End)
            {
                start = Math.Min(start, piece.Start);
                end = Math.Max(end, piece.End);
            }
        }

        return end < 0 ? null : (start, end);
    }

    /// <summary>True when the paragraph's inlines hold a link at any depth: the cheap test of the typing path.</summary>
    public static bool HoldsLink(IList<Inline> inlines)
    {
        for (var i = 0; i < inlines.Count; i++)
        {
            if (inlines[i] is Hyperlink || (inlines[i] is not Run && ParagraphMap.ChildrenOf(inlines[i]) is { } children && HoldsLink(children)))
            {
                return true;
            }
        }

        return false;
    }

    // The walk of ParagraphMap, so the flat numbers agree.
    private void Walk(IList<Inline> list, InlineSpan? parent, ref int items)
    {
        foreach (var inline in list)
        {
            var first = items;
            if (inline is Run run)
            {
                items += run.Content.Count;
                _spans[inline] = new InlineSpan(inline, list, first, items, parent);
            }
            else if (ParagraphMap.ChildrenOf(inline) is { } children)
            {
                var span = new InlineSpan(inline, list, first, first + CountItems(children), parent);
                _spans[inline] = span;
                if (inline is Hyperlink)
                {
                    Links.Add(span);
                }

                Walk(children, span, ref items);
            }
            else
            {
                _spans[inline] = new InlineSpan(inline, list, first, first, parent);
            }
        }
    }

    private static int CountItems(IList<Inline> list)
    {
        var count = 0;
        foreach (var inline in list)
        {
            count += inline is Run run ? run.Content.Count : ParagraphMap.ChildrenOf(inline) is { } children ? CountItems(children) : 0;
        }

        return count;
    }
}
