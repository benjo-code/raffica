using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Raffica.Write.Model;

/// <summary>
/// Lists every revision of a document in document order: the body, table cells, content controls, footnotes, endnotes, headers, footers and (as unsupported) comments. It reads what
/// <see cref="TrackedChanges"/> reads plus the paragraph marks of rows, <c>w:*PrChange</c> elements, row marks and move pairs. A view: nothing is changed, and what it does not understand is listed
/// with a <see cref="RevisionSupport"/> reason, never dropped and never thrown on. Every walk uses an explicit stack with a depth limit of <see cref="MaxDepth"/>; content nested deeper is not listed.
/// </summary>
public static class RevisionScanner
{
    /// <summary>How deep blocks (and, separately, inlines) are followed.</summary>
    public const int MaxDepth = 64;

    private const int ExcerptLength = 60;

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static RevisionScan Scan(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var walker = new Walker(document.Edits.Stamp);
        walker.Story(document.Body, StoryRef.Body, false);
        if (document.Body.FinalSection is { } final)
        {
            walker.FinalSection(final);
        }

        if (document.Footnotes is { } footnotes)
        {
            foreach (var note in footnotes.Notes)
            {
                walker.Story(note.Content, new StoryRef(StoryKind.Note, Id(note.Id)), false);
            }
        }

        if (document.Endnotes is { } endnotes)
        {
            foreach (var note in endnotes.Notes)
            {
                walker.Story(note.Content, new StoryRef(StoryKind.Note, "endnote:" + Id(note.Id)), false);
            }
        }

        foreach (var key in document.HeadersFooters.Keys.Order(StringComparer.Ordinal))
        {
            walker.Story(document.HeadersFooters[key].Content, new StoryRef(StoryKind.HeaderFooter, key), false);
        }

        if (document.Comments is { } comments)
        {
            foreach (var comment in comments.Comments)
            {
                walker.Story(comment.Content, new StoryRef(StoryKind.Comment, Id(comment.Id)), true);
            }
        }

        return walker.Finish();
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static TrackedChangeKind? MarkKind(XName name) =>
        name == W + "ins" ? TrackedChangeKind.Insert
        : name == W + "del" ? TrackedChangeKind.Delete
        : name == W + "moveFrom" ? TrackedChangeKind.MoveFrom
        : name == W + "moveTo" ? TrackedChangeKind.MoveTo
        : null;

    private static RevisionKind KindOf(TrackedChangeKind kind) => kind switch
    {
        TrackedChangeKind.Insert => RevisionKind.Insert,
        TrackedChangeKind.Delete => RevisionKind.Delete,
        TrackedChangeKind.MoveFrom => RevisionKind.MoveFrom,
        _ => RevisionKind.MoveTo,
    };

    private static int IdOf(XElement element) =>
        int.TryParse((string?)element.Attribute(W + "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static string? AuthorOf(XElement element) => (string?)element.Attribute(W + "author");

    private static DateTimeOffset? DateOf(XElement element) => RevisionInfo.Parse((string?)element.Attribute(W + "date"));

    private enum OffsetMode
    {
        Start,
        End,
        Run,
    }

    private sealed class Draft(
        RevisionKind kind,
        TrackedChangeKind? change,
        RevisionTarget target,
        int id,
        string? author,
        DateTimeOffset? date,
        object handle,
        object? owner,
        string? excerpt,
        OffsetMode mode,
        int runIndex = 0,
        RevisionSupport support = RevisionSupport.Supported,
        string? moveName = null)
    {
        public RevisionKind Kind { get; } = kind;

        public TrackedChangeKind? Change { get; } = change;

        public RevisionTarget Target { get; } = target;

        public int Id { get; } = id;

        public string? Author { get; } = author;

        public DateTimeOffset? Date { get; } = date;

        public object Handle { get; } = handle;

        public object? Owner { get; } = owner;

        public string? Excerpt { get; } = excerpt;

        public OffsetMode Mode { get; } = mode;

        public int RunIndex { get; } = runIndex;

        public RevisionSupport Support { get; } = support;

        public string? MoveName { get; } = moveName;
    }

    private enum MarkPlace
    {
        Anywhere,
        BeforeTable,
        BodyEnd,
    }

    private readonly record struct Work(object Node, int Depth, TrackedChangeKind? RowMark, MarkPlace Place = MarkPlace.Anywhere);

    private sealed class Walker(EditStamp stamp)
    {
        private readonly List<RevisionItem> _items = [];
        private readonly Dictionary<string, (bool From, bool To)> _moves = new(StringComparer.Ordinal);
        private readonly List<(RevisionItem Item, string? Name)> _moveItems = [];
        private readonly Stack<Work> _work = new();
        private StoryRef _story;
        private bool _comment;

        public void Story(Story story, StoryRef reference, bool comment)
        {
            _story = reference;
            _comment = comment;
            _work.Clear();
            Push(story.Blocks, 0, null, bodyTop: story.Root.Name.LocalName == "document" && reference.Kind == StoryKind.Body);
            _from = null;
            _to = null;
            Drain();
        }

        public void FinalSection(SectionProperties section)
        {
            _story = StoryRef.Body;
            _comment = false;
            foreach (var child in section.Children)
            {
                if (child.Name == W + "sectPrChange")
                {
                    var anchor = FirstParagraphOfBody();
                    Add(new RevisionItem(RevisionKind.PropertyChange, null, RevisionTarget.SectionProperties, IdOf(child), AuthorOf(child), DateOf(child), _story, new TextPosition(_story, anchor, 0), string.Empty, RevisionSupport.Supported, stamp, child, section));
                }
            }
        }

        // The move range that is open now, per direction: wrappers inside it, in this paragraph or the next, take its name; it ends at its end marker.
        private (string? Name, int Id)? _from;
        private (string? Name, int Id)? _to;

        private void MoveRange(XElement element)
        {
            var name = element.Name;
            if (name == W + "moveFromRangeStart")
            {
                _from = ((string?)element.Attribute(W + "name"), IdOf(element));
            }
            else if (name == W + "moveToRangeStart")
            {
                _to = ((string?)element.Attribute(W + "name"), IdOf(element));
            }
            else if (name == W + "moveFromRangeEnd" && _from?.Id == IdOf(element))
            {
                _from = null;
            }
            else if (name == W + "moveToRangeEnd" && _to?.Id == IdOf(element))
            {
                _to = null;
            }
        }

        private static RevisionSupport MarkSupport(TrackedChangeKind kind, MarkPlace place) => place switch
        {
            MarkPlace.BodyEnd => RevisionSupport.UnsupportedMarkAtBodyEnd,
            MarkPlace.BeforeTable when kind is TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom => RevisionSupport.UnsupportedMarkBeforeTable,
            _ => RevisionSupport.Supported,
        };

        private Paragraph FirstParagraphOfBody() => _firstBodyParagraph ?? new Paragraph();

        private Paragraph? _firstBodyParagraph;

        public RevisionScan Finish()
        {
            foreach (var (item, name) in _moveItems)
            {
                var paired = name is not null && _moves.TryGetValue(name, out var halves) && halves.From && halves.To;
                if (!paired)
                {
                    item.Support = RevisionSupport.UnpairedMove;
                }
            }

            var authors = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in _items)
            {
                if (item.Author.Length > 0 && seen.Add(item.Author))
                {
                    authors.Add(item.Author);
                }
            }

            return new RevisionScan(_items, authors);
        }

        private void Add(RevisionItem item) => _items.Add(_comment ? Commented(item) : item);

        private static RevisionItem Commented(RevisionItem item)
        {
            item.Support = RevisionSupport.UnsupportedInComment;
            return item;
        }

        private void Push(IList<Block> blocks, int depth, TrackedChangeKind? rowMark, bool bodyTop = false)
        {
            for (var i = blocks.Count - 1; i >= 0; i--)
            {
                var place = bodyTop && i == blocks.Count - 1 ? MarkPlace.BodyEnd
                    : i + 1 < blocks.Count && blocks[i + 1] is Table ? MarkPlace.BeforeTable
                    : MarkPlace.Anywhere;
                _work.Push(new Work(blocks[i], depth, rowMark, place));
            }
        }

        private void Drain()
        {
            while (_work.Count > 0)
            {
                var (node, depth, rowMark, place) = _work.Pop();
                if (depth > MaxDepth)
                {
                    continue;
                }

                switch (node)
                {
                    case Paragraph paragraph:
                        Paragraph(paragraph, rowMark, place);
                        break;
                    case Table table:
                        Table(table, depth);
                        break;
                    case TableRow row:
                        Row(row, depth);
                        break;
                    case TableCell cell:
                        Cell(cell, depth, rowMark);
                        break;
                    case UnknownRowItem unknown:
                        Unknown(unknown);
                        break;
                    case ContentControlBlock control:
                        Push(control.Content, depth + 1, null);
                        break;
                    case UnknownBlock { Content.Element: var unknownElement }:
                        MoveRange(unknownElement);
                        break;
                    default:
                        break;
                }
            }
        }

        private static Paragraph AnchorIn(object node)
        {
            var found = FirstParagraphIn(node);
            return found ?? new Paragraph();
        }

        private static Paragraph? FirstParagraphIn(object start)
        {
            var stack = new Stack<(object Node, int Depth)>();
            stack.Push((start, 0));
            while (stack.Count > 0)
            {
                var (node, depth) = stack.Pop();
                if (depth > MaxDepth)
                {
                    continue;
                }

                switch (node)
                {
                    case Paragraph paragraph:
                        return paragraph;
                    case Table table:
                        for (var i = table.Rows.Count - 1; i >= 0; i--)
                        {
                            stack.Push((table.Rows[i], depth + 1));
                        }

                        break;
                    case TableRow row:
                        for (var i = row.Items.Count - 1; i >= 0; i--)
                        {
                            stack.Push((row.Items[i], depth + 1));
                        }

                        break;
                    case TableCell cell:
                        for (var i = cell.Blocks.Count - 1; i >= 0; i--)
                        {
                            stack.Push((cell.Blocks[i], depth + 1));
                        }

                        break;
                    case ContentControlBlock control:
                        for (var i = control.Content.Count - 1; i >= 0; i--)
                        {
                            stack.Push((control.Content[i], depth + 1));
                        }

                        break;
                    default:
                        break;
                }
            }

            return null;
        }

        private void Property(XElement element, RevisionTarget target, object owner, Paragraph anchor, RevisionSupport support = RevisionSupport.Supported, RevisionKind kind = RevisionKind.PropertyChange) =>
            Add(new RevisionItem(kind, null, target, IdOf(element), AuthorOf(element), DateOf(element), _story, new TextPosition(_story, anchor, 0), string.Empty, support, stamp, element, owner));

        private void Table(Table table, int depth)
        {
            Paragraph? anchor = null;
            foreach (var child in table.Properties.Children)
            {
                if (child.Name == W + "tblPrChange")
                {
                    anchor ??= AnchorIn(table);
                    Property(child, RevisionTarget.TableProperties, table, anchor);
                }
            }

            if (table.KeptGrid is { } grid)
            {
                foreach (var change in grid.Element.Elements(W + "tblGridChange"))
                {
                    anchor ??= AnchorIn(table);
                    Property(change, RevisionTarget.TableGrid, table, anchor);
                }
            }

            for (var i = table.Rows.Count - 1; i >= 0; i--)
            {
                _work.Push(new Work(table.Rows[i], depth + 1, null));
            }
        }

        private void Row(TableRow row, int depth)
        {
            TrackedChangeKind? mark = null;
            Paragraph? anchor = null;
            foreach (var child in row.Properties.Children)
            {
                if (child.Name == W + "trPrChange")
                {
                    anchor ??= AnchorIn(row);
                    Property(child, RevisionTarget.RowProperties, row, anchor);
                }
                else if (MarkKind(child.Name) is { } kind && kind is TrackedChangeKind.Insert or TrackedChangeKind.Delete)
                {
                    anchor ??= AnchorIn(row);
                    mark ??= kind;
                    Add(new RevisionItem(KindOf(kind), null, RevisionTarget.Row, IdOf(child), AuthorOf(child), DateOf(child), _story, new TextPosition(_story, anchor, 0), Excerpt(anchor), RevisionSupport.Supported, stamp, child, row));
                }
            }

            for (var i = row.Items.Count - 1; i >= 0; i--)
            {
                _work.Push(new Work(row.Items[i], depth + 1, mark));
            }
        }

        private void Cell(TableCell cell, int depth, TrackedChangeKind? rowMark)
        {
            Paragraph? anchor = null;
            foreach (var child in cell.Properties.Children)
            {
                var name = child.Name;
                if (name == W + "tcPrChange")
                {
                    anchor ??= AnchorIn(cell);
                    Property(child, RevisionTarget.CellProperties, cell, anchor);
                }
                else if (name == W + "cellIns" || name == W + "cellDel" || name == W + "cellMerge")
                {
                    anchor ??= AnchorIn(cell);
                    var kind = name == W + "cellIns" ? RevisionKind.Insert : name == W + "cellDel" ? RevisionKind.Delete : RevisionKind.PropertyChange;
                    Property(child, RevisionTarget.CellChange, cell, anchor, RevisionSupport.UnsupportedCellChange, kind);
                }
            }

            Push(cell.Blocks, depth + 1, rowMark);
        }

        private void Unknown(UnknownRowItem unknown)
        {
            var element = unknown.Content.Element;
            if (element.Name == W + "tblPrEx")
            {
                foreach (var change in element.Elements(W + "tblPrExChange"))
                {
                    Property(change, RevisionTarget.TableRowExceptions, unknown, AnchorIn(unknown));
                }

                return;
            }

            XElement? holder = null;
            foreach (var candidate in element.DescendantsAndSelf())
            {
                if (candidate.Name == W + "ins" || candidate.Name == W + "del")
                {
                    holder = candidate;
                    break;
                }
            }

            if (holder is not null)
            {
                var kind = holder.Name == W + "ins" ? RevisionKind.Insert : RevisionKind.Delete;
                Add(new RevisionItem(kind, null, RevisionTarget.RowItem, IdOf(holder), AuthorOf(holder), DateOf(holder), _story, new TextPosition(_story, new Paragraph(), 0), string.Empty, RevisionSupport.UnsupportedRowOrCell, stamp, unknown, null));
            }
        }

        private void Paragraph(Paragraph paragraph, TrackedChangeKind? rowMark, MarkPlace place)
        {
            _firstBodyParagraph ??= _story.Kind == StoryKind.Body ? paragraph : null;
            var drafts = new List<Draft>();
            string? paragraphExcerpt = null;
            string ParagraphExcerpt() => paragraphExcerpt ??= Excerpt(paragraph);

            // The start of the paragraph: its property changes.
            foreach (var child in paragraph.Properties.Children)
            {
                if (child.Name == W + "pPrChange")
                {
                    drafts.Add(new Draft(RevisionKind.PropertyChange, null, RevisionTarget.ParagraphProperties, IdOf(child), AuthorOf(child), DateOf(child), child, paragraph, null, OffsetMode.Start));
                }
                else if (child.Name == W + "rPrChange")
                {
                    drafts.Add(new Draft(RevisionKind.PropertyChange, null, RevisionTarget.RunProperties, IdOf(child), AuthorOf(child), DateOf(child), child, paragraph, null, OffsetMode.End));
                }
                else if (child.Name == W + "numPr")
                {
                    foreach (var mark in child.Elements())
                    {
                        if (mark.Name == W + "ins" || mark.Name == W + "numberingChange")
                        {
                            drafts.Add(new Draft(RevisionKind.PropertyChange, null, RevisionTarget.Numbering, IdOf(mark), AuthorOf(mark), DateOf(mark), mark, paragraph, null, OffsetMode.Start, support: RevisionSupport.UnsupportedNumbering));
                        }
                    }
                }
            }

            if (paragraph.SectionBreak is { } section)
            {
                foreach (var child in section.Children)
                {
                    if (child.Name == W + "sectPrChange")
                    {
                        drafts.Add(new Draft(RevisionKind.PropertyChange, null, RevisionTarget.SectionProperties, IdOf(child), AuthorOf(child), DateOf(child), child, section, null, OffsetMode.Start));
                    }
                }
            }

            var runs = new List<Run>();
            WalkInlines(paragraph, drafts, runs);

            // The paragraph mark is the last thing of the paragraph.
            foreach (var child in paragraph.Properties.Children)
            {
                if (child.Name != W + "rPr")
                {
                    continue;
                }

                foreach (var mark in child.Elements())
                {
                    if (MarkKind(mark.Name) is { } kind)
                    {
                        if (rowMark is not null && rowMark == kind)
                        {
                            continue;
                        }

                        drafts.Add(new Draft(RevisionKind.ParagraphMark, kind, RevisionTarget.ParagraphMark, IdOf(mark), AuthorOf(mark), DateOf(mark), mark, paragraph, null, OffsetMode.End, support: MarkSupport(kind, place)));
                    }
                    else if (mark.Name == W + "rPrChange")
                    {
                        drafts.Add(new Draft(RevisionKind.PropertyChange, null, RevisionTarget.RunProperties, IdOf(mark), AuthorOf(mark), DateOf(mark), mark, paragraph, null, OffsetMode.End));
                    }
                }
            }

            if (drafts.Count == 0)
            {
                return;
            }

            Resolve(paragraph, drafts, runs, ParagraphExcerpt);
        }

        private void Resolve(Paragraph paragraph, List<Draft> drafts, List<Run> runs, Func<string> paragraphExcerpt)
        {
            // Offsets are those of the accepted text: the start of the next accepted run that has text, else the end.
            var projection = ParagraphProjection.Build(paragraph, ProjectionHost.Plain);
            var starts = new Dictionary<Run, int>(ReferenceEqualityComparer.Instance as IEqualityComparer<Run>);
            foreach (var piece in projection.Pieces)
            {
                if (piece.Run is { } run)
                {
                    starts.TryAdd(run, piece.Start);
                }
            }

            var next = new int[runs.Count + 1];
            next[runs.Count] = projection.Text.Length;
            for (var i = runs.Count - 1; i >= 0; i--)
            {
                next[i] = starts.TryGetValue(runs[i], out var start) ? start : next[i + 1];
            }

            foreach (var draft in drafts)
            {
                var offset = draft.Mode switch
                {
                    OffsetMode.Start => 0,
                    OffsetMode.End => projection.Text.Length,
                    _ => next[Math.Min(draft.RunIndex, runs.Count)],
                };
                var item = new RevisionItem(
                    draft.Kind,
                    draft.Change,
                    draft.Target,
                    draft.Id,
                    draft.Author,
                    draft.Date,
                    _story,
                    new TextPosition(_story, paragraph, offset),
                    draft.Excerpt ?? paragraphExcerpt(),
                    draft.Support,
                    stamp,
                    draft.Handle,
                    draft.Owner,
                    draft.MoveName);
                Add(item);
                if (!_comment && draft.Target == RevisionTarget.Content && draft.Kind is RevisionKind.MoveFrom or RevisionKind.MoveTo)
                {
                    _moveItems.Add((item, draft.MoveName));
                    if (draft.MoveName is not null)
                    {
                        var halves = _moves.GetValueOrDefault(draft.MoveName);
                        _moves[draft.MoveName] = draft.Kind == RevisionKind.MoveFrom ? (true, halves.To) : (halves.From, true);
                    }
                }
            }
        }

        private void WalkInlines(Paragraph paragraph, List<Draft> drafts, List<Run> runs)
        {
            var stack = new Stack<(IList<Inline> List, int Index, bool Accepted, int Depth)>();
            stack.Push((paragraph.Inlines, 0, true, 0));
            while (stack.Count > 0)
            {
                var (list, index, accepted, depth) = stack.Pop();
                while (index < list.Count)
                {
                    var inline = list[index++];
                    IList<Inline>? children = null;
                    var childAccepted = accepted;
                    switch (inline)
                    {
                        case Run run:
                            foreach (var child in run.Properties.Children)
                            {
                                if (child.Name == W + "rPrChange")
                                {
                                    drafts.Add(new Draft(RevisionKind.PropertyChange, null, RevisionTarget.RunProperties, IdOf(child), AuthorOf(child), DateOf(child), child, run, TextOf(run), OffsetMode.Run, runs.Count));
                                }
                            }

                            if (accepted)
                            {
                                runs.Add(run);
                            }

                            break;
                        case TrackedChange change:
                            string? name = null;
                            if (change.Kind == TrackedChangeKind.MoveFrom)
                            {
                                name = _from?.Name;
                            }
                            else if (change.Kind == TrackedChangeKind.MoveTo)
                            {
                                name = _to?.Name;
                            }

                            drafts.Add(new Draft(KindOf(change.Kind), null, RevisionTarget.Content, change.Info.Id, change.Info.Author, change.Info.Date, change, paragraph, Excerpt(change.Inlines), OffsetMode.Run, runs.Count, moveName: name));
                            children = change.Inlines;
                            childAccepted = accepted && change.Kind is TrackedChangeKind.Insert or TrackedChangeKind.MoveTo;
                            break;
                        case Hyperlink link:
                            children = link.Inlines;
                            break;
                        case SimpleField field:
                            children = field.Inlines;
                            break;
                        case ContentControlInline control:
                            children = control.Inlines;
                            break;
                        case UnknownInline unknown:
                            MoveRange(unknown.Content.Element);
                            break;
                        default:
                            break;
                    }

                    if (children is not null && depth < MaxDepth)
                    {
                        stack.Push((list, index, accepted, depth));
                        stack.Push((children, 0, childAccepted, depth + 1));
                        break;
                    }
                }
            }
        }

        private static string TextOf(Run run) => Excerpt([run]);

        private static string Excerpt(Paragraph paragraph) => Excerpt(paragraph.Inlines);

        // The first characters of the text (inserted and deleted alike) of some inlines, found with an explicit stack.
        private static string Excerpt(IList<Inline> inlines)
        {
            var text = new StringBuilder();
            var stack = new Stack<(IList<Inline> List, int Index, int Depth)>();
            stack.Push((inlines, 0, 0));
            while (stack.Count > 0 && text.Length < ExcerptLength)
            {
                var (list, index, depth) = stack.Pop();
                while (index < list.Count && text.Length < ExcerptLength)
                {
                    var inline = list[index++];
                    IList<Inline>? children = inline switch
                    {
                        TrackedChange change => change.Inlines,
                        Hyperlink link => link.Inlines,
                        SimpleField field => field.Inlines,
                        ContentControlInline control => control.Inlines,
                        _ => null,
                    };
                    if (inline is Run run)
                    {
                        foreach (var content in run.Content)
                        {
                            switch (content)
                            {
                                case TextContent t:
                                    text.Append(t.Text, 0, Math.Min(t.Text.Length, ExcerptLength - text.Length));
                                    break;
                                case DeletedText d:
                                    text.Append(d.Text, 0, Math.Min(d.Text.Length, ExcerptLength - text.Length));
                                    break;
                                default:
                                    break;
                            }
                        }
                    }
                    else if (children is not null && depth < MaxDepth)
                    {
                        stack.Push((list, index, depth));
                        stack.Push((children, 0, depth + 1));
                        break;
                    }
                }
            }

            if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
            {
                text.Length--;
            }

            return text.ToString();
        }
    }
}
