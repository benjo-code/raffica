using System.Xml.Linq;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Tests.Support;

/// <summary>
/// What the body of a document reads like once every tracked change is accepted or rejected (milestone 4.6a), worked out from the model alone: no editor, no layout, no <c>RevisionScanner</c>, no <c>RevisionPlan</c>.
/// It is the rule of ECMA-376 and of what Word was seen to do (<c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"); change it only to follow Word, never to follow the engine.
/// <list type="bullet">
/// <item>An insertion and a move-to stay when accepted and go when rejected; a deletion and a move-from go when accepted and stay when rejected. A revision inside another follows the outer one (what is inside a removed insertion is gone with it).</item>
/// <item>A paragraph mark that takes effect (accepted: deleted or moved away; rejected: inserted or moved here) joins the paragraph to the one behind it, which keeps the text of both and its own properties; the join chains. A mark with no paragraph behind it in its own list of blocks (the last of a body, a cell or a control, or one before a table) never takes effect (Word, recorded).</item>
/// <item>A table row marked deleted goes when accepted, one marked inserted goes when rejected. A table that loses every row goes; an empty paragraph takes its place when the list of blocks would have no paragraph left, would end in a table, would hold two tables side by side, or when a removed row carried a bookmark or comment anchor (Write's rule for anchors, Word's for the rest).</item>
/// </list>
/// The answer is the text of every paragraph of the body in document order, tables and content controls entered: text, <c>\t</c> for a tab, <c>\n</c> for a line break and <c>\f</c> for a page or column break; pictures, fields' instructions and unknown content have no text. <see cref="Resolved"/> reads the body only; <see cref="ResolvedStories"/> reads the notes, headers and footers as well.
/// </summary>
internal static class ReferenceRevisions
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>The paragraph texts of the body after every revision was accepted or rejected.</summary>
    public static IReadOnlyList<string> Resolved(WordDocument document, RevisionAction action)
    {
        ArgumentNullException.ThrowIfNull(document);
        var output = new List<string>();
        foreach (var node in Nodes(document.Body.Blocks, action))
        {
            node.Flatten(output);
        }

        return output;
    }

    /// <summary>
    /// How many revisions of the body, of its notes and of its headers and footers can still be resolved by text: content wrappers, paragraph marks and table rows (marked inserted or deleted) of the authors <paramref name="by"/> accepts. Property changes do not count.
    /// </summary>
    public static int Remaining(WordDocument document, Func<string, bool> by)
    {
        ArgumentNullException.ThrowIfNull(document);
        var count = 0;
        CountBlocks(document.Body.Blocks, by, ref count);
        foreach (var note in NormalNotes(document.Footnotes).Concat(NormalNotes(document.Endnotes)))
        {
            CountBlocks(note.Content.Blocks, by, ref count);
        }

        foreach (var part in document.HeadersFooters.Values)
        {
            CountBlocks(part.Content.Blocks, by, ref count);
        }

        return count;
    }

    /// <summary>
    /// The text of every story after every change was accepted or rejected, one line for each paragraph: the body (<c>body</c>), each ordinary note that a shown reference of the body names (<c>footnote 1</c>, <c>endnote 2</c>; the
    /// note of a reference in text that goes is gone with it, as in Word) and each header and footer by the key of its relationship (<c>header rId7</c>). The same rules as <see cref="Resolved"/>.
    /// </summary>
    public static IReadOnlyList<string> ResolvedStories(WordDocument document, RevisionAction action)
    {
        ArgumentNullException.ThrowIfNull(document);
        var references = new HashSet<(bool Endnote, int Id)>();
        var lines = new List<string>();
        foreach (var node in Nodes(document.Body.Blocks, action, references))
        {
            Lines("body", node, lines);
        }

        foreach (var (endnote, collection) in new[] { (false, document.Footnotes), (true, document.Endnotes) })
        {
            foreach (var note in collection?.Notes.Where(n => n.Kind == NoteKind.Normal && references.Contains((endnote, n.Id))) ?? [])
            {
                foreach (var node in Nodes(note.Content.Blocks, action))
                {
                    Lines($"{(endnote ? "endnote" : "footnote")} {note.Id}", node, lines);
                }
            }
        }

        foreach (var key in document.HeadersFooters.Keys.Order(StringComparer.Ordinal))
        {
            var part = document.HeadersFooters[key];
            foreach (var node in Nodes(part.Content.Blocks, action))
            {
                Lines($"{(part.Kind == HeaderFooterKind.Footer ? "footer" : "header")} {key}", node, lines);
            }
        }

        return lines;

        static void Lines(string story, Node node, List<string> lines)
        {
            var texts = new List<string>();
            node.Flatten(texts);
            lines.AddRange(texts.Select(t => story + ": " + t));
        }
    }

    // ----------------------------------------------------------------------------------------------------------------------------
    // The nodes of one list of blocks after the revisions: a paragraph (its text), a table (the nodes of its cells), or a table that went (kept until its place is decided).

    private abstract record Node
    {
        public abstract void Flatten(List<string> output);
    }

    private sealed record Para(string Text) : Node
    {
        public override void Flatten(List<string> output) => output.Add(Text);
    }

    private sealed record Tab(List<List<Node>> Cells) : Node
    {
        public override void Flatten(List<string> output)
        {
            foreach (var cell in Cells)
            {
                foreach (var node in cell)
                {
                    node.Flatten(output);
                }
            }
        }
    }

    // A table whose every row went: unprocessed, it still counts as a table; Anchors says a removed row carried a bookmark or comment anchor.
    private sealed record Gone(bool Anchors) : Node
    {
        public override void Flatten(List<string> output) => throw new InvalidOperationException("A removed table was never resolved.");
    }

    private static List<Node> Nodes(IList<Block> blocks, RevisionAction action, HashSet<(bool Endnote, int Id)>? references = null)
    {
        // First the nodes of the blocks, a paragraph that goes into the next left out and its text carried on.
        var nodes = new List<Node>();
        var carried = new System.Text.StringBuilder();
        var carrying = false;
        for (var i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case Paragraph paragraph:
                    carried.Append(TextOf(paragraph.Inlines, action, true, references));
                    carrying = true;
                    if (MarkTakesEffect(paragraph, action) && NextBlock(blocks, i) is Paragraph)
                    {
                        break;
                    }

                    nodes.Add(new Para(carried.ToString()));
                    carried.Clear();
                    carrying = false;
                    break;
                case Table table:
                    nodes.Add(TableNode(table, action, references));
                    break;
                case ContentControlBlock control:
                    // A control is its own list of blocks: the nodes of its content stand where it stands.
                    nodes.AddRange(Nodes(control.Content, action, references));
                    break;
            }
        }

        if (carrying)
        {
            nodes.Add(new Para(carried.ToString()));
        }

        // Then the tables that went, from the first: the place is held by an empty paragraph where the list needs one.
        for (var at = 0; at < nodes.Count; at++)
        {
            if (nodes[at] is not Gone gone)
            {
                continue;
            }

            nodes.RemoveAt(at);
            var noParagraph = !nodes.OfType<Para>().Any();
            var before = at > 0 ? nodes[at - 1] : null;
            var after = at < nodes.Count ? nodes[at] : null;
            var open = before is Tab or Gone && (after is null or Tab or Gone);
            if (gone.Anchors || noParagraph || open)
            {
                nodes.Insert(at, new Para(string.Empty));
            }
            else
            {
                at--;
            }
        }

        return nodes;
    }

    private static IEnumerable<Note> NormalNotes(NoteCollection? notes) => notes?.Notes.Where(n => n.Kind == NoteKind.Normal) ?? Enumerable.Empty<Note>();

    private static Block? NextBlock(IList<Block> blocks, int index) => index + 1 < blocks.Count ? blocks[index + 1] : null;

    private static Node TableNode(Table table, RevisionAction action, HashSet<(bool Endnote, int Id)>? references)
    {
        var rows = table.Rows.OfType<TableRow>().ToList();
        var kept = new List<TableRow>();
        var anchors = false;
        foreach (var row in rows)
        {
            if (RowGoes(row, action))
            {
                anchors |= HoldsAnchors(row);
            }
            else
            {
                kept.Add(row);
            }
        }

        if (rows.Count > 0 && kept.Count == 0)
        {
            return new Gone(anchors);
        }

        var cells = new List<List<Node>>();
        foreach (var row in kept)
        {
            foreach (var cell in row.Items.OfType<TableCell>())
            {
                cells.Add(Nodes(cell.Blocks, action, references));
            }
        }

        return new Tab(cells);
    }

    // The row of a table with a tracked row insertion or deletion goes when that is the turn of the action.
    private static bool RowGoes(TableRow row, RevisionAction action)
    {
        var name = action == RevisionAction.Accept ? W + "del" : W + "ins";
        return row.Properties.Children.Any(c => c.Name == name);
    }

    private static bool HoldsAnchors(TableRow row) =>
        row.Items.OfType<TableCell>().SelectMany(c => c.Blocks).Any(b => BlockHoldsAnchors(b));

    private static bool BlockHoldsAnchors(Block block) => block switch
    {
        Paragraph paragraph => InlinesHoldAnchors(paragraph.Inlines),
        Table table => table.Rows.OfType<TableRow>().Any(HoldsAnchors),
        ContentControlBlock control => control.Content.Any(BlockHoldsAnchors),
        _ => false,
    };

    private static bool InlinesHoldAnchors(IEnumerable<Inline> inlines)
    {
        foreach (var inline in inlines)
        {
            var found = inline switch
            {
                BookmarkStart or BookmarkEnd or CommentRangeStart or CommentRangeEnd => true,
                Run run => run.Content.OfType<CommentReference>().Any(),
                TrackedChange change => InlinesHoldAnchors(change.Inlines),
                Hyperlink link => InlinesHoldAnchors(link.Inlines),
                SimpleField field => InlinesHoldAnchors(field.Inlines),
                ContentControlInline control => InlinesHoldAnchors(control.Inlines),
                _ => false,
            };
            if (found)
            {
                return true;
            }
        }

        return false;
    }

    // ----------------------------------------------------------------------------------------------------------------------------
    // The paragraph mark and the text.

    private static bool MarkTakesEffect(Paragraph paragraph, RevisionAction action)
    {
        foreach (var kind in MarkKinds(paragraph))
        {
            if (action == RevisionAction.Accept ? kind is TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom : kind is TrackedChangeKind.Insert or TrackedChangeKind.MoveTo)
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<TrackedChangeKind> MarkKinds(Paragraph paragraph) => MarkElements(paragraph).Select(m => KindOf(m.Name)!.Value);

    private static IEnumerable<XElement> MarkElements(Paragraph paragraph) =>
        paragraph.Properties.Children.Where(c => c.Name == W + "rPr").SelectMany(c => c.Elements()).Where(m => KindOf(m.Name) is not null);

    private static TrackedChangeKind? KindOf(XName name) =>
        name == W + "ins" ? TrackedChangeKind.Insert
        : name == W + "del" ? TrackedChangeKind.Delete
        : name == W + "moveFrom" ? TrackedChangeKind.MoveFrom
        : name == W + "moveTo" ? TrackedChangeKind.MoveTo
        : null;

    private static bool Shown(TrackedChangeKind kind, RevisionAction action) =>
        action == RevisionAction.Accept ? kind is TrackedChangeKind.Insert or TrackedChangeKind.MoveTo : kind is TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom;

    private static string TextOf(IEnumerable<Inline> inlines, RevisionAction action, bool shown, HashSet<(bool Endnote, int Id)>? references)
    {
        var text = new System.Text.StringBuilder();
        Append(text, inlines, action, shown, references);
        return text.ToString();
    }

    private static void Append(System.Text.StringBuilder text, IEnumerable<Inline> inlines, RevisionAction action, bool shown, HashSet<(bool Endnote, int Id)>? references)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run when shown:
                    foreach (var content in run.Content)
                    {
                        switch (content)
                        {
                            case TextContent t:
                                text.Append(t.Text);
                                break;
                            case DeletedText d:
                                text.Append(d.Text);
                                break;
                            case FootnoteReference f:
                                references?.Add((false, f.Id));
                                break;
                            case EndnoteReference e:
                                references?.Add((true, e.Id));
                                break;
                            case TabContent:
                                text.Append('\t');
                                break;
                            case BreakContent { Kind: BreakKind.TextWrapping }:
                                text.Append('\n');
                                break;
                            case BreakContent:
                                text.Append('\f');
                                break;
                        }
                    }

                    break;
                case TrackedChange change:
                    Append(text, change.Inlines, action, shown && Shown(change.Kind, action), references);
                    break;
                case Hyperlink link:
                    Append(text, link.Inlines, action, shown, references);
                    break;
                case SimpleField field:
                    Append(text, field.Inlines, action, shown, references);
                    break;
                case ContentControlInline control:
                    Append(text, control.Inlines, action, shown, references);
                    break;
            }
        }
    }

    // ----------------------------------------------------------------------------------------------------------------------------
    // What is left to resolve.

    private static void CountBlocks(IEnumerable<Block> blocks, Func<string, bool> by, ref int count)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    foreach (var mark in MarkElements(paragraph))
                    {
                        count += by((string?)mark.Attribute(W + "author") ?? string.Empty) ? 1 : 0;
                    }

                    CountInlines(paragraph.Inlines, by, ref count);
                    break;
                case Table table:
                    foreach (var row in table.Rows.OfType<TableRow>())
                    {
                        foreach (var marker in row.Properties.Children.Where(c => c.Name == W + "ins" || c.Name == W + "del"))
                        {
                            count += by((string?)marker.Attribute(W + "author") ?? string.Empty) ? 1 : 0;
                        }

                        foreach (var cell in row.Items.OfType<TableCell>())
                        {
                            CountBlocks(cell.Blocks, by, ref count);
                        }
                    }

                    break;
                case ContentControlBlock control:
                    CountBlocks(control.Content, by, ref count);
                    break;
            }
        }
    }

    private static void CountInlines(IEnumerable<Inline> inlines, Func<string, bool> by, ref int count)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case TrackedChange change:
                    count += by(change.Info.Author ?? string.Empty) ? 1 : 0;
                    CountInlines(change.Inlines, by, ref count);
                    break;
                case Hyperlink link:
                    CountInlines(link.Inlines, by, ref count);
                    break;
                case SimpleField field:
                    CountInlines(field.Inlines, by, ref count);
                    break;
                case ContentControlInline control:
                    CountInlines(control.Inlines, by, ref count);
                    break;
            }
        }
    }
}
