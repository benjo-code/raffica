using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>Why a line break or a page break was not made.</summary>
public enum BreakRefusal
{
    /// <summary>A page break goes into the text of the document, not into a header, a footer, a note or a comment.</summary>
    NotInBody,

    /// <summary>A page break does not go into a table cell (Word splits the table there; Write does not).</summary>
    InTableCell,

    /// <summary>A page break does not go into a content control that holds one paragraph, or into a control inside a line.</summary>
    SingleParagraphControl,

    /// <summary>The place is in a table of contents, or (for a page break) in any field that spans paragraphs.</summary>
    InsideField,

    /// <summary>A content control that holds plain text of one line takes no line break.</summary>
    NoLineBreakHere,

    /// <summary>Only the first blocks of the file are open.</summary>
    PrefixDocument,

    /// <summary>The selection runs over a section break, or from one table cell, content control or story into another.</summary>
    Selection,
}

public sealed partial class TextEditor
{
    /// <summary>Why <see cref="InsertLineBreak"/> or <see cref="InsertPageBreak"/> returned null; null after a break that was made.</summary>
    public BreakRefusal? LastBreakRefusal { get; private set; }

    /// <summary>
    /// Replaces the selection with a line break (<c>w:br</c> without a type) in the same paragraph, as one history step. The break joins the run before it and so has that formatting (at a paragraph start the run
    /// after it); text typed behind it takes the formatting of the text that follows in the same link, control or tracked change; where the break ends the paragraph, that of the paragraph; otherwise that of the break (<see cref="InsertText(TextRange, string)"/>). Null, with <see cref="LastBreakRefusal"/>, in a content control that holds one line of plain
    /// text, in a table of contents and for a selection that cannot be deleted; nothing changes then. A stale position throws <see cref="StalePositionException"/> before anything changes.
    /// </summary>
    public EditResult? InsertLineBreak(TextRange selection)
    {
        LastBreakRefusal = null;
        LastFieldRefusal = null;
        if (Resolve(selection) is not { } span || (!span.IsCollapsed && RemovesSectionBreak(span)))
        {
            return Refuse(BreakRefusal.Selection);
        }

        if (TocRefusalOf(span) is not null)
        {
            return Refuse(BreakRefusal.InsideField);
        }

        if (BreakRuleOf(span.Story, span.Container) == BreakRule.None || TakesNoLineBreak(span.Story, span.First, span.FirstOffset))
        {
            return Refuse(BreakRefusal.NoLineBreakHere);
        }

        return InsertCore(selection, "\n", null, lineBreak: true);
    }

    /// <summary>
    /// Starts a new page at the selection (which it replaces) as one history step, in the shape Word makes: the break stands in a paragraph of its own, without the style or paragraph layout of its neighbours; its
    /// mark carries the formatting the text at that place has, written directly (that of the paragraph's style and of the character before). In the middle of a paragraph the text behind the caret follows in a
    /// paragraph with the original properties; at the start the break paragraph goes in front of the unchanged paragraph (also of an empty one); at the end an empty paragraph with the original properties follows
    /// the break. The caret is at the start of the paragraph behind the break, and a section break stays with the last paragraph. Null, with <see cref="LastBreakRefusal"/>, where
    /// <see cref="RefusalForPageBreak"/> refuses; nothing changes then.
    /// </summary>
    public EditResult? InsertPageBreak(TextRange selection, bool prefixDocument = false)
    {
        LastFieldRefusal = null;
        LastBreakRefusal = RefusalForPageBreak(selection, prefixDocument);
        if (LastBreakRefusal is not null)
        {
            return null;
        }

        var revision = History.BeginOperation();
        var span = Resolve(selection)!;
        var old = CloneBlocks(span);
        var references = span.IsCollapsed ? [] : ReferencesIn(span);
        var paragraph = span.First;
        var offset = span.FirstOffset;
        var removed = 1;
        if (!span.IsCollapsed)
        {
            var deleted = DeleteSpan(span);
            paragraph = deleted.Survivor;
            offset = deleted.Offset;
            removed = deleted.Removed;
        }

        var map = Map(span.Story, paragraph);
        var length = map.Projection.Text.Length;
        offset = EditRules.Snap(map, offset);
        var before = offset > 0 ? ResolvePoint(map, offset).Run : null;
        var broken = BreakParagraph(paragraph, before, length == 0);
        Paragraph caret;
        int added;
        if (offset == 0)
        {
            span.Container.Insert(span.FirstIndex, broken);
            caret = paragraph;
            added = 2;
        }
        else
        {
            var atEnd = offset >= length;
            var shell = Shell(paragraph);
            var (item, chars) = CutOf(map, ResolvePoint(map, offset));
            foreach (var inline in InlineSplitter.Split(paragraph, item, chars))
            {
                shell.Inlines.Add(inline);
            }

            shell.SectionBreak = paragraph.SectionBreak;
            paragraph.SectionBreak = null;
            if (atEnd && before is not null)
            {
                // The paragraph mark Word leaves in front of the break has the formatting of the text before it; the original mark goes with the empty paragraph behind the break.
                FormatMark(paragraph, DirectFormatting(before.Properties.Children));
            }

            InsertRange(span.Container, span.FirstIndex + 1, new Block[] { broken, shell });
            caret = shell;
            added = 3;
        }

        var gone = RemoveNotesOf(references);
        _document.Edits.Raise();
        var result = new EditResult(new TextPosition(span.Story, caret, 0), [new BlockChange(span.Story, span.Container, span.FirstIndex, removed, added, old)], Objects: gone);
        _document.Edits.Attribute(result.Changes);
        History.Record(result, new EditHistory.Point(span.FirstIndex, span.FirstOffset), revision, null);
        return result;
    }

    /// <summary>
    /// Why a page break cannot replace the selection, or null: a prefix document, a place outside the body, a table cell, a content control of one paragraph or inside a line (strictly inside: its edges take the break),
    /// a table of contents or any other field over several paragraphs (also one that holds the table or the control the place is in), and a selection that cannot be deleted. Nothing changes.
    /// </summary>
    public BreakRefusal? RefusalForPageBreak(TextRange selection, bool prefixDocument = false)
    {
        if (prefixDocument)
        {
            return BreakRefusal.PrefixDocument;
        }

        if (selection.Start.Story.Kind != StoryKind.Body || selection.End.Story.Kind != StoryKind.Body)
        {
            return BreakRefusal.NotInBody;
        }

        var body = _document.Body.Blocks;
        var (_, startContainer, _) = Locate(selection.Start);
        var (_, endContainer, _) = Locate(selection.End);
        if (TableDepthOf(body, startContainer) > 0 || TableDepthOf(body, endContainer) > 0)
        {
            return BreakRefusal.InTableCell;
        }

        if (Resolve(selection) is not { } span || (!span.IsCollapsed && RemovesSectionBreak(span)))
        {
            return BreakRefusal.Selection;
        }

        // The list of the place and every list around it: a control in a field's result is part of the field.
        for (var i = span.FirstIndex; i <= span.LastIndex; i++)
        {
            if (IsInMultiParagraphField(span.Container, i))
            {
                return BreakRefusal.InsideField;
            }
        }

        if (!ReferenceEquals(span.Container, body) && EnclosedByField(body, span.Container, 0) == true)
        {
            return BreakRefusal.InsideField;
        }

        return InSingleParagraphControl(body, span.Container)
            || CutsInlineControl(span.Story, span.First, span.FirstOffset)
            || CutsInlineControl(span.Story, span.Last, span.LastOffset)
            ? BreakRefusal.SingleParagraphControl
            : null;
    }

    private EditResult? Refuse(BreakRefusal refusal)
    {
        LastBreakRefusal = refusal;
        return null;
    }

    // Whether a block that holds the target list (a content control or a table, at any depth below blocks) lies in a field of its own list; null when the target is not below these blocks.
    private bool? EnclosedByField(IList<Block> blocks, IList<Block> target, int depth)
    {
        if (depth > 64)
        {
            return null;
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is not ContentControlBlock control)
            {
                continue;
            }

            if (ReferenceEquals(control.Content, target))
            {
                return IsInMultiParagraphField(blocks, i);
            }

            if (EnclosedByField(control.Content, target, depth + 1) is { } inner)
            {
                return inner || IsInMultiParagraphField(blocks, i);
            }
        }

        return null;
    }

    // True when a split of the paragraph at the offset would cut an inline content control in two: it has content on both sides of the cut. The start of a paragraph splits nothing.
    private bool CutsInlineControl(StoryRef story, Paragraph paragraph, int offset)
    {
        var map = Map(story, paragraph);
        var at = EditRules.Snap(map, Math.Max(0, offset));
        if (at == 0)
        {
            return false;
        }

        var (item, chars) = CutOf(map, ResolvePoint(map, at));
        var counted = 0;
        return Cuts(paragraph.Inlines, item, chars, ref counted);

        static bool Cuts(IEnumerable<Inline> inlines, int item, int chars, ref int counted)
        {
            foreach (var inline in inlines)
            {
                if (inline is Run run)
                {
                    counted += run.Content.Count;
                }
                else if (ParagraphMap.ChildrenOf(inline) is { } children)
                {
                    var first = counted;
                    if (Cuts(children, item, chars, ref counted))
                    {
                        return true;
                    }

                    if (inline is ContentControlInline && (first < item || (first == item && chars > 0)) && item < counted)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    // Whether a line break at the offset would stand in an inline content control that takes none: one of the kinds that hold one line of plain text, unless it is a text control of several lines.
    private bool TakesNoLineBreak(StoryRef story, Paragraph paragraph, int offset)
    {
        var map = Map(story, paragraph);
        return ResolvePoint(map, EditRules.Snap(map, Math.Max(0, offset))).Run is { } run && ControlsAround(paragraph.Inlines, run, 0) is { } controls
            && controls.Any(c => c.Properties.Children.Any(k => k.Name.Namespace == W && s_singleParagraphKinds.Contains(k.Name.LocalName))
                && !c.Properties.Children.Any(k => k.Name == W + "text" && IsOn(k.Attribute(W + "multiLine")?.Value)));
    }

    // The inline content controls around a run (through links, fields and tracked changes), or null when the run is not below these inlines.
    private static List<ContentControlInline>? ControlsAround(IEnumerable<Inline> inlines, Run run, int depth)
    {
        if (depth > 64)
        {
            return null;
        }

        foreach (var inline in inlines)
        {
            if (ReferenceEquals(inline, run))
            {
                return [];
            }

            if (ParagraphMap.ChildrenOf(inline) is { } children && ControlsAround(children, run, depth + 1) is { } found)
            {
                if (inline is ContentControlInline control)
                {
                    found.Add(control);
                }

                return found;
            }
        }

        return null;
    }

    // The paragraph that holds a page break, as Word makes it: no paragraph properties but the mark's formatting. The run has the direct formatting of the character before the break; the mark has that on top
    // of the run formatting of the paragraph's style, which the paragraph itself no longer names. In an empty paragraph the formatting of its mark stands for the text.
    private Paragraph BreakParagraph(Paragraph source, Run? before, bool empty)
    {
        var direct = before is not null ? DirectFormatting(before.Properties.Children)
            : empty && source.Properties.Get(W + "rPr") is { } mark ? DirectFormatting(mark.Elements())
            : [];
        var made = new Paragraph();
        var run = new Run();
        if (before is not null)
        {
            foreach (var child in direct)
            {
                run.Properties.Set(child.Name, new XElement(child));
            }
        }

        run.Content.Add(new BreakContent(BreakKind.Page));
        made.Inlines.Add(run);
        FormatMark(made, [.. StyleRunFormatting(source), .. direct]);
        return made;
    }

    // Run properties that are formatting: not the records of tracked changes.
    private static List<XElement> DirectFormatting(IEnumerable<XElement> properties) =>
        [.. properties.Where(e => !(e.Name.Namespace == W && e.Name.LocalName is "ins" or "del" or "moveFrom" or "moveTo" or "rPrChange"))];

    // The run formatting the paragraph's style gives, the styles it is based on included and the default paragraph style left out (a paragraph that names no style has that one anyway); the base comes first, so a later entry wins.
    private List<XElement> StyleRunFormatting(Paragraph paragraph)
    {
        var chain = new List<Style>();
        var id = paragraph.Properties.StyleId;
        while (id is not null && chain.Count < 32 && _document.Styles?.Find(id) is { IsDefault: false } style)
        {
            chain.Add(style);
            id = style.BasedOn;
        }

        chain.Reverse();
        return [.. chain.SelectMany(s => DirectFormatting(s.RunProperties.Children))];
    }

    // Writes run properties onto the paragraph mark: each replaces the one of its name and goes where the schema puts it; what the mark has besides them stays.
    private static void FormatMark(Paragraph paragraph, List<XElement> properties)
    {
        if (properties.Count == 0)
        {
            return;
        }

        var bag = new PropertyBag(PropertyKind.Run);
        if (paragraph.Properties.Get(W + "rPr") is { } mark)
        {
            foreach (var child in mark.Elements())
            {
                bag.AddLoaded(child);
            }
        }

        foreach (var child in properties)
        {
            bag.Set(child.Name, new XElement(child));
        }

        paragraph.Properties.Set(W + "rPr", new XElement(W + "rPr", bag.Children.Select(c => new XElement(c))));
    }
}
