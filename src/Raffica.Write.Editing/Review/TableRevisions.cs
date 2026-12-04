using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// The table side of resolving revisions: where the tables of a story are and what belongs to which table (<see cref="Map"/>), the changes of the grid and of a row's <c>w:tblPrEx</c> (kept as unknown content that the
/// table and its history snapshots share, so it is replaced by a changed copy and never edited), and the rows an inserted or deleted row revision is about. Word's rules, <c>Docs/write-word-check.md</c>,
/// "Tracked changes (milestone 4.6a)". The editor edits the live table in place after taking its snapshot, so every method here works on the objects of the document.
/// </summary>
internal static class TableRevisions
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>The tables of some stories: for each table, row, cell and <c>w:tblPrEx</c> item the table it belongs to, and which lists of blocks and paragraphs lie in a table or in a row with a tracked deletion.</summary>
    internal sealed class Map
    {
        private readonly Dictionary<object, Info> _owners = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<IList<Block>, Table> _lists = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Paragraph, TableRow> _inDeletedRow = new(ReferenceEqualityComparer.Instance);

        /// <summary>The owner of a revision item: the table, row, cell or <c>w:tblPrEx</c> item it is about, or null when the map does not reach it.</summary>
        public Info? Of(object? owner) => owner is not null && _owners.TryGetValue(owner, out var info) ? info : null;

        /// <summary>The outermost table that holds the list of blocks (a cell, a content control in a cell, ...), or null for a list that is in no table.</summary>
        public Table? OuterOf(IList<Block> list) => _lists.GetValueOrDefault(list);

        /// <summary>The outermost row with a tracked deletion that holds the paragraph (at any depth), or null.</summary>
        public TableRow? DeletedRowOf(Paragraph paragraph) => _inDeletedRow.GetValueOrDefault(paragraph);

        public void Add(IList<Block> root) => Walk(root, null, 0, false, null, 0);

        private void Walk(IList<Block> blocks, Table? outer, int depth, bool locked, TableRow? deleted, int guard)
        {
            if (guard > RevisionScanner.MaxDepth)
            {
                return;
            }

            if (outer is not null)
            {
                _lists[blocks] = outer;
            }

            foreach (var block in blocks)
            {
                switch (block)
                {
                    case Paragraph paragraph when deleted is not null:
                        _inDeletedRow[paragraph] = deleted;
                        break;
                    case ContentControlBlock control:
                        Walk(control.Content, outer, depth, locked || SearchText.LocksContent(control.Properties), deleted, guard + 1);
                        break;
                    case Table table:
                        var top = outer ?? table;
                        _owners[table] = new Info(table, top, depth, null, locked, blocks);
                        foreach (var item in table.Rows)
                        {
                            if (item is not TableRow row)
                            {
                                continue;
                            }

                            _owners[row] = new Info(table, top, depth, row, locked, blocks);
                            var rowDeleted = deleted ?? (IsDeleted(row) ? row : null);
                            foreach (var part in row.Items)
                            {
                                switch (part)
                                {
                                    case TableCell cell:
                                        _owners[cell] = new Info(table, top, depth, row, locked, blocks);
                                        Walk(cell.Blocks, top, depth + 1, locked, rowDeleted, guard + 1);
                                        break;
                                    case UnknownRowItem unknown:
                                        _owners[unknown] = new Info(table, top, depth, row, locked, blocks);
                                        break;
                                    default:
                                        break;
                                }
                            }
                        }

                        break;
                    default:
                        break;
                }
            }
        }
    }

    /// <summary>What a revision owner belongs to: its table, the outermost table around it, how deep it lies (0 for the outermost), its row, whether a locked content control is around it and the list of blocks the table stands in.</summary>
    internal sealed record Info(Table Table, Table Outer, int Depth, TableRow? Row, bool Locked, IList<Block> List);

    /// <summary>
    /// True when rejecting a <c>w:tblPrExChange</c> loses nothing a person asked to reject. Word writes a change of a row's property (do not split, a height) as a change of the row's <c>w:tblPrEx</c> and keeps the old <c>w:trPr</c>
    /// to itself: the change element holds only the old exceptions, which equal the current ones then. Putting them back would leave the new <c>w:trPr</c> in place while the revision counts as resolved, so the reject is
    /// supported only where the exceptions themselves changed (old and current differ) or the row has no visible row property (nothing could stay); else the revision is left and counted.
    /// </summary>
    public static bool RejectLosesNothing(TableRow row, UnknownRowItem item, XElement change)
    {
        var current = item.Content.Element.Elements().Where(e => !ReferenceEquals(e, change));
        if (!current.SequenceEqual(PropertyRevisions.OldChildren(change), SameElements.Instance))
        {
            return true;
        }

        return !row.Properties.Children.Any(c => c.Name != W + "ins" && c.Name != W + "del" && c.Name != W + "trPrChange");
    }

    // Element equality that ignores the white space between elements (an indented file and a compact one are the same properties) and namespace declarations.
    private sealed class SameElements : IEqualityComparer<XElement>
    {
        public static readonly SameElements Instance = new();

        public bool Equals(XElement? x, XElement? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }

            if (x is null || y is null || x.Name != y.Name)
            {
                return false;
            }

            var left = x.Attributes().Where(a => !a.IsNamespaceDeclaration).ToDictionary(a => a.Name, a => a.Value);
            var right = y.Attributes().Where(a => !a.IsNamespaceDeclaration).ToDictionary(a => a.Name, a => a.Value);
            if (left.Count != right.Count || left.Any(pair => !right.TryGetValue(pair.Key, out var value) || value != pair.Value))
            {
                return false;
            }

            var leftText = string.Concat(x.Nodes().OfType<XText>().Select(n => n.Value)).Trim();
            var rightText = string.Concat(y.Nodes().OfType<XText>().Select(n => n.Value)).Trim();
            return leftText == rightText && x.Elements().SequenceEqual(y.Elements(), this);
        }

        public int GetHashCode(XElement obj) => obj.Name.GetHashCode();
    }
    /// <summary>True when the row carries a tracked deletion of its own (<c>w:del</c> in <c>w:trPr</c>).</summary>
    public static bool IsDeleted(TableRow row) => row.Properties.Get(W + "del") is not null;

    /// <summary>True when a cell of the row takes part in a vertical merge; a row like that is not removed by a revision (the region around it would have to be repaired, which is a guess).</summary>
    public static bool HasMergedCell(TableRow row) => row.Items.OfType<TableCell>().Any(cell => cell.Properties.Get(W + "vMerge") is not null);

    /// <summary>The paragraphs below a list of blocks, tables, rows and content controls looked through, down to the scanner's depth limit.</summary>
    public static List<Paragraph> ParagraphsUnder(IEnumerable<Block> blocks)
    {
        var found = new List<Paragraph>();
        Collect(blocks, found, 0);
        return found;

        static void Collect(IEnumerable<Block> list, List<Paragraph> into, int depth)
        {
            if (depth > RevisionScanner.MaxDepth)
            {
                return;
            }

            foreach (var block in list)
            {
                switch (block)
                {
                    case Paragraph paragraph:
                        into.Add(paragraph);
                        break;
                    case ContentControlBlock control:
                        Collect(control.Content, into, depth + 1);
                        break;
                    case Table table:
                        foreach (var cell in table.Rows.OfType<TableRow>().SelectMany(r => r.Items).OfType<TableCell>())
                        {
                            Collect(cell.Blocks, into, depth + 1);
                        }

                        break;
                    default:
                        break;
                }
            }
        }
    }

    /// <summary>True when the grid change can be resolved: the grid is as it was read (a table edited since keeps its own widths), and a reject needs the same number of columns (a change of the count is a change of cells).</summary>
    public static bool CanResolveGrid(Table table, XElement change, bool accept)
    {
        if (table.KeptGrid is not { } grid || !table.GridIsUnedited || !grid.Element.Elements().Any(e => ReferenceEquals(e, change)))
        {
            return false;
        }

        return accept || change.Element(W + "tblGrid")?.Elements(W + "gridCol").Count() == table.GridColumns.Count;
    }

    /// <summary>Accepts (drops the change) or rejects (the old columns come back) a <c>w:tblGridChange</c>; the grid element is replaced by a changed copy, never edited.</summary>
    public static void ResolveGrid(Table table, XElement change, bool accept)
    {
        var grid = table.KeptGrid ?? throw new InvalidOperationException("The table has no kept grid.");
        var copy = new XElement(grid.Element);
        var position = grid.Element.Elements().TakeWhile(e => !ReferenceEquals(e, change)).Count();
        var changeCopy = copy.Elements().ElementAt(position);
        int[] widths;
        if (accept)
        {
            changeCopy.Remove();
            widths = [.. table.GridColumns];
        }
        else
        {
            var old = changeCopy.Element(W + "tblGrid")?.Elements(W + "gridCol").Select(e => new XElement(e)).ToList() ?? [];
            changeCopy.Remove();
            copy.Elements(W + "gridCol").Remove();
            copy.AddFirst(old);
            widths = [.. old.Select(e => int.TryParse((string?)e.Attribute(W + "w"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : 0)];
        }

        table.SetKeptGrid(new UnknownContent(copy), widths);
    }

    /// <summary>Accepts or rejects a <c>w:tblPrExChange</c> of a row's <c>w:tblPrEx</c> item: the item is replaced by a changed copy; an item left empty is removed.</summary>
    public static void ResolveRowExceptions(Info info, UnknownRowItem item, XElement change, bool accept)
    {
        var row = info.Row ?? throw new InvalidOperationException("The item is not in a row.");
        var at = -1;
        for (var i = 0; i < row.Items.Count; i++)
        {
            if (ReferenceEquals(row.Items[i], item))
            {
                at = i;
                break;
            }
        }

        if (at < 0)
        {
            throw new InvalidOperationException("The item is not in the row.");
        }

        var copy = new XElement(item.Content.Element);
        var position = item.Content.Element.Elements().TakeWhile(e => !ReferenceEquals(e, change)).Count();
        var changeCopy = copy.Elements().ElementAt(position);
        if (accept)
        {
            changeCopy.Remove();
        }
        else
        {
            var old = PropertyRevisions.OldChildren(changeCopy).Select(e => new XElement(e)).ToList();
            copy.RemoveNodes();
            copy.Add(old);
        }

        if (!copy.HasElements && copy.Attributes().All(a => a.IsNamespaceDeclaration))
        {
            row.Items.RemoveAt(at);
            if (at < row.PropertiesPosition)
            {
                row.PropertiesPosition--;
            }

            return;
        }

        var replacement = new UnknownRowItem(new UnknownContent(copy));
        item.CopyAttributesTo(replacement);
        row.Items[at] = replacement;
    }

    /// <summary>
    /// Takes the marker of a row revision off the paragraph marks of the row's own cells (the marks are one revision with the row and are not listed): the <c>w:ins</c> or <c>w:del</c> of the kind in the paragraph's
    /// <c>w:rPr</c>, then the emptied <c>w:rPr</c> and <c>w:pPr</c>. A paragraph deeper than a cell's own list (in a nested table or a control) is not touched, the scanner does not read those as the row's marks either.
    /// </summary>
    public static void RemoveCellMarks(TableRow row, XName kind)
    {
        foreach (var cell in row.Items.OfType<TableCell>())
        {
            foreach (var paragraph in cell.Blocks.OfType<Paragraph>())
            {
                var holder = paragraph.Properties.Children.FirstOrDefault(c => c.Name == W + "rPr");
                if (holder?.Element(kind) is { } marker)
                {
                    ParagraphMerge.RemoveMarker(paragraph, marker);
                }
            }
        }
    }

    /// <summary>The wrappers of deleted content (<c>w:del</c>, not a move) at any depth of the paragraph's inlines.</summary>
    public static List<TrackedChange> DeletionsIn(Paragraph paragraph) =>
        [.. RevisionOperations.Flatten(paragraph.Inlines).OfType<TrackedChange>().Where(c => c.Kind == TrackedChangeKind.Delete)];
}
