using Raffica.Write.Model;

namespace Raffica.Write.Layout;

/// <summary>
/// The effective character formatting of a run, read through the layout's own <see cref="StyleResolver"/> so the editor and the page agree.
/// The resolver snapshots the styles when it is made: make a new instance after a style change. A paragraph in a table cell is resolved
/// with the cell's format as the layout does it. The enclosing cell of every paragraph that is in a table is found by one walk of the tables of that story
/// (<see cref="TableGeometry.Of"/> once per table; a block of the story itself is not stored, its absence is the answer: the walk of the thesis
/// stored every one of its thousands of paragraphs per revision, which was most of the 3.5 ms of a formatting operation and its garbage collections on a laptop) and remembered for as long as <see cref="DocumentEdits.Stamp"/> stays the same:
/// every edit that restructures blocks (insert, delete, split, merge, table change, undo, redo) raises the revision and drops the index.
/// A formatting operation changes properties in place and never moves a block, so one operation reads one index. A paragraph the index
/// does not know is looked up once more with a fresh walk (once per revision, not when the index was made by this very call) before it counts as outside every table.
/// The instance is safe to call from several threads.
/// </summary>
public sealed class LayoutEffectiveFormat(WordDocument document) : IEffectiveFormat
{
    private readonly WordDocument _document = document ?? throw new ArgumentNullException(nameof(document));
    private readonly StyleResolver _resolver = new(document.Styles, document.Settings, document.Numbering);
    private readonly object _gate = new();
    private readonly Dictionary<StoryRef, Dictionary<Paragraph, Place>> _stories = [];
    private EditStamp _stamp = new(int.MinValue, int.MinValue);
    private bool _rewalked;
    private Dictionary<(bool Endnote, int Id), Note>? _notes;
    private StoryRef _lastStory;
    private int _lastIndex;

    /// <summary>How many story walks were made (for tests: the walks are one per story and revision, not one per call).</summary>
    internal int StoryWalks { get; private set; }

    public EffectiveRun ForRun(StoryRef story, Paragraph paragraph, Run run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Of(RunOwner(story, paragraph), run);
    }

    public Func<Run, EffectiveRun> RunsOf(StoryRef story, Paragraph paragraph)
    {
        var owner = RunOwner(story, paragraph);
        return run =>
        {
            ArgumentNullException.ThrowIfNull(run);
            return Of(owner, run);
        };
    }

    public EffectiveRun ForMark(StoryRef story, Paragraph paragraph)
    {
        var resolved = Resolve(story, paragraph);
        return Map(_resolver.ForParagraphMark(resolved));
    }

    public EffectiveParagraph ForParagraph(StoryRef story, Paragraph paragraph)
    {
        var resolved = Resolve(story, paragraph);
        return new EffectiveParagraph(resolved.StyleId, resolved.NumberingId, resolved.NumberingLevel, resolved.OutlineLevel);
    }

    /// <summary>The fully resolved formatting of a run, or of the paragraph mark when <paramref name="run"/> is null (what the page shows; the ribbon reads its font, size and colours).</summary>
    public ResolvedRun ResolveRun(StoryRef story, Paragraph paragraph, Run? run)
    {
        var resolved = Resolve(story, paragraph);
        return run is null ? _resolver.ForParagraphMark(resolved) : _resolver.ForRun(resolved, run);
    }

    /// <summary>The fully resolved formatting of a paragraph (styles, numbering and table style applied).</summary>
    public ResolvedParagraph ResolveParagraph(StoryRef story, Paragraph paragraph) => Resolve(story, paragraph);

    // What answers for the runs of a paragraph: its style and its cell, never its other properties, whose reading would cost each run as much as the paragraph is long.
    private ResolvedParagraph RunOwner(StoryRef story, Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        var cell = CellFormatOf(story, paragraph);
        lock (_gate)
        {
            return _resolver.ForRunsOf(paragraph.Properties.StyleId, cell);
        }
    }

    private EffectiveRun Of(ResolvedParagraph owner, Run run)
    {
        lock (_gate)
        {
            return Map(_resolver.ForRun(owner, run));
        }
    }

    private ResolvedParagraph Resolve(StoryRef story, Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        return _resolver.ForParagraph(paragraph, CellFormatOf(story, paragraph));
    }

    private ResolvedCellFormat? CellFormatOf(StoryRef story, Paragraph paragraph)
    {
        lock (_gate)
        {
            var stamp = _document.Edits.Stamp;
            if (stamp != _stamp)
            {
                _stories.Clear();
                _notes = null;
                _stamp = stamp;
                _rewalked = false;
            }

            // A paragraph the index of this revision holds is answered from it; asking the top level first would search all of it for every paragraph below it.
            Place place = default;
            var made = false;
            var indexed = _stories.TryGetValue(story, out var index);
            if (!indexed || !index!.TryGetValue(paragraph, out place))
            {
                // A paragraph that is a block of the story itself has no cell, and that is nearly every paragraph: it is found by a plain search (no allocation) and never earns a walk. The walk of the
                // tables of the thesis allocated 600 KB each time, twice for every formatting operation (the revision is new after each), and the garbage collections of that were the heavy tail of the operation.
                if (IsTopLevel(story, paragraph))
                {
                    return null;
                }

                if (!indexed)
                {
                    index = Walk(story);
                    made = true;
                }

                if (!index!.TryGetValue(paragraph, out place) && !_rewalked && !made)
                {
                    // A structure change that did not raise the revision (a hand-made model): walk once more per revision.
                    _rewalked = true;
                    index = Walk(story);
                    index.TryGetValue(paragraph, out place);
                }
            }

            return place.Table?.CellOf(place.Cell!)?.Format(_resolver);
        }
    }

    private bool IsTopLevel(StoryRef story, Paragraph paragraph)
    {
        if (BlocksOf(story) is not { } blocks)
        {
            return false;
        }

        // The search starts where the last one ended and goes around: a reader that goes through a story in order finds each paragraph at once.
        var start = story == _lastStory && _lastIndex < blocks.Count ? _lastIndex : 0;
        for (var n = 0; n < blocks.Count; n++)
        {
            var i = start + n < blocks.Count ? start + n : start + n - blocks.Count;
            if (ReferenceEquals(blocks[i], paragraph))
            {
                (_lastStory, _lastIndex) = (story, i);
                return true;
            }
        }

        return false;
    }

    private Dictionary<Paragraph, Place> Walk(StoryRef story)
    {
        StoryWalks++;
        var index = new Dictionary<Paragraph, Place>(ReferenceEqualityComparer.Instance);
        if (BlocksOf(story) is { } blocks)
        {
            Collect(blocks, default, index);
        }

        _stories[story] = index;
        return index;
    }

    private IList<Block>? BlocksOf(StoryRef story) => story.Kind switch
    {
        StoryKind.Body => _document.Body.Blocks,
        StoryKind.HeaderFooter => story.Key is not null && _document.HeadersFooters.TryGetValue(story.Key, out var part) ? part.Content.Blocks : null,
        StoryKind.Note when story.Key is not null && story.Key.StartsWith("endnote:", StringComparison.Ordinal) =>
            int.TryParse(story.Key.AsSpan("endnote:".Length), out var endId) ? NoteOf(endnote: true, endId)?.Content.Blocks : null,
        StoryKind.Note => int.TryParse(story.Key, out var noteId) ? NoteOf(endnote: false, noteId)?.Content.Blocks : null,
        StoryKind.Comment => int.TryParse(story.Key, out var commentId) ? _document.Comments?.Find(commentId)?.Content.Blocks : null,
        _ => null,
    };

    // The notes by their id, listed once per revision: asking the collection for each paragraph of each note would walk its list every time. A note the list does not hold yet (a hand-made model) is asked for there.
    private Note? NoteOf(bool endnote, int id)
    {
        if (_notes is null)
        {
            _notes = [];
            foreach (var (isEnd, notes) in new[] { (false, _document.Footnotes), (true, _document.Endnotes) })
            {
                foreach (var note in notes?.Notes ?? [])
                {
                    _notes.TryAdd((isEnd, note.Id), note);
                }
            }
        }

        return _notes.TryGetValue((endnote, id), out var found) ? found : (endnote ? _document.Endnotes : _document.Footnotes)?.Find(id);
    }

    // Walks tables and content controls without reading any table geometry; a paragraph in a table is remembered with the table and the cell around it (the innermost), a paragraph of a content control
    // outside every table with no cell, and a block of the story itself not at all (it has no cell). The geometry of a table is read when a paragraph of that table is first asked for, so the format of a paragraph in one table never reads the others (the
    // geometry of all tables of the thesis allocated 600 KB for every walk, twice for every formatting operation).
    private static void Collect(IList<Block> blocks, Place cell, Dictionary<Paragraph, Place> index, bool inControl = false)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph p when cell.Table is not null || inControl:
                    index.TryAdd(p, cell);
                    break;
                case ContentControlBlock control:
                    Collect(control.Content, cell, index, inControl: true);
                    break;
                case Table table:
                    CollectTable(table, index);
                    break;
            }
        }
    }

    private static void CollectTable(Table table, Dictionary<Paragraph, Place> index)
    {
        var entry = new TableEntry(table);
        foreach (var rowItem in table.Rows)
        {
            if (rowItem is not TableRow row)
            {
                continue;
            }

            foreach (var item in row.Items)
            {
                if (item is TableCell tableCell)
                {
                    Collect(tableCell.Blocks, new Place(entry, tableCell), index);
                }
            }
        }
    }

    // A paragraph's place: the table and the cell of it (no table: outside every table).
    private readonly record struct Place(TableEntry? Table, TableCell? Cell);

    // A table whose geometry is read on the first question about one of its cells (the rows, starts and column count come from the layout's own reader, so the conditional regions resolve as they
    // do on the page); a cell the geometry does not hold (a hidden or unknown one) has no cell format. The places of all cells are listed with the geometry and the table's own properties are read
    // once: a reader of every cell would otherwise search the rows and read those properties again for each of them.
    private sealed class TableEntry(Table table)
    {
        private TableGeometry? _geometry;
        private ResolvedTable? _resolved;
        private Dictionary<TableCell, (int Row, int Column)>? _places;
        private Dictionary<TableCell, CellEntry>? _cells;

        public CellEntry? CellOf(TableCell cell)
        {
            if (_geometry is null || _places is null)
            {
                _geometry = TableGeometry.Of(table);
                _places = new Dictionary<TableCell, (int Row, int Column)>(ReferenceEqualityComparer.Instance);
                for (var r = 0; r < _geometry.Rows.Count; r++)
                {
                    var cells = _geometry.Rows[r].Cells;
                    for (var c = 0; c < cells.Count; c++)
                    {
                        if (cells[c] is { } own)
                        {
                            _places.TryAdd(own, (r, c));
                        }
                    }
                }
            }

            if (!_places.TryGetValue(cell, out var place))
            {
                return null;
            }

            _cells ??= new Dictionary<TableCell, CellEntry>(ReferenceEqualityComparer.Instance);
            if (!_cells.TryGetValue(cell, out var entry))
            {
                entry = new CellEntry(this, _geometry, place.Row, place.Column, cell);
                _cells[cell] = entry;
            }

            return entry;
        }

        public ResolvedTable Resolved(StyleResolver resolver) => _resolved ??= resolver.ForTable(table);
    }

    // The place of a cell; its format is resolved on the first paragraph that asks and then kept for the revision.
    private sealed class CellEntry(TableEntry table, TableGeometry geometry, int row, int column, TableCell cell)
    {
        private ResolvedCellFormat? _format;

        public ResolvedCellFormat? Format(StyleResolver resolver)
        {
            return _format ??= table.Resolved(resolver).CellFormat(row, geometry.Starts[row][column], geometry.Rows.Count, geometry.Columns, cell);
        }
    }

    private static EffectiveRun Map(ResolvedRun run) => new(
        run.Bold,
        run.Italic,
        run.Underline != UnderlineKind.None,
        run.Strike,
        run.SmallCaps,
        run.Caps,
        run.VerticalAlignment switch
        {
            RunVerticalAlignment.Superscript => VerticalPosition.Superscript,
            RunVerticalAlignment.Subscript => VerticalPosition.Subscript,
            _ => VerticalPosition.Baseline,
        },
        run.Hidden,
        run.Language);
}
