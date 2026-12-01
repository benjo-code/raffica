using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>The search of the document's visible text and the way from a hit back to the editor's offsets. Nothing here changes the document, and nothing exists before the first search.</summary>
public sealed partial class TextEditor
{
    private DocumentSearch? _search;

    /// <summary>
    /// Drops what the searches have read: the searchable text of every searched paragraph, with the paragraphs it holds, also those the document does not hold any more. The next <see cref="Search"/> reads again; hits that were
    /// found before stay good, and a run made before keeps its own until it is dropped. The find bar calls it when it closes.
    /// </summary>
    public void ReleaseSearch() => _search = null;

    /// <summary>Whether what a search read is kept (tests).</summary>
    internal bool HoldsSearch => _search is not null;

    /// <summary>
    /// Starts a search of the visible text (tracked deletions and hidden text are not in it). Nothing is read until <see cref="SearchRun.Step"/> is called. Needs the effective format of the editor, which decides what is
    /// hidden; where a hit lies does not depend on the layout.
    /// </summary>
    /// <exception cref="InvalidOperationException">The editor was made without an effective format.</exception>
    public SearchRun Search(SearchQuery query, SearchScope scope)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Text, nameof(query));
        var format = _format ?? throw new InvalidOperationException("The editor has no effective format to tell hidden text from shown text.");
        return new SearchRun(_document, _search ??= new DocumentSearch(_document, format, _tocs), query, scope);
    }

    /// <summary>
    /// Where the hit is now, in the editor's own offsets (those of its projection host); null when its paragraph or its content is no longer in the document, or its text got too short for it. A hit inside a field result
    /// whose value the host shows in place of the stored text covers that whole value. For many hits call <see cref="RangesOf"/>.
    /// </summary>
    public TextRange? RangeOf(SearchHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        return RangesOf([hit])[0];
    }

    /// <summary><see cref="RangeOf"/> for each hit, in their order. Hits of one paragraph that follow each other read it once, so the cost grows with the hits and not with their number times the length of a paragraph.</summary>
    public IReadOnlyList<TextRange?> RangesOf(IReadOnlyList<SearchHit> hits)
    {
        ArgumentNullException.ThrowIfNull(hits);
        var ranges = new TextRange?[hits.Count];
        Dictionary<StoryRef, HashSet<Paragraph>>? stories = null;
        var lookup = new StoryLookup(_document);
        (StoryRef Story, Paragraph Paragraph)? last = null;
        HitPlaces? places = null;
        for (var i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            if (last is not { } read || read.Story != hit.Story || !ReferenceEquals(read.Paragraph, hit.Paragraph))
            {
                last = (hit.Story, hit.Paragraph);
                var present = _search?.Knows(hit.Story, hit.Paragraph) == true || ParagraphsOfStory(hit.Story, lookup, ref stories).Contains(hit.Paragraph);
                places = present ? new HitPlaces(Map(hit.Story, hit.Paragraph)) : null;
            }

            if (places?.Start(hit.StartContent, hit.StartOffset) is { } start && places.End(hit.EndContent, hit.EndOffset) is { } end && end > start)
            {
                ranges[i] = new TextRange(new TextPosition(hit.Story, hit.Paragraph, start), new TextPosition(hit.Story, hit.Paragraph, end));
            }
        }

        return ranges;
    }

    private static HashSet<Paragraph> ParagraphsOfStory(StoryRef story, StoryLookup lookup, ref Dictionary<StoryRef, HashSet<Paragraph>>? stories)
    {
        stories ??= [];
        if (!stories.TryGetValue(story, out var paragraphs))
        {
            paragraphs = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
            if (lookup.TryBlocks(story) is { } blocks)
            {
                paragraphs.UnionWith(BookmarkOperations.ParagraphsOf(blocks));
            }

            stories[story] = paragraphs;
        }

        return paragraphs;
    }

    // The contents of one paragraph in the offsets of the editor's projection.
    private sealed class HitPlaces
    {
        private readonly ParagraphMap _map;
        private readonly Dictionary<RunContent, ProjectionPiece> _pieces = new(ReferenceEqualityComparer.Instance);
        private List<(int Flat, ProjectionPiece Piece)>? _results;
        private HashSet<RunContent>? _values;

        public HitPlaces(ParagraphMap map)
        {
            _map = map;
            foreach (var piece in map.Projection.Pieces)
            {
                if (piece.Content is null)
                {
                    continue;
                }

                _pieces[piece.Content] = piece;

                // A value shown in place of the stored text of a field stands on the first text of the result. Compared once for each piece: the text of a result can be long and hold many hits.
                if (piece is AtomicPiece { Length: > 0, Content: TextContent text } && !map.Projection.Text.AsSpan(piece.Start, piece.Length).SequenceEqual(text.Text))
                {
                    (_values ??= new HashSet<RunContent>(ReferenceEqualityComparer.Instance)).Add(text);
                }
            }
        }

        public int? Start(RunContent content, int offset) => At(content, offset, end: false);

        public int? End(RunContent content, int offset) => At(content, offset, end: true);

        private int? At(RunContent content, int offset, bool end)
        {
            if (!_map.IndexOf.ContainsKey(content))
            {
                return null;
            }

            var length = content is TextContent stored ? stored.Text.Length : 1;
            if (offset < 0 || offset > length)
            {
                return null;
            }

            if (_pieces.TryGetValue(content, out var piece))
            {
                if (piece.Length == 0)
                {
                    return null;
                }

                // The whole value is the place.
                if (_values?.Contains(content) == true)
                {
                    return end ? piece.End : piece.Start;
                }

                return piece.Start + offset - piece.ContentOffset;
            }

            // Content without a piece in a result that shows a value: the value in front of it.
            return ResultBefore(_map.IndexOf[content]) is { } value ? end ? value.End : value.Start : null;
        }

        private ProjectionPiece? ResultBefore(int flat)
        {
            _results ??=
            [
                .. _map.Projection.Pieces.Where(p => p is AtomicPiece { Atomic: AtomicKind.FieldResult } && p.Length > 0).Select(p => (Flat: _map.FlatOf(p), Piece: p)).OrderBy(r => r.Flat),
            ];
            var low = 0;
            var high = _results.Count;
            while (low < high)
            {
                var mid = (low + high) / 2;
                if (_results[mid].Flat <= flat)
                {
                    low = mid + 1;
                }
                else
                {
                    high = mid;
                }
            }

            return low == 0 ? null : _results[low - 1].Piece;
        }
    }
}
