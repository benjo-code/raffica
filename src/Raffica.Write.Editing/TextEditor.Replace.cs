using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>What <see cref="TextEditor.ReplaceAll"/> did.</summary>
/// <param name="Result">The one step that holds every changed paragraph; null when nothing was replaced.</param>
/// <param name="Replaced">How many of the hits were replaced.</param>
/// <param name="Skipped">How many were left as they are: stale, not replaceable, or overlapping a hit that was replaced.</param>
public sealed record ReplaceAllResult(EditResult? Result, int Replaced, int Skipped);

/// <summary>Replacing hits of the search. Every hit is checked before the first change; each paragraph is then rewritten in one pass, so the cost grows with the text and the hits, not with their product.</summary>
public sealed partial class TextEditor
{
    /// <summary>A test seam: runs after each paragraph of a replace was rewritten, so with the model changed and no edit raised yet.</summary>
    internal Action? AfterParagraphRewritten { get; set; }

    /// <summary>
    /// Replaces one hit with the text as one history step and puts the caret behind the new text. Null, with nothing changed, when the hit is stale or not replaceable (see <see cref="ReplaceAll"/>, which says what the new
    /// text looks like).
    /// </summary>
    public EditResult? Replace(SearchHit hit, string replacement)
    {
        ArgumentNullException.ThrowIfNull(hit);
        return ReplaceAll([hit], replacement).Result;
    }

    /// <summary>
    /// Replaces every one of the hits with the text as <b>one</b> history step, with one <see cref="BlockChange"/> (a paragraph for a paragraph) for every changed paragraph, the paragraphs in the order of their first hit.
    /// The caret ends behind the new text of the first replaced hit of the first of them.
    /// <para>
    /// Skipped and counted, never an error: a hit that is not replaceable (<see cref="SearchHit.Replaceable"/>), a hit of another state of the document (its stamp) or one whose text is not where it was
    /// (<see cref="RangesOf"/>: an undo brings the state back with other paragraphs), a hit of another document, a hit in a field or in locked content or crossing the edge of a link, content control or insertion (also when it claims to be
    /// replaceable), and a hit that overlaps one that is replaced (the same hit twice included). All hits are checked before the first change.
    /// </para>
    /// <para>
    /// The new text takes the formatting of the first replaced character and stays in the link, content control or tracked insertion that holds the hit; a link or control left without text stays. Bookmarks and comment marks are
    /// kept (Word removes those wholly inside a hit): the new text goes in front of the marks inside the hit and, as in Word, outside a range whose start or end the hit crosses. A tab becomes a tab content; the text stays one
    /// paragraph (line breaks become a blank, as in a paste into a control of one line) and control characters and what XML cannot hold are left out. An empty text deletes; an emptied paragraph stays.
    /// </para>
    /// The editor does not know that only the first blocks of a file are open: such a document must not be given to it.
    /// </summary>
    public ReplaceAllResult ReplaceAll(IReadOnlyList<SearchHit> hits, string replacement)
    {
        ArgumentNullException.ThrowIfNull(hits);
        ArgumentNullException.ThrowIfNull(replacement);
        LastFieldRefusal = null;
        var revision = History.BeginOperation();
        var plans = Plan(hits);
        if (plans.Count == 0)
        {
            return new ReplaceAllResult(null, 0, hits.Count);
        }

        var lines = TextBoundaries.Lines(replacement);
        var text = lines.Count == 1 ? lines[0] : string.Join(" ", lines.Where(l => l.Length > 0));
        var changes = new List<BlockChange>(plans.Count);
        var replaced = 0;
        foreach (var plan in plans)
        {
            var old = plan.Map.Paragraph.Clone();
            Rewrite(plan, text);
            AfterParagraphRewritten?.Invoke();
            replaced += plan.Hits.Count;
            changes.Add(new BlockChange(plan.Story, plan.Container, plan.Index, 1, 1, [old]));
        }

        var first = plans[0];
        var start = first.Hits[0].Offset;
        _document.Edits.Raise();
        var result = new EditResult(new TextPosition(first.Story, first.Map.Paragraph, start + text.Length), changes, Batch: true);
        result.Attribute(_document);
        History.RecordBatch(result, new EditHistory.Point(first.Index, start), revision);
        return new ReplaceAllResult(result, replaced, hits.Count - replaced);
    }

    // The hits that are replaced, by paragraph in the order of their first hit, the hits of a paragraph in reading order. Reads only.
    private List<ParagraphPlan> Plan(IReadOnlyList<SearchHit> hits)
    {
        var stamp = _document.Edits.Stamp;

        // Hits of one paragraph are brought together before their places are asked for: asked in another order every hit would read its paragraph again.
        var groups = new Dictionary<(StoryRef Story, Paragraph Paragraph), List<SearchHit>>();
        var order = new List<(StoryRef Story, Paragraph Paragraph)>();
        foreach (var hit in hits)
        {
            if (hit is null || !hit.Replaceable || hit.Stamp != stamp || hit.Paragraph is null)
            {
                continue;
            }

            var key = (hit.Story, hit.Paragraph);
            if (!groups.TryGetValue(key, out var group))
            {
                groups[key] = group = [];
                order.Add(key);
            }

            group.Add(hit);
        }

        var candidates = new List<SearchHit>(hits.Count);
        foreach (var key in order)
        {
            candidates.AddRange(groups[key]);
        }

        var ranges = RangesOf(candidates);
        var places = PlacesOf(order);
        var plans = new List<ParagraphPlan>(order.Count);
        var next = 0;
        foreach (var key in order)
        {
            var group = groups[key];
            var from = next;
            next += group.Count;
            if (!places.TryGetValue(key, out var place) || place.Closed)
            {
                continue;
            }

            var found = new List<(SearchHit Hit, TextRange Range)>(group.Count);
            for (var i = 0; i < group.Count; i++)
            {
                if (ranges[from + i] is { } range)
                {
                    found.Add((group[i], range));
                }
            }

            if (found.Count == 0)
            {
                continue;
            }

            var map = Map(key.Story, key.Paragraph);
            var accepted = Accept(map, found);
            if (accepted.Count > 0)
            {
                plans.Add(new ParagraphPlan(key.Story, place.Container, place.Index, map, accepted));
            }
        }

        return plans;
    }

    // Where each of the paragraphs is, and whether it is closed to a replace (in a field over several paragraphs, or in a block content control that locks its content): one walk of each story, however many paragraphs are asked for.
    private Dictionary<(StoryRef Story, Paragraph Paragraph), (IList<Block> Container, int Index, bool Closed)> PlacesOf(List<(StoryRef Story, Paragraph Paragraph)> wanted)
    {
        var found = new Dictionary<(StoryRef Story, Paragraph Paragraph), (IList<Block> Container, int Index, bool Closed)>();
        var asked = wanted.ToHashSet();
        var stories = new StoryLookup(_document);
        foreach (var story in wanted.Select(w => w.Story).Distinct())
        {
            if (stories.TryBlocks(story) is not { } blocks)
            {
                continue;
            }

            foreach (var place in DocumentSearch.Paragraphs(blocks, _tocs))
            {
                var key = (story, place.Paragraph);
                if (asked.Contains(key))
                {
                    found[key] = (place.Container, place.Index, place.InField || place.Locked);
                }
            }
        }

        return found;
    }

    // Of the hits of one paragraph, those whose content is text or a tab of one list of inlines, outside every field and locked content control, with no edge of a link, control, field or insertion between their ends, and not overlapping one before.
    private static List<ReplacedPiece> Accept(ParagraphMap map, List<(SearchHit Hit, TextRange Range)> found)
    {
        var inField = new int[map.Items.Count + 1];
        foreach (var (begin, end) in map.ComplexFields)
        {
            inField[begin]++;
            inField[end + 1]--;
        }

        foreach (var field in map.SimpleFields)
        {
            if (field.End > field.Start)
            {
                inField[field.Start]++;
                inField[field.End]--;
            }
        }

        // From the changes at each item to the number of items inside a field in front of it.
        var open = 0;
        var covered = 0;
        for (var i = 0; i < inField.Length; i++)
        {
            open += inField[i];
            inField[i] = covered;
            covered += open > 0 ? 1 : 0;
        }

        var locked = LockedLists(map.Paragraph.Inlines);
        var candidates = new List<ReplacedPiece>(found.Count);
        foreach (var (hit, range) in found)
        {
            if (map.IndexOf.TryGetValue(hit.StartContent, out var start) && map.IndexOf.TryGetValue(hit.EndContent, out var end)
                && LengthOf(hit.StartContent) is { } startLength && LengthOf(hit.EndContent) is { } endLength
                && hit.StartOffset >= 0 && hit.StartOffset < startLength && hit.EndOffset > 0 && hit.EndOffset <= endLength
                && (start < end || (start == end && hit.StartOffset < hit.EndOffset))
                && ReferenceEquals(map.Items[start].Owner, map.Items[end].Owner)
                && locked?.Contains(map.Items[start].Owner) != true
                && inField[end + 1] == inField[start]
                && !SearchText.SplitsAPair(((hit.StartContent as TextContent)?.Text, hit.StartOffset), ((hit.EndContent as TextContent)?.Text, hit.EndOffset)))
            {
                candidates.Add(new ReplacedPiece(start, hit.StartOffset, end, hit.EndOffset, range.Start.Offset));
            }
        }

        candidates.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.StartOffset.CompareTo(b.StartOffset));
        var accepted = new List<ReplacedPiece>(candidates.Count);
        var positions = new Dictionary<IList<Inline>, Dictionary<Inline, int>>(ReferenceEqualityComparer.Instance);
        (int Item, int Offset) behind = (-1, 0);
        foreach (var hit in candidates)
        {
            if (hit.Start < behind.Item || (hit.Start == behind.Item && hit.StartOffset < behind.Offset) || CrossesAnEdge(map, hit, positions))
            {
                continue;
            }

            accepted.Add(hit);
            behind = (hit.End, hit.EndOffset);
        }

        return accepted;

        static int? LengthOf(RunContent content) => content switch { TextContent text => text.Text.Length, TabContent => 1, _ => null };
    }

    // The lists of inlines inside a content control that locks its content, at every depth; null when there is none.
    private static HashSet<IList<Inline>>? LockedLists(IList<Inline> inlines)
    {
        HashSet<IList<Inline>>? locked = null;
        var open = new Stack<(IList<Inline> List, bool Locked)>();
        open.Push((inlines, false));
        while (open.Count > 0)
        {
            var (list, within) = open.Pop();
            foreach (var inline in list)
            {
                if (ParagraphMap.ChildrenOf(inline) is not { } children)
                {
                    continue;
                }

                var held = within || (inline is ContentControlInline control && SearchText.LocksContent(control.Properties));
                if (held)
                {
                    (locked ??= new HashSet<IList<Inline>>(ReferenceEqualityComparer.Instance)).Add(children);
                }

                open.Push((children, held));
            }
        }

        return locked;
    }

    // True when a link, a content control, a simple field or an insertion (or moved text) stands between the first and the last run of the hit.
    private static bool CrossesAnEdge(ParagraphMap map, ReplacedPiece hit, Dictionary<IList<Inline>, Dictionary<Inline, int>> positions)
    {
        var (first, last) = (map.Items[hit.Start].Run, map.Items[hit.End].Run);
        if (ReferenceEquals(first, last))
        {
            return false;
        }

        var owner = map.Items[hit.Start].Owner;
        var places = PlacesIn(owner, positions);
        for (var i = places[first] + 1; i < places[last]; i++)
        {
            if (owner[i] is Hyperlink or ContentControlInline or SimpleField or TrackedChange { Kind: not (TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom) })
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<Inline, int> PlacesIn(IList<Inline> list, Dictionary<IList<Inline>, Dictionary<Inline, int>> known)
    {
        if (!known.TryGetValue(list, out var places))
        {
            places = new Dictionary<Inline, int>(list.Count, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < list.Count; i++)
            {
                places[list[i]] = i;
            }

            known[list] = places;
        }

        return places;
    }

    private static void Rewrite(ParagraphPlan plan, string text)
    {
        var lists = new Dictionary<IList<Inline>, List<ReplacedPiece>>(ReferenceEqualityComparer.Instance);
        foreach (var hit in plan.Hits)
        {
            var owner = plan.Map.Items[hit.Start].Owner;
            if (!lists.TryGetValue(owner, out var hits))
            {
                lists[owner] = hits = [];
            }

            hits.Add(hit);
        }

        foreach (var (list, hits) in lists)
        {
            new ListRewrite(plan.Map, list, hits, text).Run();
        }

        RemoveEmptiedInsertions(plan.Map.Paragraph.Inlines, lists);
    }

    // A tracked insertion that lost its last content goes, as it does when its text is deleted. A link or a control stays (Word leaves an empty link).
    private static void RemoveEmptiedInsertions(IList<Inline> list, Dictionary<IList<Inline>, List<ReplacedPiece>> rewritten)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (ParagraphMap.ChildrenOf(list[i]) is not { } children)
            {
                continue;
            }

            RemoveEmptiedInsertions(children, rewritten);
            if (list[i] is TrackedChange && children.Count == 0 && rewritten.ContainsKey(children))
            {
                list.RemoveAt(i);
            }
        }
    }

    private sealed record ParagraphPlan(StoryRef Story, IList<Block> Container, int Index, ParagraphMap Map, List<ReplacedPiece> Hits);

    // A hit that is replaced: the flat items of its first and last content, the offsets in them, and the offset of its start in the editor's text.
    private readonly record struct ReplacedPiece(int Start, int StartOffset, int End, int EndOffset, int Offset);

    // One pass over the runs of one list of inlines that replaces its hits (in reading order, not overlapping). The list is built anew and each run's content once.
    private sealed class ListRewrite(ParagraphMap map, IList<Inline> list, List<ReplacedPiece> hits, string text)
    {
        private readonly List<Inline> _output = new(list.Count);
        private int _next;
        private ReplacedPiece? _open;

        // Set while the new text of the open hit waits for the end of a range the hit crosses: the place in the list behind which it goes, and the marks that go behind it.
        private int _anchor = -1;
        private Run? _template;
        private List<Inline>? _held;
        private HashSet<int>? _crossedComments;
        private HashSet<Inline>? _crossing;

        public void Run()
        {
            for (var i = 0; i < list.Count; i++)
            {
                var inline = list[i];
                if (_anchor >= 0 && IsMark(inline))
                {
                    (_held ??= []).Add(inline);
                }
                else if (inline is Run run && (_open is not null || StartsIn(run)))
                {
                    Rewrite(run, i);
                }
                else
                {
                    _output.Add(inline);
                }

                if (i == _anchor)
                {
                    Release();
                }
            }

            list.Clear();
            foreach (var inline in _output)
            {
                list.Add(inline);
            }
        }

        private bool StartsIn(Run run) => _next < hits.Count && ReferenceEquals(map.Items[hits[_next].Start].Run, run);

        // A bookmark or comment mark, or a run that holds nothing but references to comments whose range does not end in front of the new text.
        private bool IsMark(Inline inline) => inline switch
        {
            BookmarkStart or CommentRangeStart => true,
            BookmarkEnd => !CrossingEnd(inline),
            CommentRangeEnd => !CrossingEnd(inline),
            Run run => run.Content.Count > 0 && run.Content.All(c => c is CommentReference reference && _crossedComments?.Contains(reference.Id) != true),
            _ => false,
        };

        private bool CrossingEnd(Inline inline) => _crossing?.Contains(inline) == true;

        private void Rewrite(Run run, int at)
        {
            var contents = new List<RunContent>(run.Content.Count);
            var line = new System.Text.StringBuilder();
            foreach (var content in run.Content)
            {
                var flat = map.IndexOf[content];
                if (content is TextContent stored)
                {
                    Rewrite(stored, flat, at, contents, line);
                    continue;
                }

                if (_open is null && _next < hits.Count && hits[_next].Start == flat)
                {
                    Open(run, at, contents, line, null);
                    Flush(contents, line, null);
                }

                if (_open is not { } hit)
                {
                    contents.Add(content);
                    continue;
                }

                // What a text delete takes: the tab, and the page break Word has noted. Anything else without a character stays.
                if (content is not (TabContent or UnknownRunContent { Content.Element.Name.LocalName: "lastRenderedPageBreak" }))
                {
                    contents.Add(content);
                }

                if (hit.End == flat)
                {
                    _open = null;
                }
            }

            run.Content.Clear();
            foreach (var content in contents)
            {
                run.Content.Add(content);
            }

            if (contents.Count > 0)
            {
                _output.Add(run);
            }
        }

        // What is left of one text, with the new text of the hits that start in it. The text object is used for the first piece.
        private void Rewrite(TextContent stored, int flat, int at, List<RunContent> contents, System.Text.StringBuilder line)
        {
            var value = stored.Text;
            if (_open is null && !(_next < hits.Count && hits[_next].Start == flat))
            {
                contents.Add(stored);
                return;
            }

            TextContent? reuse = stored;
            var position = 0;
            while (true)
            {
                if (_open is { } hit)
                {
                    if (hit.End != flat)
                    {
                        break;
                    }

                    position = hit.EndOffset;
                    _open = null;
                }
                else if (_next < hits.Count && hits[_next].Start == flat)
                {
                    var starting = hits[_next];
                    line.Append(value, position, starting.StartOffset - position);
                    position = starting.StartOffset;
                    reuse = Open(map.Items[flat].Run, at, contents, line, reuse);
                }
                else
                {
                    line.Append(value, position, value.Length - position);
                    break;
                }
            }

            Flush(contents, line, reuse);
        }

        // Starts the next hit in a run: its new text goes here, unless the hit crosses the end of a range further on. Returns the text object still free for the next piece.
        private TextContent? Open(Run run, int at, List<RunContent> contents, System.Text.StringBuilder line, TextContent? reuse)
        {
            var hit = hits[_next++];
            _open = hit;
            if (text.Length == 0)
            {
                return reuse;
            }

            var last = map.Items[hit.End].Run;
            if (!ReferenceEquals(run, last) && FindCrossedEnd(at, last))
            {
                _template = EmptyCopy(run);
                return reuse;
            }

            foreach (var content in Contents(text))
            {
                if (content is TextContent added)
                {
                    line.Append(added.Text);
                }
                else
                {
                    reuse = Flush(contents, line, reuse);
                    contents.Add(content);
                }
            }

            return reuse;
        }

        private static TextContent? Flush(List<RunContent> contents, System.Text.StringBuilder line, TextContent? reuse)
        {
            if (line.Length == 0)
            {
                return reuse;
            }

            if (reuse is not null)
            {
                reuse.Text = line.ToString();
                contents.Add(reuse);
            }
            else
            {
                contents.Add(new TextContent(line.ToString()));
            }

            line.Clear();
            return null;
        }

        // Looks between the first and the last run of a hit for the end of a bookmark or comment range that began in front of the hit. When there is one, the new text waits for the last of them (and the reference that follows a comment's end).
        private bool FindCrossedEnd(int at, Run last)
        {
            var bookmarks = new HashSet<int>();
            var comments = new HashSet<int>();
            var anchor = -1;
            HashSet<Inline>? crossing = null;
            HashSet<int>? crossed = null;
            var end = at + 1;
            for (; end < list.Count && !ReferenceEquals(list[end], last); end++)
            {
                foreach (var inline in BookmarkOperations.InlinesOf([list[end]]))
                {
                    switch (inline)
                    {
                        case BookmarkStart start:
                            bookmarks.Add(start.Id);
                            break;
                        case CommentRangeStart start:
                            comments.Add(start.Id);
                            break;
                        case BookmarkEnd bookmark when !bookmarks.Contains(bookmark.Id):
                            (crossing ??= new HashSet<Inline>(ReferenceEqualityComparer.Instance)).Add(inline);
                            anchor = end;
                            break;
                        case CommentRangeEnd comment when !comments.Contains(comment.Id):
                            (crossing ??= new HashSet<Inline>(ReferenceEqualityComparer.Instance)).Add(inline);
                            (crossed ??= []).Add(comment.Id);
                            anchor = end;
                            break;
                        default:
                            break;
                    }
                }
            }

            if (anchor < 0)
            {
                return false;
            }

            while (anchor + 1 < end && list[anchor + 1] is Run next && next.Content.Count > 0 && next.Content.All(c => c is CommentReference reference && crossed?.Contains(reference.Id) == true))
            {
                anchor++;
            }

            _anchor = anchor;
            _crossing = crossing;
            _crossedComments = crossed;
            return true;
        }

        // The new text behind the crossed end, then the marks that were held back for it.
        private void Release()
        {
            var added = _template!;
            foreach (var content in Contents(text))
            {
                added.Content.Add(content);
            }

            _output.Add(added);
            if (_held is not null)
            {
                _output.AddRange(_held);
            }

            _anchor = -1;
            _template = null;
            _held = null;
            _crossing = null;
            _crossedComments = null;
        }
    }
}
