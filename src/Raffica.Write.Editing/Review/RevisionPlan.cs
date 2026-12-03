using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// What <see cref="TextEditor.ResolveRevisions"/> is going to do, found without changing anything: which selected revisions are resolved and how, which paragraphs and blocks that touches, and the segments the history step is made of.
/// A revision that Write does not resolve (not <see cref="RevisionSupport.Supported"/>, or refused by a rule of the editor: a field over several paragraphs, locked content, a paragraph mark with no paragraph behind it in its own list of
/// blocks, a deletion that would cut a field in two) is left, and so is everything that goes with it (the other half of a move, the revisions that share its paragraph mark).
/// </summary>
internal sealed class RevisionPlan
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private readonly RevisionAction _action;
    private readonly RevisionScan _scan;
    private readonly IReadOnlyList<RevisionItem> _scoped;
    private readonly bool _single;
    private readonly TocIndex _fields;
    private readonly StoryLookup _stories;
    private readonly Dictionary<StoryRef, int> _ranks = [];
    private readonly Dictionary<RevisionItem, int> _indices = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StoryRef, Dictionary<Paragraph, Place>> _places = [];
    private readonly Dictionary<IList<Block>, List<(int Index, int Order)>> _containerParagraphs = new(ReferenceEqualityComparer.Instance);
    private List<MarkerRecord>? _markers;

    private RevisionPlan(WordDocument document, TocIndex fields, RevisionAction action, RevisionScan scan, IReadOnlyList<RevisionItem> scoped, bool single)
    {
        _action = action;
        _scan = scan;
        _scoped = scoped;
        _single = single;
        _fields = fields;
        _stories = new StoryLookup(document);
        foreach (var item in scan.Items)
        {
            _ranks.TryAdd(item.Story, _ranks.Count);
            _indices[item] = _indices.Count;
        }
    }

    /// <summary>The revisions that are resolved, in document order, each half of a move and each mark counted.</summary>
    public IReadOnlyList<RevisionItem> Resolved { get; private set; } = [];

    /// <summary>The places that change, in document order (story by story as the scan lists them, then paragraph by paragraph), at most one for each block of a list; changes in one list come in ascending order.</summary>
    public IReadOnlyList<Segment> Segments { get; private set; } = [];

    /// <summary>One place of a change: the paragraphs or the block it covers (a paragraph joined into the one behind it comes with it) in one list of blocks.</summary>
    /// <param name="Story">The story of the list.</param>
    /// <param name="Container">The live list.</param>
    /// <param name="Index">The place of the first block in the list before the operation.</param>
    /// <param name="Parts">What is done to each block, in order.</param>
    public sealed record Segment(StoryRef Story, IList<Block> Container, int Index, IReadOnlyList<Touch> Parts);

    /// <summary>What is done to one block: a paragraph (content decisions, marker removals, a join into the next) or an unknown block (a move range marker that goes).</summary>
    public sealed class Touch
    {
        internal Touch(StoryRef story, IList<Block> container, int index, double key, Paragraph? paragraph, Block? block)
        {
            Story = story;
            Container = container;
            Index = index;
            Key = key;
            Paragraph = paragraph;
            Block = block;
        }

        public StoryRef Story { get; }

        public IList<Block> Container { get; }

        public int Index { get; }

        public Paragraph? Paragraph { get; }

        public Block? Block { get; }

        /// <summary>What the walk of the document gave: the order of the paragraph (a block between paragraphs lies in between).</summary>
        internal double Key { get; }

        public Dictionary<TrackedChange, ContentDecision> Decisions { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Marks that only lose their marker.</summary>
        public List<XElement> MarkersToRemove { get; } = [];

        /// <summary>Range markers of a move that go.</summary>
        public HashSet<UnknownInline> RangeMarkers { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The paragraph's mark takes effect: it is joined into the paragraph after it.</summary>
        public bool MergesIntoNext { get; internal set; }

        internal HashSet<XElement> ResolvedMarks { get; } = new(ReferenceEqualityComparer.Instance);

        internal List<Unit> Units { get; } = [];
    }

    internal enum UnitKind
    {
        Content,
        Mark,
        MarkerOnly,
        Move,
    }

    internal sealed class Unit(UnitKind kind, List<RevisionItem> items)
    {
        public UnitKind Kind { get; } = kind;

        public List<RevisionItem> Items { get; } = items;

        public bool Merges { get; init; }

        public HashSet<string> MoveNames { get; } = new(StringComparer.Ordinal);
    }

    private readonly record struct Place(StoryRef Story, IList<Block> Container, int Index, int Order, bool InField, bool Locked);

    private sealed record MarkerRecord(StoryRef Story, bool From, bool Start, int Id, string? Name, Paragraph? Paragraph, UnknownInline? Inline, UnknownBlock? Block, IList<Block>? Container, int Index);

    /// <summary>Plans the resolution of <paramref name="scoped"/>, a part of <paramref name="scan"/>.</summary>
    /// <param name="single">The selector is one revision: the exceptions of a mark that stands alone apply (the last mark of the body).</param>
    public static RevisionPlan Build(WordDocument document, TocIndex fields, RevisionAction action, RevisionScan scan, IReadOnlyList<RevisionItem> scoped, bool single)
    {
        var plan = new RevisionPlan(document, fields, action, scan, scoped, single);
        plan.Run();
        return plan;
    }

    private void Run()
    {
        var units = Units();
        while (true)
        {
            var (touches, failed) = Touches(units);
            if (failed.Count > 0)
            {
                units.RemoveAll(failed.Contains);
                continue;
            }

            Resolved = [.. units.SelectMany(u => u.Items).Distinct().OrderBy(i => _indices.GetValueOrDefault(i, int.MaxValue))];
            Segments = Segmented(touches);
            return;
        }
    }

    // The units of work the scoped revisions make: a revision, or the halves of a move together.
    private List<Unit> Units()
    {
        var units = new List<Unit>();
        var scopedSet = new HashSet<RevisionItem>(_scoped, ReferenceEqualityComparer.Instance);
        var movesDone = new HashSet<string>(StringComparer.Ordinal);
        var halves = new Dictionary<string, List<RevisionItem>>(StringComparer.Ordinal);
        foreach (var half in _scan.Items)
        {
            if (half.Target == RevisionTarget.Content && half.Kind is RevisionKind.MoveFrom or RevisionKind.MoveTo && half.MoveName is { } halfName)
            {
                if (!halves.TryGetValue(halfName, out var list))
                {
                    halves[halfName] = list = [];
                }

                list.Add(half);
            }
        }

        foreach (var item in _scoped)
        {
            if (item.Target == RevisionTarget.Content && item.Kind is RevisionKind.MoveFrom or RevisionKind.MoveTo)
            {
                if (item.MoveName is not { } name || !movesDone.Add(name))
                {
                    continue;
                }

                var group = halves[name];

                // A move is resolved whole or not at all: every half supported, and (unless one revision stands for it) every half selected.
                if (group.All(i => i.Support == RevisionSupport.Supported) && (_single || group.All(scopedSet.Contains)))
                {
                    var unit = new Unit(UnitKind.Move, group);
                    unit.MoveNames.Add(name);
                    units.Add(unit);
                }

                continue;
            }

            if (item.Support == RevisionSupport.Supported)
            {
                if (item.Target == RevisionTarget.Content && item.Kind is RevisionKind.Insert or RevisionKind.Delete)
                {
                    units.Add(new Unit(UnitKind.Content, [item]));
                }
                else if (item.Target == RevisionTarget.ParagraphMark)
                {
                    units.Add(new Unit(UnitKind.Mark, [item]) { Merges = TakesEffect(item) });
                }

                continue;
            }

            // A mark that cannot take effect: only its marker goes, as Word does for the one revision (the last mark of the body), and for a rejected deletion in front of a table.
            if (item.Target == RevisionTarget.ParagraphMark
                && ((item.Support == RevisionSupport.UnsupportedMarkAtBodyEnd && _single) || (item.Support == RevisionSupport.UnsupportedMarkBeforeTable && _action == RevisionAction.Reject)))
            {
                units.Add(new Unit(UnitKind.MarkerOnly, [item]));
            }
        }

        return units;
    }

    // An accepted deletion or a rejected insertion of a paragraph mark: the paragraph is joined to the next.
    private bool TakesEffect(RevisionItem item)
    {
        var removal = item.Change is TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom;
        return _action == RevisionAction.Accept ? removal : !removal;
    }

    private static ContentDecision DecisionFor(RevisionItem item, RevisionAction action)
    {
        var insertion = item.Kind is RevisionKind.Insert or RevisionKind.MoveTo;
        var remove = action == RevisionAction.Accept ? !insertion : insertion;
        return new ContentDecision(remove, Restore: !remove && !insertion);
    }

    // The touches the units make, and the units that cannot be done (a paragraph that cannot be touched, a join that cannot be made, a deletion that cuts a field).
    private (Dictionary<Paragraph, Touch> Touches, HashSet<Unit> Failed) Touches(List<Unit> units)
    {
        var failed = new HashSet<Unit>();
        var touches = new Dictionary<Paragraph, Touch>(ReferenceEqualityComparer.Instance);
        var blocks = new List<Touch>();
        _blockTouches = blocks;

        Touch? Of(Unit unit, StoryRef story, Paragraph paragraph)
        {
            if (!PlacesOf(story).TryGetValue(paragraph, out var place) || place.InField || place.Locked)
            {
                failed.Add(unit);
                return null;
            }

            if (!touches.TryGetValue(paragraph, out var touch))
            {
                touches[paragraph] = touch = new Touch(place.Story, place.Container, place.Index, place.Order, paragraph, null);
            }

            if (!touch.Units.Contains(unit))
            {
                touch.Units.Add(unit);
            }

            return touch;
        }

        foreach (var unit in units)
        {
            foreach (var item in unit.Items)
            {
                if (Of(unit, item.Story, item.Position.Paragraph) is not { } touch)
                {
                    break;
                }

                switch (unit.Kind)
                {
                    case UnitKind.Content or UnitKind.Move when item.Handle is TrackedChange wrapper:
                        touch.Decisions[wrapper] = DecisionFor(item, _action);
                        break;
                    case UnitKind.Mark or UnitKind.MarkerOnly when item.Handle is XElement mark:
                        touch.ResolvedMarks.Add(mark);
                        if (unit.Merges)
                        {
                            touch.MergesIntoNext = true;
                        }
                        else
                        {
                            touch.MarkersToRemove.Add(mark);
                        }

                        break;
                    default:
                        failed.Add(unit);
                        break;
                }
            }
        }

        AddRangeMarkers(units, touches, blocks, failed);

        // A deletion must not cut a field: what is removed from a paragraph holds whole fields only.
        foreach (var touch in touches.Values)
        {
            if (touch.Decisions.Any(d => d.Value.Remove) && !FieldsAreWhole(touch))
            {
                failed.UnionWith(touch.Units);
            }
        }

        // A paragraph mark that takes effect needs the paragraph after it in its own list, free to be touched, and nothing in its own properties that would be lost.
        foreach (var touch in touches.Values.Where(t => t.MergesIntoNext))
        {
            if (!CanJoinWithNext(touch))
            {
                failed.UnionWith(touch.Units.Where(u => u.Merges));
            }
        }

        return (touches, failed);
    }

    private List<Touch> _blockTouches = [];

    private bool CanJoinWithNext(Touch touch)
    {
        var paragraph = touch.Paragraph!;
        var at = touch.Index + 1;
        if (at >= touch.Container.Count || touch.Container[at] is not Paragraph next)
        {
            return false;
        }

        return PlacesOf(touch.Story).TryGetValue(next, out var place) && !place.InField && !place.Locked && ParagraphMerge.CanBeJoined(paragraph, touch.ResolvedMarks);
    }

    // True when the inlines under the paragraph's removed wrappers, in order, have only whole fields.
    private static bool FieldsAreWhole(Touch touch)
    {
        var removed = new List<Inline>();
        var stack = new Stack<(IList<Inline> List, int Index, int Depth, bool Removed)>();
        stack.Push((touch.Paragraph!.Inlines, 0, 0, false));
        while (stack.Count > 0)
        {
            var (list, index, depth, inside) = stack.Pop();
            while (index < list.Count)
            {
                var inline = list[index++];
                var nowInside = inside || (inline is TrackedChange wrapper && touch.Decisions.TryGetValue(wrapper, out var d) && d.Remove);
                if (inside)
                {
                    removed.Add(inline);
                }

                if (ParagraphMap.ChildrenOf(inline) is { } children && depth < RevisionOperations.FlattenDepth)
                {
                    stack.Push((list, index, depth, inside));
                    stack.Push((children, 0, depth + 1, nowInside));
                    break;
                }
            }
        }

        return RevisionOperations.FieldsAreWhole(removed);
    }

    // The range markers of the moves in the units: every start with the name of a move, and every end with the id of such a start. A paragraph or a list a marker stands in that cannot be touched fails the move.
    private void AddRangeMarkers(List<Unit> units, Dictionary<Paragraph, Touch> touches, List<Touch> blocks, HashSet<Unit> failed)
    {
        var moves = units.Where(u => u.Kind == UnitKind.Move).ToList();
        if (moves.Count == 0)
        {
            return;
        }

        var byName = new Dictionary<string, Unit>(StringComparer.Ordinal);
        foreach (var move in moves)
        {
            foreach (var name in move.MoveNames)
            {
                byName[name] = move;
            }
        }

        _markers ??= FindMarkers(moves.SelectMany(m => m.Items).Select(i => i.Story).Distinct().ToList());
        var owners = new Dictionary<(StoryRef, bool, int), Unit>();
        foreach (var marker in _markers.Where(m => m.Start && m.Name is not null && byName.ContainsKey(m.Name)))
        {
            owners[(marker.Story, marker.From, marker.Id)] = byName[marker.Name!];
        }

        foreach (var marker in _markers)
        {
            if (!owners.TryGetValue((marker.Story, marker.From, marker.Id), out var unit))
            {
                continue;
            }

            if (marker.Paragraph is { } paragraph)
            {
                if (!PlacesOf(marker.Story).TryGetValue(paragraph, out var place) || place.InField || place.Locked)
                {
                    failed.Add(unit);
                    continue;
                }

                if (!touches.TryGetValue(paragraph, out var touch))
                {
                    touches[paragraph] = touch = new Touch(place.Story, place.Container, place.Index, place.Order, paragraph, null);
                }

                touch.RangeMarkers.Add(marker.Inline!);
                if (!touch.Units.Contains(unit))
                {
                    touch.Units.Add(unit);
                }
            }
            else
            {
                var touch = new Touch(marker.Story, marker.Container!, marker.Index, KeyOfBlock(marker.Container!, marker.Index), null, marker.Block);
                touch.Units.Add(unit);
                blocks.Add(touch);
            }
        }
    }

    private double KeyOfBlock(IList<Block> container, int index)
    {
        if (!_containerParagraphs.TryGetValue(container, out var paragraphs) || paragraphs.Count == 0)
        {
            return 0;
        }

        var before = paragraphs.FindLastIndex(p => p.Index < index);
        return before < 0 ? paragraphs[0].Order - 0.5 : paragraphs[before].Order + 0.5;
    }

    // Every move range marker of the stories, inside paragraphs and as blocks of the lists of paragraphs (and of the story).
    private List<MarkerRecord> FindMarkers(List<StoryRef> stories)
    {
        var found = new List<MarkerRecord>();
        foreach (var story in stories)
        {
            var seen = new HashSet<IList<Block>>(ReferenceEqualityComparer.Instance);
            foreach (var (paragraph, place) in PlacesOf(story))
            {
                foreach (var inline in RevisionOperations.Flatten(paragraph.Inlines))
                {
                    if (inline is UnknownInline unknown && RevisionOperations.MoveMarkerOf(unknown.Content.Element) is { } kind)
                    {
                        found.Add(new MarkerRecord(story, kind.From, kind.Start, RevisionOperations.MarkerId(unknown.Content.Element), RevisionOperations.MarkerName(unknown.Content.Element), paragraph, unknown, null, null, 0));
                    }
                }

                seen.Add(place.Container);
            }

            if (_stories.TryBlocks(story) is { } root)
            {
                seen.Add(root);
            }

            foreach (var container in seen)
            {
                for (var i = 0; i < container.Count; i++)
                {
                    if (container[i] is UnknownBlock block && RevisionOperations.MoveMarkerOf(block.Content.Element) is { } kind)
                    {
                        found.Add(new MarkerRecord(story, kind.From, kind.Start, RevisionOperations.MarkerId(block.Content.Element), RevisionOperations.MarkerName(block.Content.Element), null, null, block, container, i));
                    }
                }
            }
        }

        return found;
    }

    // The paragraphs of a story as the editor reaches them (a row with a tracked deletion is not entered), with their place in their list.
    private Dictionary<Paragraph, Place> PlacesOf(StoryRef story)
    {
        if (_places.TryGetValue(story, out var known))
        {
            return known;
        }

        var places = new Dictionary<Paragraph, Place>(ReferenceEqualityComparer.Instance);
        _places[story] = places;
        if (_stories.TryBlocks(story) is { } blocks)
        {
            var order = 0;
            foreach (var (paragraph, inField, locked, container, index) in DocumentSearch.Paragraphs(blocks, _fields))
            {
                places[paragraph] = new Place(story, container, index, order, inField, locked);
                if (!_containerParagraphs.TryGetValue(container, out var list))
                {
                    _containerParagraphs[container] = list = [];
                }

                list.Add((index, order));
                order++;
            }
        }

        return places;
    }

    // The segments: the touches in document order, a paragraph that is joined into the next one with that one (and so on while the next is joined too).
    private List<Segment> Segmented(Dictionary<Paragraph, Touch> touches)
    {
        var ordered = touches.Values.Concat(_blockTouches).OrderBy(t => _ranks.GetValueOrDefault(t.Story, int.MaxValue)).ThenBy(t => t.Key).ThenBy(t => t.Index).ToList();
        var consumed = new HashSet<Touch>(ReferenceEqualityComparer.Instance);
        var segments = new List<Segment>();
        foreach (var touch in ordered)
        {
            if (!consumed.Add(touch))
            {
                continue;
            }

            var parts = new List<Touch> { touch };
            var current = touch;
            while (current.MergesIntoNext)
            {
                var next = (Paragraph)current.Container[current.Index + 1];
                if (!touches.TryGetValue(next, out var following))
                {
                    var place = PlacesOf(current.Story)[next];
                    following = new Touch(place.Story, place.Container, place.Index, place.Order, next, null);
                }

                consumed.Add(following);
                parts.Add(following);
                current = following;
            }

            segments.Add(new Segment(touch.Story, touch.Container, touch.Index, parts));
        }

        return segments;
    }
}
