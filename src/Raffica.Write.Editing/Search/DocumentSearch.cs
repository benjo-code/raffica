using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// The search of one document: walks its paragraphs in reading order and keeps the searchable text of each paragraph it has read until the content moves (<see cref="DocumentEdits.Moves"/>), so that the next
/// query over the same state reads no paragraph twice. Nothing is read before the first <see cref="SearchRun.Step"/>, and a step reads no more paragraphs than it was asked for.
/// </summary>
internal sealed class DocumentSearch(WordDocument document, IEffectiveFormat format, TocIndex fields)
{
    private static readonly XName s_deletedRow = XName.Get("del", "http://schemas.openxmlformats.org/wordprocessingml/2006/main");

    private readonly Dictionary<Paragraph, (StoryRef Story, SearchText Text)> _read = new(ReferenceEqualityComparer.Instance);
    private long _moves;

    /// <summary>True when the paragraph was read as a paragraph of the story and the content has not moved since: it is still there.</summary>
    public bool Knows(StoryRef story, Paragraph paragraph) => _moves == document.Edits.Moves && _read.TryGetValue(paragraph, out var entry) && entry.Story == story;

    /// <summary>Gives each paragraph once it is searched; its hits are added to <paramref name="hits"/> before it is given.</summary>
    public IEnumerable<Paragraph> Walk(SearchQuery query, SearchScope scope, List<SearchHit> hits)
    {
        var notes = scope == SearchScope.BodyAndNotes ? new References() : null;
        foreach (var (paragraph, inField, locked, _, _) in Paragraphs(document.Body.Blocks, fields))
        {
            var text = Search(query, StoryRef.Body, paragraph, inField || locked, hits);
            notes?.Add(text);
            yield return paragraph;
        }

        if (notes is null)
        {
            yield break;
        }

        foreach (var (story, blocks) in notes.Stories(document))
        {
            foreach (var (paragraph, inField, locked, _, _) in Paragraphs(blocks, fields))
            {
                Search(query, story, paragraph, inField || locked, hits);
                yield return paragraph;
            }
        }
    }

    private SearchText Search(SearchQuery query, StoryRef story, Paragraph paragraph, bool closed, List<SearchHit> hits)
    {
        if (_moves != document.Edits.Moves)
        {
            _read.Clear();
            _moves = document.Edits.Moves;
        }

        if (!_read.TryGetValue(paragraph, out var entry))
        {
            entry = (story, SearchText.Of(story, paragraph, format));
            _read[paragraph] = entry;
        }

        var text = entry.Text.Text;
        var wanted = query.Text;
        var comparison = query.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var from = 0;
        while (from <= text.Length - wanted.Length)
        {
            var at = text.IndexOf(wanted, from, comparison);
            if (at < 0)
            {
                break;
            }

            if (query.WholeWord && !(TextBoundaries.IsWordBoundary(text, at) && TextBoundaries.IsWordBoundary(text, at + wanted.Length)))
            {
                // No whole word starts inside the run of this character: going on behind it keeps a long run from being compared at each of its places.
                from = TextBoundaries.RunEnd(text, at);
                continue;
            }

            hits.Add(entry.Text.Hit(story, at, wanted.Length, closed, document.Edits.Stamp));
            from = at + wanted.Length;
        }

        return entry.Text;
    }

    /// <summary>
    /// The paragraphs of a list of blocks in document order, tables and content controls entered, each with whether it lies in a field that spans paragraphs of its own list or of a list around it, whether a block content control
    /// around it locks its content, and with its place: the list that holds it and its index there. A row with a tracked deletion is not entered. Without recursion: the depth of a file is not bounded.
    /// </summary>
    internal static IEnumerable<(Paragraph Paragraph, bool InField, bool Locked, IList<Block> Container, int Index)> Paragraphs(IList<Block> blocks, TocIndex fields)
    {
        var open = new Stack<Frame>();
        open.Push(new Frame(blocks, false, false, fields));
        while (open.Count > 0)
        {
            var frame = open.Peek();
            if (frame.Next >= frame.Blocks.Count)
            {
                open.Pop();
                continue;
            }

            var index = frame.Next++;
            var inField = frame.IsInField(index);
            switch (frame.Blocks[index])
            {
                case Paragraph paragraph:
                    yield return (paragraph, inField, frame.Locked, frame.Blocks, index);
                    break;
                case ContentControlBlock control:
                    open.Push(new Frame(control.Content, inField, frame.Locked || SearchText.LocksContent(control.Properties), fields));
                    break;
                case Table table:
                    var cells = new List<TableCell>();
                    CellsOf(table, cells);
                    for (var i = cells.Count - 1; i >= 0; i--)
                    {
                        open.Push(new Frame(cells[i].Blocks, inField, frame.Locked, fields));
                    }

                    break;
                default:
                    break;
            }
        }
    }

    // The cells of a table in document order, those the editor finds paragraphs in. A row with a tracked deletion is not shown (as the layout reads it).
    private static void CellsOf(Table table, List<TableCell> cells)
    {
        var items = new Stack<RowItem>();
        for (var i = table.Rows.Count - 1; i >= 0; i--)
        {
            items.Push(table.Rows[i]);
        }

        while (items.Count > 0)
        {
            switch (items.Pop())
            {
                case TableRow row when row.Properties.Get(s_deletedRow) is null:
                    for (var i = row.Items.Count - 1; i >= 0; i--)
                    {
                        items.Push(row.Items[i]);
                    }

                    break;
                case TableCell cell:
                    cells.Add(cell);
                    break;
                default:
                    break;
            }
        }
    }

    // One list of blocks being walked. Its fields are asked for when its first block is reached, so that a table does not read all its cells at once; they are in order and do not hold each other, so they are passed once.
    private sealed class Frame(IList<Block> blocks, bool enclosed, bool locked, TocIndex fields)
    {
        private List<FieldRange>? _ranges;
        private bool _asked;
        private int _range;

        public IList<Block> Blocks { get; } = blocks;

        public int Next { get; set; }

        public bool Locked { get; } = locked;

        // Asked with rising indexes only.
        public bool IsInField(int index)
        {
            if (enclosed)
            {
                return true;
            }

            if (!_asked)
            {
                _ranges = fields.FieldsOf(Blocks);
                _asked = true;
            }

            if (_ranges is null)
            {
                return false;
            }

            while (_range < _ranges.Count && _ranges[_range].Last < index)
            {
                _range++;
            }

            return _range < _ranges.Count && _ranges[_range].First <= index;
        }
    }

    // The notes the body shows, in the order of their first reference.
    private sealed class References
    {
        private readonly List<int> _footnotes = [];
        private readonly List<int> _endnotes = [];
        private readonly HashSet<int> _seenFootnotes = [];
        private readonly HashSet<int> _seenEndnotes = [];

        public void Add(SearchText text)
        {
            if (text.NoteReferences is not { } references)
            {
                return;
            }

            foreach (var reference in references)
            {
                if (reference is FootnoteReference footnote && _seenFootnotes.Add(footnote.Id))
                {
                    _footnotes.Add(footnote.Id);
                }
                else if (reference is EndnoteReference endnote && _seenEndnotes.Add(endnote.Id))
                {
                    _endnotes.Add(endnote.Id);
                }
            }
        }

        public IEnumerable<(StoryRef Story, IList<Block> Blocks)> Stories(WordDocument document) =>
            Of(document.Footnotes, _footnotes, string.Empty).Concat(Of(document.Endnotes, _endnotes, "endnote:"));

        private static IEnumerable<(StoryRef Story, IList<Block> Blocks)> Of(NoteCollection? notes, List<int> ids, string prefix)
        {
            if (notes is null || ids.Count == 0)
            {
                yield break;
            }

            var byId = StoryLookup.ById(notes);
            foreach (var id in ids)
            {
                if (byId.TryGetValue(id, out var note) && note.Kind == NoteKind.Normal)
                {
                    yield return (new StoryRef(StoryKind.Note, prefix + id.ToString(System.Globalization.CultureInfo.InvariantCulture)), note.Content.Blocks);
                }
            }
        }
    }
}
