using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// Accepting and rejecting tracked changes (milestone 4.6a): insertions, deletions, moves and paragraph marks, in the body, table cells, content controls, notes, headers and footers. Word's behaviour is the rule
/// (<c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"); what Write does differently is recorded there and in <see cref="ResolveRevisions"/>.
/// </summary>
public sealed partial class TextEditor
{
    /// <summary>What the last call of <see cref="ResolveRevisions"/> did, also when it changed nothing; <c>(0, 0)</c> before the first call.</summary>
    public RevisionOutcome LastRevisionOutcome { get; private set; } = new(0, 0);

    /// <summary>
    /// Accepts or rejects the selected revisions as <b>one</b> history step. The selection is read from a fresh scan (<see cref="RevisionScanner"/>) at the moment of the call: <see cref="RevisionSelector.All"/> is every revision
    /// that can be resolved (text revisions here; the other kinds are counted as left), <see cref="RevisionSelector.ByAuthor"/> the same limited to an author, <see cref="RevisionSelector.One"/> one revision (a move is resolved whole,
    /// whichever half is named). A stale <see cref="RevisionSelector.One"/> item throws <see cref="StalePositionException"/> before anything changes. <see cref="LastRevisionOutcome"/> says how many were resolved and how many left.
    /// Returns null, with nothing changed, when nothing was resolved.
    /// <list type="bullet">
    /// <item>An insertion is accepted by taking its wrapper off and rejected by removing it; a deletion is accepted by removing it and rejected by taking the wrapper off and making its deleted text (and the instruction of a deleted field) text again.</item>
    /// <item>A move is resolved with its other half and its range markers, as a pair by the name of the range.</item>
    /// <item>A paragraph mark that takes effect (an accepted deletion or move-away, a rejected insertion or move-to) joins the paragraph to the one behind it, which keeps its properties (Word's rule); any other resolution of a mark only takes the marker off. The mark of the last block of the body can never take effect: it is left by "all" and by author, and resolving that one revision takes the marker off.</item>
    /// <item>The notes whose reference goes with removed text go with it (<see cref="ObjectChange.NotesRemoved"/>); comment ranges and references and bookmarks of removed text stay at the place of the removed text (Word removes them: a deliberate deviation, nothing is lost); a link left with no text is removed (Word leaves it empty).</item>
    /// <item>Left alone, counted: a revision in a field over several paragraphs or in locked content, a mark with no paragraph behind it in its own list of blocks (before a table, a content control or an unknown block), a paragraph whose properties hold another revision or end a section when its mark would take effect, a deletion that holds part of a field, a move whose other half cannot be resolved.</item>
    /// </list>
    /// The caret goes to the start of the first resolved revision. <paramref name="prefixDocument"/> is true when only the first blocks of a file are open: nothing is changed then.
    /// </summary>
    public EditResult? ResolveRevisions(RevisionAction action, RevisionSelector selector, bool prefixDocument = false)
    {
        ArgumentNullException.ThrowIfNull(selector);
        LastRevisionOutcome = new RevisionOutcome(0, 0);
        LastFieldRefusal = null;
        var revision = History.BeginOperation();
        var scan = RevisionScanner.Scan(_document);
        var scoped = ScopeOf(scan, selector);
        if (prefixDocument || scoped.Count == 0)
        {
            LastRevisionOutcome = new RevisionOutcome(0, scoped.Count);
            return null;
        }

        var plan = RevisionPlan.Build(_document, _tocs, action, scan, scoped, selector is RevisionSelector.One);
        var starts = plan.Segments.Count == 0 ? null : History.PathsBefore(plan.Segments.Select(s => (s.Story, s.Container)));
        if (starts is null && (plan.Segments.Count > 0 || plan.SectionChanges.Count == 0))
        {
            LastRevisionOutcome = new RevisionOutcome(0, scoped.Count);
            return null;
        }

        var segments = plan.Segments;
        var made = new BlockChange?[segments.Count];
        var delta = new Dictionary<IList<Block>, int>(ReferenceEqualityComparer.Instance);
        var references = new List<RunContent>();

        // The stories that are not notes first: removing their text may take notes with it, and a note that goes is not edited.
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].Story.Kind != StoryKind.Note)
            {
                made[i] = ApplySegment(segments[i], delta, references, plan.Accepts);
            }
        }

        var gone = NotesLeaving(references);
        var ignored = new List<RunContent>();
        for (var i = 0; i < segments.Count; i++)
        {
            if (segments[i].Story.Kind == StoryKind.Note && !gone.Contains(segments[i].Story))
            {
                made[i] = ApplySegment(segments[i], delta, ignored, plan.Accepts);
            }
        }

        var vanished = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < segments.Count; i++)
        {
            if (made[i] is null && segments[i].Story.Kind == StoryKind.Note && gone.Contains(segments[i].Story))
            {
                vanished.UnionWith(segments[i].Parts.Where(p => p.Paragraph is not null).Select(p => p.Paragraph!));
            }
        }

        var objects = RemoveNotesOf(references);
        var changes = new List<BlockChange>(segments.Count);
        var where = new List<RevisionPlan.Segment>(segments.Count);
        for (var i = 0; i < segments.Count; i++)
        {
            if (made[i] is { } change)
            {
                changes.Add(change);
                where.Add(segments[i]);
            }
        }

        // A revision in a note that went with its reference is neither changed nor left: it is gone with the note.
        var resolved = new HashSet<RevisionItem>(plan.Resolved.Where(i => !vanished.Contains(i.Position.Paragraph)), ReferenceEqualityComparer.Instance);
        LastRevisionOutcome = new RevisionOutcome(resolved.Count, scoped.Count(i => !resolved.Contains(i) && !vanished.Contains(i.Position.Paragraph)));
        var sections = ResolveSections(plan);
        if (changes.Count == 0 && sections is null)
        {
            return null;
        }

        if (changes.Count == 0)
        {
            // Only section properties changed: no block is replaced, the sections are swapped in place and the caret stays in the first paragraph.
            var first = FirstParagraph(_document.Body.Blocks) ?? throw new InvalidOperationException("The document holds no paragraph.");
            var found = FindIn(_document.Body.Blocks, first) ?? throw new InvalidOperationException("The paragraph is not in the body.");
            _document.Edits.Raise();
            var only = new EditResult(new TextPosition(StoryRef.Body, first, 0), [], KeepSelection: true, Sections: sections, Objects: objects);
            only.Attribute(_document);
            History.Record(only, new EditHistory.Point(found.Index, 0), revision, null);
            return only;
        }

        var caretPlace = changes.FindIndex(c => c.Removed > 0 && c.Added > 0);
        if (caretPlace < 0)
        {
            caretPlace = 0;
        }

        var caret = CaretOfRevisions(plan, changes[caretPlace], where[caretPlace]);
        _document.Edits.Raise();
        var result = new EditResult(caret, changes, Objects: objects, Sections: sections, Batch: true);
        result.Attribute(_document);
        History.RecordBatch(result, new EditHistory.Point(changes[caretPlace].First, caret.Offset), revision, starts);
        return result;
    }

    // The changes of section properties, resolved in place on the sections of the document: one swap for each section (the object stays, undo and redo copy content into it). Null when there is none.
    private static SectionChange? ResolveSections(RevisionPlan plan)
    {
        if (plan.SectionChanges.Count == 0)
        {
            return null;
        }

        var before = new Dictionary<SectionProperties, SectionProperties>(ReferenceEqualityComparer.Instance);
        foreach (var item in plan.SectionChanges)
        {
            var live = (SectionProperties)item.Owner!;
            before.TryAdd(live, live.Clone());
            PropertyRevisions.ResolveSectionProperties(live, (XElement)item.Handle, plan.Accepts);
        }

        return new SectionChange([.. before.Select(pair => new SectionSwap(pair.Key, pair.Value, pair.Key.Clone()))], null, null);
    }

    // The items of the scan the selector names. A single revision is looked up by identity in the fresh scan: the state it was read from must be the state of the document now.
    private List<RevisionItem> ScopeOf(RevisionScan scan, RevisionSelector selector)
    {
        switch (selector)
        {
            case RevisionSelector.One one:
                if (one.Item.Stamp != _document.Edits.Stamp)
                {
                    throw new StalePositionException("The revision is of an earlier state of the document.");
                }

                var fresh = scan.Items.FirstOrDefault(i => ReferenceEquals(i.Handle, one.Item.Handle)) ?? throw new StalePositionException("The revision is not in the document any more.");
                return [fresh];
            case RevisionSelector.All:
                return [.. scan.Items];
            case RevisionSelector.ByAuthor by:
                ArgumentNullException.ThrowIfNull(by.Author);
                return [.. scan.Items.Where(i => string.Equals(i.Author, by.Author, StringComparison.Ordinal))];
            default:
                throw new ArgumentException("The selector is not one of the known kinds.", nameof(selector));
        }
    }

    // The note stories whose reference is among the removed note references and is not left anywhere else in the document: the notes that go with the text.
    private HashSet<StoryRef> NotesLeaving(List<RunContent> references)
    {
        var leaving = new HashSet<StoryRef>();
        if (references.Count == 0)
        {
            return leaving;
        }

        var remaining = NoteOperations.DocumentReferenceKeys(_document);
        foreach (var reference in references)
        {
            var (type, id) = NoteOperations.Describe(reference);
            if (!remaining.Contains((type, id)))
            {
                leaving.Add(NoteOperations.StoryOf(type, id));
            }
        }

        return leaving;
    }

    // One place: the paragraphs are resolved in place, joined into the last of them when the segment has more than one, and the block change is made from the state before and after. The place
    // is named as the list stands after the segments before it in the same list (a join removed blocks), which is also where it stands after all of them.
    private static BlockChange ApplySegment(RevisionPlan.Segment segment, Dictionary<IList<Block>, int> delta, List<RunContent> references, bool accept)
    {
        var container = segment.Container;
        var index = segment.Index - delta.GetValueOrDefault(container);
        var parts = segment.Parts;
        if (parts[0].Work is { } work)
        {
            return ApplyTable(work, segment, index, delta, references, accept);
        }

        var old = new Block[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            old[i] = (parts[i].Paragraph ?? parts[i].Block)!.Clone();
        }

        foreach (var part in parts)
        {
            if (part.Paragraph is not { } paragraph)
            {
                continue;
            }

            foreach (var property in part.PropertyItems)
            {
                if (property.Target == RevisionTarget.ParagraphProperties)
                {
                    PropertyRevisions.ResolveParagraphProperties(paragraph, (XElement)property.Handle, accept);
                }
                else
                {
                    PropertyRevisions.ResolveRunProperties(property, accept);
                }
            }

            RevisionOperations.Apply(paragraph, part.Decisions, references);
            foreach (var marker in part.MarkersToRemove)
            {
                ParagraphMerge.RemoveMarker(paragraph, marker);
            }

            if (part.RangeMarkers.Count > 0)
            {
                RevisionOperations.RemoveInlines(paragraph.Inlines, part.RangeMarkers);
            }
        }

        var added = 1;
        if (parts[0].Paragraph is null)
        {
            // A move range marker that stood between blocks.
            container.RemoveAt(index);
            added = 0;
        }
        else if (parts.Count > 1)
        {
            ParagraphMerge.Join([.. parts.Take(parts.Count - 1).Select(p => p.Paragraph!)], parts[^1].Paragraph!);
            for (var i = 0; i < parts.Count - 1; i++)
            {
                container.RemoveAt(index);
            }
        }

        delta[container] = delta.GetValueOrDefault(container) + parts.Count - added;
        return new BlockChange(segment.Story, container, index, parts.Count, added, old);
    }

    // A table with revisions to resolve: its paragraph changes, then the changes of its properties, grid, rows and cells, then the rows that go, all in place on the live table after one clone of it was taken for the history;
    // a table left with no row goes too (and a paragraph takes its place where it would leave a table last in a list or two tables together, as removing a table of contents does).
    private static BlockChange ApplyTable(RevisionPlan.TableWork work, RevisionPlan.Segment segment, int index, Dictionary<IList<Block>, int> delta, List<RunContent> references, bool accept)
    {
        var container = segment.Container;
        var table = work.Outer;
        Block[] old = [table.Clone()];
        foreach (var inner in work.Inner)
        {
            ApplySegment(inner, delta, references, accept);
        }

        foreach (var (item, info) in work.Properties)
        {
            var change = (XElement)item.Handle;
            switch (item.Target)
            {
                case RevisionTarget.TableProperties:
                    PropertyRevisions.ResolveTableProperties(info.Table, change, accept);
                    break;
                case RevisionTarget.TableGrid:
                    TableRevisions.ResolveGrid(info.Table, change, accept);
                    break;
                case RevisionTarget.TableRowExceptions:
                    TableRevisions.ResolveRowExceptions(info, (UnknownRowItem)item.Owner!, change, accept);
                    break;
                case RevisionTarget.RowProperties:
                    PropertyRevisions.ResolveRowProperties((TableRow)item.Owner!, change, accept);
                    break;
                case RevisionTarget.CellProperties:
                    PropertyRevisions.ResolveCellProperties((TableCell)item.Owner!, change, accept);
                    break;
                default:
                    throw new InvalidOperationException("The revision is not a table property change.");
            }
        }

        var affected = new List<(TableRevisions.Info Info, TableRow Row)>();
        foreach (var (item, info, action) in work.Rows)
        {
            var row = (TableRow)item.Owner!;
            var marker = (XElement)item.Handle;
            if (action == RevisionPlan.RowAction.Remove)
            {
                references.AddRange(NoteOperations.References(row.Items.OfType<TableCell>().SelectMany(cell => cell.Blocks)));
                affected.Add((info, row));
                continue;
            }

            if (ReferenceEquals(row.Properties.Get(marker.Name), marker))
            {
                row.Properties.Remove(marker.Name);
                if (row.Properties.Children.Count == 0 && row.Properties.UnknownAttributes.Count == 0)
                {
                    row.Properties.WasPresent = false;
                }
            }

            TableRevisions.RemoveCellMarks(row, marker.Name);
            if (action == RevisionPlan.RowAction.Restore)
            {
                foreach (var paragraph in row.Items.OfType<TableCell>().SelectMany(cell => cell.Blocks.OfType<Paragraph>()))
                {
                    var decisions = new Dictionary<TrackedChange, ContentDecision>(ReferenceEqualityComparer.Instance);
                    foreach (var wrapper in TableRevisions.DeletionsIn(paragraph))
                    {
                        decisions[wrapper] = new ContentDecision(Remove: false, Restore: true);
                    }

                    RevisionOperations.Apply(paragraph, decisions, references);
                }
            }
        }

        foreach (var (info, row) in affected)
        {
            var at = IndexOfRow(info.Table.Rows, row);
            if (at < 0)
            {
                continue;
            }

            info.Table.Rows.RemoveAt(at);
            if (at < info.Table.PropertiesPosition)
            {
                info.Table.PropertiesPosition--;
            }

            if (at < info.Table.GridPosition)
            {
                info.Table.GridPosition--;
            }
        }

        // A table left without a row goes, the deepest first (a nested one leaves its cell, which keeps a paragraph).
        var outerGone = false;
        foreach (var info in affected.Select(a => a.Info).DistinctBy(i => i.Table, ReferenceEqualityComparer.Instance).OrderByDescending(i => i.Depth))
        {
            if (info.Table.Rows.OfType<TableRow>().Any())
            {
                continue;
            }

            if (ReferenceEquals(info.Table, table))
            {
                outerGone = true;
            }
            else
            {
                RemoveBlock(info.List, info.Table);
            }
        }

        var added = 1;
        if (outerGone)
        {
            added = RemoveBlock(container, table) ? 1 : 0;
        }

        delta[container] = delta.GetValueOrDefault(container) + 1 - added;
        return new BlockChange(segment.Story, container, index, 1, added, old);
    }

    private static int IndexOfRow(IList<RowItem> rows, TableRow row)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (ReferenceEquals(rows[i], row))
            {
                return i;
            }
        }

        return -1;
    }

    // Takes a block out of a list; true when an empty paragraph took its place (a list with no paragraph left, a table last in it or two tables side by side).
    private static bool RemoveBlock(IList<Block> list, Block block)
    {
        var at = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], block))
            {
                at = i;
                break;
            }
        }

        if (at < 0)
        {
            return false;
        }

        list.RemoveAt(at);
        if (!list.OfType<Paragraph>().Any() || LeavesATableOpen(list, at))
        {
            list.Insert(Math.Min(at, list.Count), new Paragraph());
            return true;
        }

        return false;
    }

    // The start of the first resolved revision of the place that holds the caret: in the paragraph that stands there now (the later one of a join, whose text starts with that of the earlier ones).
    private TextPosition CaretOfRevisions(RevisionPlan plan, BlockChange change, RevisionPlan.Segment segment)
    {
        if (change.Added == 0 || change.Container[change.First] is not Paragraph survivor)
        {
            // A table (its first paragraph) or a place that only lost blocks: the first paragraph there is.
            var stand = change.Added > 0 ? FirstParagraph([change.Container[change.First]]) : null;
            stand ??= FirstParagraph(change.Container) ?? FirstParagraph(StoryResolver.TryBlocks(_document, change.Story) ?? []) ?? FirstParagraph(_document.Body.Blocks)
                ?? throw new InvalidOperationException("The document holds no paragraph.");
            return new TextPosition(change.Story, stand, 0);
        }

        var first = plan.Resolved.FirstOrDefault(item => segment.Parts.Any(part => ReferenceEquals(part.Paragraph, item.Position.Paragraph)));
        var map = Map(change.Story, survivor);
        var offset = EditRules.Snap(map, Math.Clamp(first?.Position.Offset ?? 0, 0, map.Projection.Text.Length));
        return new TextPosition(change.Story, survivor, offset);
    }
}
