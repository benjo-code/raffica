using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// What <see cref="TextEditor.ResolveRevisions"/> is going to do, found without changing anything: which selected revisions are resolved and how, which paragraphs and blocks that touches, and the segments the history step is made of.
/// A revision that Write does not resolve is left, and so is everything that goes with it (the other half of a move, the revisions that share its paragraph mark). What is left comes from two places: the scan's own
/// verdict (<see cref="RevisionItem.Support"/>: a wrapper around rows or cells, a cell change, a numbering change, a revision in a comment, a mark before a table or at the end of the body) and a rule of the editor (a field over
/// several paragraphs, locked content, a paragraph mark with no paragraph behind it in its own list of blocks, a deletion that would cut a field in two). <see cref="RevisionSupport.UnpairedMove"/> is not left: a move half with no
/// partner is resolved on its own, as Word does (Task 7); the rule that "not Supported means not resolved" in the text of <see cref="RevisionSupport"/> holds unless a member says otherwise.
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
    private readonly WordDocument _document;
    private readonly TableRevisions.Map? _map;
    private readonly Dictionary<Table, TableWork> _workByTable = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<RevisionItem> _extra = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Table, bool> _inFieldByTable = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Paragraph, List<RevisionItem>>? _byParagraph;
    private Dictionary<TableCell, List<RevisionItem>>? _byCell;
    private Dictionary<object, RevisionItem>? _deletedContent;
    private HashSet<SectionProperties>? _sectionsOfDocument;
    private List<MarkerRecord>? _markers;

    private RevisionPlan(WordDocument document, TocIndex fields, RevisionAction action, RevisionScan scan, IReadOnlyList<RevisionItem> scoped, bool single)
    {
        _document = document;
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

        // The tables are looked at only when a revision is about one: a row, or a property of a table, a row or a cell. (A row with a tracked deletion is read for the paragraphs in it.)
        var tableStories = scan.Items.Where(i => i.Target is RevisionTarget.Row or RevisionTarget.TableProperties or RevisionTarget.TableGrid or RevisionTarget.TableRowExceptions or RevisionTarget.RowProperties or RevisionTarget.CellProperties)
            .Select(i => i.Story).Distinct().ToList();
        if (tableStories.Count > 0)
        {
            _map = new TableRevisions.Map();
            foreach (var story in tableStories)
            {
                if (_stories.TryBlocks(story) is { } root)
                {
                    _map.Add(root);
                }
            }
        }
    }

    /// <summary>The revisions that are resolved, in document order, each half of a move and each mark counted.</summary>
    public IReadOnlyList<RevisionItem> Resolved { get; private set; } = [];

    /// <summary>True when the action accepts, false when it rejects.</summary>
    public bool Accepts => _action == RevisionAction.Accept;

    /// <summary>The changes of section properties that are resolved, in document order; their sections are swapped in place (<see cref="EditResult.Sections"/>), no block of a list is replaced for them.</summary>
    public IReadOnlyList<RevisionItem> SectionChanges { get; private set; } = [];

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

        /// <summary>The changes of run, mark and paragraph properties of this paragraph that are resolved.</summary>
        public List<RevisionItem> PropertyItems { get; } = [];

        /// <summary>Set for the touch of a table block: the table's own work (its folded paragraphs are in <see cref="TableWork.Inner"/>).</summary>
        public TableWork? Work { get; internal set; }

        internal List<Unit> Units { get; } = [];
    }

    internal enum UnitKind
    {
        Content,
        Mark,
        MarkerOnly,
        Move,
        Property,
        Section,
        Table,
        Row,
    }

    /// <summary>What a row revision does to its row.</summary>
    internal enum RowAction
    {
        /// <summary>The row stays and its markers go (an accepted insertion).</summary>
        Keep,

        /// <summary>The row stays, its markers go and its deleted text comes back (a rejected deletion).</summary>
        Restore,

        /// <summary>The row goes (an accepted deletion, a rejected insertion).</summary>
        Remove,
    }

    /// <summary>The revisions of one outermost table that are resolved, with the paragraph changes inside it (they are made on the table, in the same step, as the table is one block of its list).</summary>
    internal sealed class TableWork(Table outer, StoryRef story, IList<Block> container)
    {
        public Table Outer { get; } = outer;

        public StoryRef Story { get; } = story;

        public IList<Block> Container { get; } = container;

        /// <summary>Changes of properties of the table, its grid, a row, a cell or a row's exceptions.</summary>
        public List<(RevisionItem Item, TableRevisions.Info Info)> Properties { get; } = [];

        /// <summary>Row revisions.</summary>
        public List<(RevisionItem Item, TableRevisions.Info Info, RowAction Action)> Rows { get; } = [];

        /// <summary>The places of paragraphs inside the table that change.</summary>
        public List<Segment> Inner { get; internal set; } = [];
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

            Resolved = [.. units.SelectMany(u => u.Items).Concat(_extra).Distinct().OrderBy(i => _indices.GetValueOrDefault(i, int.MaxValue))];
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
                if (item.MoveName is not { } name)
                {
                    // A half with no name has no partner: Word resolves it by itself as a plain revision (probed, Docs/write-word-check.md).
                    if (item.Support == RevisionSupport.UnpairedMove)
                    {
                        units.Add(new Unit(UnitKind.Move, [item]));
                    }

                    continue;
                }

                if (!movesDone.Add(name))
                {
                    continue;
                }

                var group = halves[name];

                // A move is resolved whole or not at all: every half supported, and (unless one revision stands for it) every half selected. Halves that have no partner (a moveFrom without a moveTo, or the reverse) are resolved on their own, as Word does.
                if (group.All(i => i.Support is RevisionSupport.Supported or RevisionSupport.UnpairedMove) && (_single || group.All(scopedSet.Contains)))
                {
                    var unit = new Unit(UnitKind.Move, group);
                    unit.MoveNames.Add(name);
                    units.Add(unit);
                }

                continue;
            }

            // What stands in a row with a tracked deletion is resolved with the row (accepted: it goes with it; rejected: its deleted text comes back), never by itself.
            if (item.Target is RevisionTarget.Content or RevisionTarget.ParagraphMark or RevisionTarget.RunProperties or RevisionTarget.ParagraphProperties
                && _map?.DeletedRowOf(item.Position.Paragraph) is not null)
            {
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
                else if (item.Target is RevisionTarget.RunProperties or RevisionTarget.ParagraphProperties)
                {
                    units.Add(new Unit(UnitKind.Property, [item]));
                }
                else if (item.Target == RevisionTarget.SectionProperties)
                {
                    units.Add(new Unit(UnitKind.Section, [item]));
                }
                else if (item.Target == RevisionTarget.Row)
                {
                    units.Add(new Unit(UnitKind.Row, [item]));
                }
                else if (item.Target is RevisionTarget.TableProperties or RevisionTarget.TableGrid or RevisionTarget.TableRowExceptions or RevisionTarget.RowProperties or RevisionTarget.CellProperties)
                {
                    units.Add(new Unit(UnitKind.Table, [item]));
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
            if (unit.Kind is UnitKind.Section or UnitKind.Table or UnitKind.Row)
            {
                continue;
            }

            foreach (var item in unit.Items)
            {
                if (Of(unit, item.Story, item.Position.Paragraph) is not { } touch)
                {
                    break;
                }

                switch (unit.Kind)
                {
                    case UnitKind.Property:
                        if (!PropertyRevisions.CanResolve(item))
                        {
                            failed.Add(unit);
                            break;
                        }

                        touch.PropertyItems.Add(item);
                        if (item.Target == RevisionTarget.ParagraphProperties || item.Owner is Paragraph)
                        {
                            // Its mark may then be joined into the next paragraph: the change goes with the paragraph's properties.
                            touch.ResolvedMarks.Add((XElement)item.Handle);
                        }

                        break;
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

        TableWorks(units, blocks, failed);
        return (touches, failed);
    }

    // The sections, tables and rows the units change: which of them can be resolved here, and the touch of each table block. A unit that cannot be resolved goes into failed (it is left, counted).
    private void TableWorks(List<Unit> units, List<Touch> blocks, HashSet<Unit> failed)
    {
        _workByTable.Clear();
        _extra.Clear();
        var sections = new List<RevisionItem>();
        var tableTouches = new Dictionary<Table, Touch>(ReferenceEqualityComparer.Instance);
        foreach (var unit in units.Where(u => u.Kind is UnitKind.Section or UnitKind.Table or UnitKind.Row))
        {
            var item = unit.Items[0];
            if (unit.Kind == UnitKind.Section)
            {
                _sectionsOfDocument ??= new HashSet<SectionProperties>(SectionList.Of(_document).Select(s => s.Properties), ReferenceEqualityComparer.Instance);
                if (item.Owner is SectionProperties live && _sectionsOfDocument.Contains(live) && PropertyRevisions.CanResolve(item))
                {
                    sections.Add(item);
                }
                else
                {
                    failed.Add(unit);
                }

                continue;
            }

            var info = _map?.Of(item.Owner);
            if (info is null || info.Locked || InField(info) || !Applicable(item, info, unit.Kind, out var action))
            {
                failed.Add(unit);
                continue;
            }

            var outer = info.Outer;
            if (!tableTouches.TryGetValue(outer, out var tableTouch))
            {
                var outerInfo = _map!.Of(outer)!;
                PlacesOf(item.Story);
                var work = new TableWork(outer, item.Story, outerInfo.List);
                _workByTable[outer] = work;
                var index = IndexIn(outerInfo.List, outer);
                tableTouch = new Touch(item.Story, outerInfo.List, index, KeyOfBlock(outerInfo.List, index), null, outer) { Work = work };
                tableTouches[outer] = tableTouch;
                blocks.Add(tableTouch);
            }

            tableTouch.Units.Add(unit);
            if (unit.Kind == UnitKind.Row)
            {
                tableTouch.Work!.Rows.Add((item, info, action));
            }
            else
            {
                tableTouch.Work!.Properties.Add((item, info));
            }
        }

        SectionChanges = sections;
    }

    private static int IndexIn(IList<Block> list, Block block)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], block))
            {
                return i;
            }
        }

        return -1;
    }

    // A table inside a field that spans paragraphs is left alone, as every paragraph there is (asked once for each table).
    private bool InField(TableRevisions.Info info)
    {
        if (_inFieldByTable.TryGetValue(info.Outer, out var known))
        {
            return known;
        }

        var outerInfo = _map!.Of(info.Outer)!;
        var index = IndexIn(outerInfo.List, info.Outer);
        var inField = _fields.FieldsOf(outerInfo.List) is { } ranges && ranges.Any(r => r.First <= index && index <= r.Last);
        _inFieldByTable[info.Outer] = inField;
        return inField;
    }

    // The scan's items by paragraph, by cell and (deleted text) by wrapper, made once: a row looks up what lies in it instead of reading the whole scan.
    private void EnsureIndexes()
    {
        if (_byParagraph is not null)
        {
            return;
        }

        _byParagraph = new Dictionary<Paragraph, List<RevisionItem>>(ReferenceEqualityComparer.Instance);
        _byCell = new Dictionary<TableCell, List<RevisionItem>>(ReferenceEqualityComparer.Instance);
        _deletedContent = new Dictionary<object, RevisionItem>(ReferenceEqualityComparer.Instance);
        foreach (var item in _scan.Items)
        {
            if (item.Position.Paragraph is { } paragraph)
            {
                if (!_byParagraph.TryGetValue(paragraph, out var list))
                {
                    _byParagraph[paragraph] = list = [];
                }

                list.Add(item);
            }

            if (item.Owner is TableCell cell)
            {
                if (!_byCell.TryGetValue(cell, out var list))
                {
                    _byCell[cell] = list = [];
                }

                list.Add(item);
            }

            if (item.Target == RevisionTarget.Content && item.Kind == RevisionKind.Delete && item.Handle is not null)
            {
                _deletedContent[item.Handle] = item;
            }
        }
    }

    // Whether the change can be resolved in the place it stands in, and for a row what is done to it.
    private bool Applicable(RevisionItem item, TableRevisions.Info info, UnitKind kind, out RowAction action)
    {
        action = RowAction.Keep;
        var accept = _action == RevisionAction.Accept;
        switch (item.Target)
        {
            case RevisionTarget.Row:
                var row = info.Row!;
                var deletion = item.Kind == RevisionKind.Delete;
                action = accept == deletion ? RowAction.Remove : deletion ? RowAction.Restore : RowAction.Keep;
                if (action != RowAction.Remove)
                {
                    if (action == RowAction.Restore)
                    {
                        EnsureIndexes();
                        foreach (var paragraph in row.Items.OfType<TableCell>().SelectMany(c => c.Blocks.OfType<Paragraph>()))
                        {
                            foreach (var wrapper in TableRevisions.DeletionsIn(paragraph))
                            {
                                if (_deletedContent!.TryGetValue(wrapper, out var content))
                                {
                                    _extra.Add(content);
                                }
                            }
                        }
                    }

                    return true;
                }

                // A row goes with everything in it: refused when it holds a revision Write does not resolve (which would be dropped with the row) or a vertically merged cell.
                var inside = new HashSet<Paragraph>(TableRevisions.ParagraphsUnder(row.Items.OfType<TableCell>().SelectMany(c => c.Blocks)), ReferenceEqualityComparer.Instance);
                EnsureIndexes();
                var covered = new List<RevisionItem>();
                foreach (var paragraph in inside)
                {
                    if (_byParagraph!.TryGetValue(paragraph, out var found))
                    {
                        covered.AddRange(found.Where(i => !ReferenceEquals(i, item)));
                    }
                }

                foreach (var cell in row.Items.OfType<TableCell>())
                {
                    if (_byCell!.TryGetValue(cell, out var found))
                    {
                        covered.AddRange(found.Where(i => !ReferenceEquals(i, item)));
                    }
                }

                if (TableRevisions.HasMergedCell(row) || covered.Any(i => i.Support != RevisionSupport.Supported))
                {
                    return false;
                }

                _extra.UnionWith(covered);
                return true;
            case RevisionTarget.TableGrid:
                return TableRevisions.CanResolveGrid(info.Table, (XElement)item.Handle, accept);
            case RevisionTarget.TableRowExceptions:
                // A reject also needs the row's own properties to lose nothing (see RejectLosesNothing); judged here because it depends on the action and on the row's state, which the scan does not look at.
                return item.Owner is UnknownRowItem exceptions && info.Row is not null && info.Row.Items.Any(i => ReferenceEquals(i, item.Owner)) && item.Handle is XElement { Parent: not null } change
                    && (accept || TableRevisions.RejectLosesNothing(info.Row, exceptions, change));
            default:
                return PropertyRevisions.CanResolve(item);
        }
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
        // What changes inside a table that has work of its own is part of that table's place (the table is one block of its list, and its history snapshot holds all of it).
        var folded = new Dictionary<Table, List<Touch>>(ReferenceEqualityComparer.Instance);
        var top = new List<Touch>();
        foreach (var touch in touches.Values.Concat(_blockTouches))
        {
            if (touch.Work is null && _map?.OuterOf(touch.Container) is { } outer && _workByTable.ContainsKey(outer))
            {
                if (!folded.TryGetValue(outer, out var list))
                {
                    folded[outer] = list = [];
                }

                list.Add(touch);
            }
            else
            {
                top.Add(touch);
            }
        }

        foreach (var (outer, list) in folded)
        {
            _workByTable[outer].Inner = Chained(list, touches);
        }

        return Chained(top, touches);
    }

    private List<Segment> Chained(List<Touch> all, Dictionary<Paragraph, Touch> touches)
    {
        var ordered = all.OrderBy(t => _ranks.GetValueOrDefault(t.Story, int.MaxValue)).ThenBy(t => t.Key).ThenBy(t => t.Index).ToList();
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
