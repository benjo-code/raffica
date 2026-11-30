using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>One inline of a paragraph with its place: the list it sits in, the flat items of its runs (<c>[First, End)</c>, the order of <see cref="ParagraphMap.Items"/>), the inline that holds it and the visible text it shows.</summary>
internal sealed class InlineSpan(Inline inline, IList<Inline> owner, int first, InlineSpan? parent)
{
    private int _start = int.MaxValue;
    private int _end = -1;

    public Inline Inline { get; } = inline;

    public IList<Inline> Owner { get; } = owner;

    public int First { get; } = first;

    public int End { get; set; } = first;

    public InlineSpan? Parent { get; } = parent;

    /// <summary>The range of visible text the inline shows, or null when it shows none.</summary>
    public (int Start, int End)? Visible => _end < 0 ? null : (_start, _end);

    /// <summary>Widens the visible range by [<paramref name="start"/>, <paramref name="end"/>).</summary>
    public void Show(int start, int end)
    {
        _start = Math.Min(_start, start);
        _end = Math.Max(_end, end);
    }

    /// <summary>The containers around the inline, the outermost first.</summary>
    public List<InlineSpan> Ancestors()
    {
        var found = new List<InlineSpan>();
        for (var around = Parent; around is not null; around = around.Parent)
        {
            found.Add(around);
        }

        found.Reverse();
        return found;
    }
}

/// <summary>
/// The inline tree of a paragraph as the link operations see it: where each run and container stands, and which part of the visible text it shows. Everything is read once, when it is made: its cost grows with the paragraph, and
/// asking about one of its links costs nothing more, however many it has.
/// </summary>
internal sealed class LinkSpans
{
    private readonly Dictionary<Inline, InlineSpan> _spans = new(ReferenceEqualityComparer.Instance);

    public LinkSpans(ParagraphMap map)
    {
        // The span of the run of each flat item, and every span with the ones inside it in front of it.
        var runs = new List<InlineSpan>(map.Items.Count);
        var innerFirst = new List<InlineSpan>();
        Walk(map.Paragraph.Inlines, null, runs, innerFirst);
        foreach (var piece in map.Projection.Pieces)
        {
            if (piece.Length > 0 && map.FlatOf(piece) is >= 0 and var flat)
            {
                runs[flat].Show(piece.Start, piece.End);
            }
        }

        foreach (var span in innerFirst)
        {
            if (span.Visible is var (start, end))
            {
                span.Parent?.Show(start, end);
            }
        }
    }

    /// <summary>The links of the paragraph, an outer one before the ones inside it.</summary>
    public List<InlineSpan> Links { get; } = [];

    public InlineSpan Of(Inline inline) => _spans[inline];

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
    private void Walk(IList<Inline> list, InlineSpan? parent, List<InlineSpan> runs, List<InlineSpan> innerFirst)
    {
        foreach (var inline in list)
        {
            var span = new InlineSpan(inline, list, runs.Count, parent);
            _spans[inline] = span;
            if (inline is Run run)
            {
                for (var i = 0; i < run.Content.Count; i++)
                {
                    runs.Add(span);
                }
            }
            else if (ParagraphMap.ChildrenOf(inline) is { } children)
            {
                if (inline is Hyperlink)
                {
                    Links.Add(span);
                }

                Walk(children, span, runs, innerFirst);
            }

            span.End = runs.Count;
            innerFirst.Add(span);
        }
    }
}
