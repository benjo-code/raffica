using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Layout;

/// <summary>
/// Makes a <see cref="BlockPlan"/> of each body block, in document order (list numbers depend on that order). Paragraphs become
/// paragraph plans; a table or an element the layout cannot draw becomes a placeholder until its own task replaces it. This is where
/// a table (Task 10) plugs in: return its plan from <see cref="Plan"/>.
/// </summary>
internal sealed class BlockPlanner
{
    internal const float PlaceholderHeight = 24f;
    private const float MaximumBoxSize = 2000f;
    private const float EmuPerPoint = 12700f;

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static readonly HashSet<string> s_invisibleBlocks = new(StringComparer.Ordinal)
    {
        "bookmarkStart", "bookmarkEnd", "commentRangeStart", "commentRangeEnd", "permStart", "permEnd", "proofErr",
        "moveFromRangeStart", "moveFromRangeEnd", "moveToRangeStart", "moveToRangeEnd", "sectPr",
    };

    private readonly StyleResolver _styles;
    private readonly NumberingCounter _numbering;
    private readonly ParagraphLayouter _layouter;
    private readonly float _defaultTabStop;
    private readonly bool _expandShiftReturn;
    private readonly bool _autoHyphenation;
    private readonly Dictionary<Block, PlanEntry> _plans = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ResolvedParagraph, ResolvedRun> _markRuns = new(ReferenceEqualityComparer.Instance);
    private readonly ImageProbe _probe;
    private readonly bool _flowMode;
    private bool _placeable;
    private bool _planningBox;
    private List<NoteMark>? _marks;
    private List<FloatSpec>? _floats;
    private List<InlineBox>? _flowBoxes;
    private Paragraph? _current;

    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";

    public BlockPlanner(StyleResolver styles, NumberingCounter numbering, ParagraphLayouter layouter, DocumentSettings? settings, ImageProbe? probe = null, bool flowMode = false)
    {
        _probe = probe ?? new ImageProbe(null);
        _flowMode = flowMode;
        _styles = styles;
        _numbering = numbering;
        _layouter = layouter;
        _autoHyphenation = styles.AutoHyphenation;
        _defaultTabStop = 36f;
        _expandShiftReturn = true;
        TableTextAtIndent = true;
        if (settings is not null)
        {
            var tab = (string?)settings.Properties.Get(W + "defaultTabStop")?.Attribute(W + "val");
            if (double.TryParse(tab, NumberStyles.Float, CultureInfo.InvariantCulture, out var twips) && twips >= 20)
            {
                _defaultTabStop = (float)(twips / 20.0);
            }

            var compat = settings.Properties.Get(W + "compat");
            _expandShiftReturn = compat?.Element(W + "doNotExpandShiftReturn") is null;
            var mode = compat?.Elements(W + "compatSetting").FirstOrDefault(e => (string?)e.Attribute(W + "name") == "compatibilityMode");
            TableTextAtIndent = !int.TryParse((string?)mode?.Attribute(W + "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) || level < 15;
        }
    }

    /// <summary>
    /// The lock of the layout this planner serves, when it serves one: planning, the plan cache and the list counters have no lock of their own and
    /// are used under that one only. Debug builds assert it in <see cref="PlanFor"/>, <see cref="Forget"/>, <see cref="Retain"/>, <see cref="RebaseAll"/>,
    /// <see cref="CurrentState"/> and <see cref="RestoreState"/>. Null (no check) for a planner used on its own, as the tests do.
    /// </summary>
    internal object? Gate { get; set; }

    /// <summary>The blocks of the body, for the identity of a picture the object map keeps; set only on the planner of the body (a planner of a header, footer or note and one used on its own make no picture boxes).</summary>
    internal Func<IList<Block>?>? BodyBlocks { get; set; }

    [System.Diagnostics.Conditional("DEBUG")]
    private void AssertGate() => System.Diagnostics.Debug.Assert(Gate is null || Monitor.IsEntered(Gate), "The plan cache and the counters are used under the layout gate only.");

    /// <summary>The height of the text area of the section being filled: an inline picture taller than this is shrunk to it (aspect kept). Set by the page filler.</summary>
    internal float TextAreaHeight { get; set; } = float.MaxValue;

    /// <summary>The story the planner reads (<see cref="ImageRef"/> says how it qualifies picture ids): the body unless a header, footer or note planner sets it.</summary>
    internal string StoryKey { get; set; } = ImageRef.DocumentStory;

    /// <summary>
    /// The story of the model the planner reads, for the text lines of its paragraphs: the body unless a header, footer or note planner sets
    /// it (a header or footer: the document's relationship id; a footnote: its id; an endnote: <c>endnote:</c> and its id).
    /// </summary>
    internal StoryRef Story { get; set; } = StoryRef.Body;

    /// <summary>
    /// True for the planner of the body in the page view, outside table cells: only there does the page filler place floating objects. A
    /// planner that cannot place them (headers, footers, notes) shows each as an inline box of its size, as the writing view does, so
    /// nothing is lost; the table planner switches it off for the cells of a table.
    /// </summary>
    internal bool CanPlaceFloats { get; set; } = true;

    /// <summary>The styles of the document: the one resolver every planner of a layout shares.</summary>
    internal StyleResolver Styles => _styles;

    /// <summary>True when the table border sits one cell margin left of the indent (a document in a compatibility mode below 15 aligns the text of the first cell, not its border).</summary>
    internal bool TableTextAtIndent { get; }

    /// <summary>
    /// The preedit of an input method composition of the layout this planner serves, when it serves one: the paragraph it stands in is planned with the
    /// preedit text laid out inside it (see <see cref="PreeditState"/>). Null for a planner used on its own. Read under the layout's gate.
    /// </summary>
    internal PreeditSlot? Preedit { get; set; }

    /// <summary>Whether tracked changes are shown as markup: ghost text for deletions, insertions in the author's colour (see <see cref="LayoutMarkup"/>). Off, a paragraph is planned as the accepted text.</summary>
    internal bool Markup { get; init; }

    /// <summary>What the stories planned next are planned for (fields, note references); the default evaluates nothing and numbers nothing.</summary>
    internal PlanContext Context { get; set; } = new();

    /// <summary>True for a block that takes no room (a bookmark mark at block level).</summary>
    internal static bool TakesNoRoom(Block block) =>
        block is UnknownBlock unknown && s_invisibleBlocks.Contains(unknown.Content.Element.Name.LocalName);

    /// <summary>The flows of a header, footer or note: its blocks laid out at <paramref name="width"/>, in order. Never throws on content.</summary>
    internal List<IBlockFlow> PlanStory(IList<Block> blocks, float width)
    {
        var flows = new List<IBlockFlow>();
        foreach (var flat in FlatBlocks.From(blocks, -1))
        {
            if (Plan(flat) is { } plan)
            {
                flows.Add(plan.Layout(width));
            }
        }

        return flows;
    }

    /// <summary>The plan of a block, or null for a block that takes no room (a bookmark mark at block level). Not cached: headers, footers and notes plan through this.</summary>
    public BlockPlan? Plan(FlatBlock flat) => PlanBlock(flat, null, 0);

    /// <summary>How many plans <see cref="PlanFor"/> has made (a cache hit makes none): a test seam.</summary>
    internal int PlansMade { get; private set; }

    /// <summary>The numbering counters, for snapshots.</summary>
    internal NumberingCounter Numbering => _numbering;

    /// <summary>
    /// The plan of a body block, kept by block reference: a block inserted or removed elsewhere shifts no entry. Planning a block advances
    /// the list counters and registers its notes, so an entry also keeps the numbering and note state before and after the block was planned.
    /// A block that touched neither (almost every one) is valid whatever the state is. A block that did is valid only while the state now
    /// has the same numbers and the same endnote references it had then (the list it restores holds them); a hit then restores the state after it (as planning it again would leave it), a miss plans it again.
    /// So a resume point needs only the state restored at it, never a list of the blocks whose numbers changed. The index of the plan is made
    /// current from <paramref name="flat"/> on every call. Runs under the layout gate only (planning, the counters and this cache have no lock).
    /// </summary>
    internal BlockPlan? PlanFor(FlatBlock flat)
    {
        AssertGate();
        var notes = Context.Notes;
        var numbers = _numbering.Snapshot();
        var counts = notes?.Snapshot();
        if (_plans.TryGetValue(flat.Block, out var known))
        {
            if (known.IsStateless)
            {
                known.Plan?.Rebase(flat.BodyIndex);
                return known.Plan;
            }

            if (known.NumbersBefore.SameAs(numbers) && (known.NotesBefore?.SameAs(counts) ?? counts is null))
            {
                _numbering.Restore(known.NumbersAfter);
                if (known.NotesAfter is { } after)
                {
                    notes?.Restore(after);
                }

                known.Plan?.Rebase(flat.BodyIndex);
                return known.Plan;
            }
        }

        var plan = Plan(flat);
        PlansMade++;
        _plans[flat.Block] = new PlanEntry(plan, numbers, _numbering.Snapshot(), counts, notes?.Snapshot());
        return plan;
    }

    /// <summary>True when <see cref="PlanFor"/> would find an entry (it may still plan again when the block has numbers that depend on the state).</summary>
    internal bool HasPlan(Block block) => _plans.ContainsKey(block);

    /// <summary>
    /// False only for a block whose plan is on record and does not keep with the next block (a paragraph without <c>keepNext</c>, a table, a
    /// placeholder): the filler looks ahead of a block only through such a request. A block without an entry, or one that takes no room, may.
    /// </summary>
    internal bool MayKeepWithNext(Block block) =>
        !_plans.TryGetValue(block, out var entry) || entry.Plan is null || (entry.Plan is ParagraphPlan paragraph && paragraph.Input.Paragraph.KeepNext);

    /// <summary>How many entries the cache holds.</summary>
    internal int CachedPlans => _plans.Count;

    /// <summary>The numbering and note state now.</summary>
    internal (NumberingState Numbers, NoteState? Notes) CurrentState()
    {
        AssertGate();
        return (_numbering.Snapshot(), Context.Notes?.Snapshot());
    }

    /// <summary>Makes the list counters and the note numbers what they were when <see cref="CurrentState"/> returned these.</summary>
    internal void RestoreState(NumberingState numbers, NoteState? notes)
    {
        AssertGate();
        _numbering.Restore(numbers);
        if (notes is not null)
        {
            Context.Notes?.Restore(notes);
        }
    }

    /// <summary>
    /// Drops the plan of a block (it was edited or removed): the entry and every reference it held go. The endnote references a forgotten
    /// block registered stay in the note planner until a <see cref="RestoreState"/> to an earlier state (the resume of the page filler)
    /// drops them; an endnote list is only complete after the blocks have been planned again. Layout gate only.
    /// </summary>
    internal void Forget(Block block)
    {
        AssertGate();
        _plans.Remove(block);
    }

    /// <summary>
    /// Drops every plan whose block is not in <paramref name="live"/>, so removed blocks can be collected. It walks the whole cache, so it
    /// is not for every keystroke: the editing layout calls it only when the cache has grown well past the document. Layout gate only.
    /// </summary>
    internal void Retain(IReadOnlyList<FlatBlock> live)
    {
        AssertGate();
        var keep = new HashSet<Block>(live.Count, ReferenceEqualityComparer.Instance);
        foreach (var flat in live)
        {
            keep.Add(flat.Block);
        }

        List<Block>? gone = null;
        foreach (var block in _plans.Keys)
        {
            if (!keep.Contains(block))
            {
                (gone ??= []).Add(block);
            }
        }

        if (gone is not null)
        {
            foreach (var block in gone)
            {
                _plans.Remove(block);
            }
        }
    }

    /// <summary>
    /// Moves every cached plan of a block in <paramref name="live"/> to the body index the list now gives it (blocks were inserted or removed
    /// before it). A plan that is not asked for again would keep its old index, and so would the flows a page start has saved. Layout gate only.
    /// </summary>
    internal void RebaseAll(IReadOnlyList<FlatBlock> live)
    {
        AssertGate();
        foreach (var flat in live)
        {
            if (_plans.TryGetValue(flat.Block, out var entry))
            {
                entry.Plan?.Rebase(flat.BodyIndex);
            }
        }
    }

    /// <summary>A plan with the state of the numbering and the notes before and after it was planned (the same objects when it touched neither).</summary>
    private sealed record PlanEntry(BlockPlan? Plan, NumberingState NumbersBefore, NumberingState NumbersAfter, NoteState? NotesBefore, NoteState? NotesAfter)
    {
        public bool IsStateless => ReferenceEquals(NumbersBefore, NumbersAfter) && ReferenceEquals(NotesBefore, NotesAfter);
    }

    /// <summary>The plan of a block of the body (<paramref name="cell"/> null) or of a table cell, where the paragraph properties of the table style apply.</summary>
    internal BlockPlan? PlanBlock(FlatBlock flat, ResolvedCellFormat? cell, int depth)
    {
        switch (flat.Block)
        {
            case Paragraph paragraph:
                return new ParagraphPlan(flat.BodyIndex, Input(paragraph, cell), _layouter);
            case Table table when depth < TableLimits.MaximumDepth:
                return TableReader.Read(this, table, flat.BodyIndex, depth);
            case var block when TakesNoRoom(block):
                return null;
            default:
                // An element the layout cannot draw: a marked box, the model keeps the content.
                return new PlaceholderPlan(flat.BodyIndex, PlaceholderHeight);
        }
    }

    private ParagraphInput Input(Paragraph paragraph, ResolvedCellFormat? cell)
    {
        var resolved = _styles.ForParagraph(paragraph, cell);
        var label = _numbering.Next(resolved);
        var items = new List<ParagraphItem>();
        var text = new StringBuilder();
        ResolvedRun? textRun = null;
        _marks = null;
        _floats = null;
        _flowBoxes = null;
        _placeable = CanPlaceFloats && cell is null && !_planningBox && !_flowMode;
        var host = new LayoutProjectionHost(_styles, Context, resolved);
        var projection = ParagraphProjection.Build(paragraph, host);
        _current = paragraph;
        var map = new OffsetMap.Builder();
        var preedit = Preedit?.Current is { } current && !_planningBox && ReferenceEquals(current.Paragraph, paragraph) && current.Story == Story ? current : null;
        var markup = Markup && !_planningBox ? LayoutMarkup.Read(paragraph, projection, host, MarkRun(resolved)) : null;
        AddPieces(projection, host, resolved, items, text, ref textRun, map, Insertions(markup, preedit), markup?.Inserted);
        Flush(items, text, ref textRun);
        IReadOnlyList<NoteMark>? marks = _marks;
        var floats = _floats;
        if (_flowBoxes is { Count: > 0 } lead)
        {
            // The writing view does not wrap text around objects: each one is a block of its own above the paragraph (a line of its own, then the text).
            var front = new List<ParagraphItem>(lead.Count * 2);
            foreach (var box in lead)
            {
                front.Add(box);
                if (items.Count > 0 || lead.Count > 1)
                {
                    front.Add(new BreakItem(BreakKind.Line));
                }
            }

            items.InsertRange(0, front);
            map.Lead(front.Count);
            marks = marks?.Select(m => m with { ItemIndex = m.ItemIndex + front.Count }).ToList();
        }

        var input = new ParagraphInput(resolved, items, MarkRun(resolved), label)
        {
            DefaultTabStop = _defaultTabStop,
            ExpandShiftReturn = _expandShiftReturn,
            AutoHyphenation = _autoHyphenation,
            NoteMarks = marks,
            Floats = floats,
            Projection = projection,
            Host = host,
            ProjectionMap = map.Build(),
            Source = _planningBox ? null : new ParagraphSource(Story, paragraph, cell),
        };

        // The paragraphs of a text box are planned after the paragraph that holds it: planning one is not re-entrant.
        if (floats is not null)
        {
            _planningBox = true;
            try
            {
                foreach (var spec in floats)
                {
                    if (spec is { Kind: FloatKind.TextBox, Content: { } content })
                    {
                        spec.Plans = [.. content.Select(p => new ParagraphPlan(-1, Input(p, null), _layouter))];
                    }
                }
            }
            finally
            {
                _planningBox = false;
            }
        }

        return input;
    }

    // A floating object read from a drawing: kept for the page layout when this paragraph is placed by the page filler; otherwise (writing view,
    // header, footer, note, table cell, text box) made an inline box above the paragraph, a picture or a marked box of its size, so nothing vanishes.
    private void AddFloat(FloatSpec? spec, List<ParagraphItem> items)
    {
        if (spec is null)
        {
            return;
        }

        if (!_placeable)
        {
            var cap = Math.Min(1f, MaximumBoxSize / Math.Max(spec.Width, spec.Height));
            var width = spec.Width * cap;
            var height = spec.Height * cap;
            var drawn = spec.Kind == FloatKind.Image;
            (_flowBoxes ??= []).Add(new InlineBox(width, height, drawn ? spec.Image : null) { Anchor = drawn ? spec.Anchor : null });
            return;
        }

        (_floats ??= []).Add(spec.WithItemIndex(items.Count));
    }

    private ResolvedRun MarkRun(ResolvedParagraph resolved)
    {
        if (resolved.MarkRunProperties is not null)
        {
            return _styles.ForParagraphMark(resolved);
        }

        if (!_markRuns.TryGetValue(resolved, out var run))
        {
            run = _styles.ForParagraphMark(resolved);
            _markRuns[resolved] = run;
        }

        return run;
    }

    private static void Flush(List<ParagraphItem> items, StringBuilder text, ref ResolvedRun? run)
    {
        if (text.Length > 0 && run is not null)
        {
            items.Add(new TextSpan(text.ToString(), run));
        }

        text.Clear();
        run = null;
    }

    // The text the layout shows that is not in the projection, in the order it stands: the ghosts of the markup, and the preedit of an input method composition (after the ghosts at its offset).
    private static List<Insertion>? Insertions(MarkupInfo? markup, PreeditState? preedit)
    {
        if (markup is not { Ghosts.Count: > 0 } && preedit is null)
        {
            return null;
        }

        var list = new List<Insertion>();
        if (markup is not null)
        {
            // Ghosts of equal offsets keep the order they were read in.
            foreach (var ghost in markup.Ghosts.OrderBy(g => g.At))
            {
                list.Add(new Insertion(ghost.At, ghost.Text, ghost.Format));
            }
        }

        if (preedit is not null)
        {
            var at = preedit.At;
            var index = list.FindLastIndex(i => i.At <= at) + 1;
            list.Insert(index, new Insertion(at, preedit.Text, null));
        }

        return list;
    }

    // Text laid out but not in the projection: a ghost (own format) or the preedit (no format: underlined, in the format of the text around it).
    private sealed record Insertion(int At, string Text, ResolvedRun? Format);

    // Turns the pieces of the projection into items: the projection decides what is visible and what a field shows, this decides how it is drawn. The insertions (ghosts of the markup and the
    // preedit of an input method composition) are put in as spans of their own before the piece that starts at their offset, in the middle of a text piece (which is cut there), or after the last
    // piece; the map describes them as layout characters without projection text. The runs of an insertion of the markup are drawn in the author's colour.
    private void AddPieces(ParagraphProjection projection, LayoutProjectionHost host, ResolvedParagraph owner, List<ParagraphItem> items, StringBuilder text, ref ResolvedRun? textRun, OffsetMap.Builder map, List<Insertion>? insertions, Dictionary<Run, ResolvedRun>? inserted)
    {
        var counted = 0;
        var itemLength = 0;
        var next = 0;
        ResolvedRun? last = null;
        foreach (var piece in projection.Pieces)
        {
            var format = piece.Run is { } run ? (inserted is not null && inserted.TryGetValue(run, out var drawn) ? drawn : host.Format(run)) : FieldFormat(owner);
            while (insertions is not null && next < insertions.Count && insertions[next].At <= piece.Start)
            {
                Put(insertions[next++], last ?? format, items, text, ref textRun, map, ref itemLength, ref counted);
            }

            if (insertions is not null && next < insertions.Count && piece is TextPiece { Length: > 0 } inside && insertions[next].At < inside.End)
            {
                // The insertions stand inside this text: the text before each, the insertion, and at the end the text after the last.
                var from = inside.Start;
                while (next < insertions.Count && insertions[next].At < inside.End)
                {
                    var cut = insertions[next].At - from;
                    Append(projection.Text.Substring(from, cut), format, items, text, ref textRun);
                    Settle(map, items, text, textRun, ref itemLength, ref counted, from, cut);
                    Put(insertions[next++], format, items, text, ref textRun, map, ref itemLength, ref counted);
                    from += cut;
                }

                Append(projection.Text.Substring(from, inside.End - from), format, items, text, ref textRun);
                Settle(map, items, text, textRun, ref itemLength, ref counted, from, inside.End - from);
                last = format;
                continue;
            }

            switch (piece)
            {
                case TextPiece or TabPiece:
                    Append(PieceText(piece, projection.Text, format), format, items, text, ref textRun);
                    break;
                case BreakPiece b:
                    Flush(items, text, ref textRun);
                    items.Add(new BreakItem(b.Break switch
                    {
                        Model.BreakKind.Page => BreakKind.Page,
                        Model.BreakKind.Column => BreakKind.Column,
                        _ => BreakKind.Line,
                    }));
                    break;
                case AtomicPiece atomic:
                    AddAtomic(atomic, projection, host, format, items, text, ref textRun);
                    break;
                default:
                    break;
            }

            Settle(map, items, text, textRun, ref itemLength, ref counted, piece.Start, piece.Length);
            last = format;
        }

        while (insertions is not null && next < insertions.Count)
        {
            Put(insertions[next++], last ?? FieldFormat(owner), items, text, ref textRun, map, ref itemLength, ref counted);
        }
    }

    // What the layouter will count of everything added so far: the items made (a hidden span has no length, a box or break one) and the text not yet flushed.
    private static void Settle(OffsetMap.Builder map, List<ParagraphItem> items, StringBuilder text, ResolvedRun? textRun, ref int itemLength, ref int counted, int start, int length)
    {
        itemLength += ParagraphPlan.LayoutLength(items, counted, items.Count);
        counted = items.Count;
        var total = itemLength + (textRun is { Hidden: false } ? text.Length : 0);
        map.Add(start, length, total - map.LayoutLength);
    }

    private static void Put(Insertion insertion, ResolvedRun around, List<ParagraphItem> items, StringBuilder text, ref ResolvedRun? textRun, OffsetMap.Builder map, ref int itemLength, ref int counted)
    {
        Flush(items, text, ref textRun);
        itemLength += ParagraphPlan.LayoutLength(items, counted, items.Count);
        items.Add(new TextSpan(insertion.Text, insertion.Format ?? (around with { Underline = UnderlineKind.Solid, Hidden = false, ParagraphMarkOnly = false })));
        itemLength += insertion.Text.Length;
        counted = items.Count;
        if (insertion.Format is null)
        {
            map.AddTransient(insertion.At, insertion.Text.Length);
        }
        else
        {
            map.AddGhost(insertion.At, insertion.Text.Length);
        }
    }

    private void AddAtomic(AtomicPiece piece, ParagraphProjection projection, LayoutProjectionHost host, ResolvedRun format, List<ParagraphItem> items, StringBuilder text, ref ResolvedRun? textRun)
    {
        switch (piece.Atomic)
        {
            case AtomicKind.FieldResult:
                Append(PieceText(piece, projection.Text, format), format, items, text, ref textRun);
                break;
            case AtomicKind.NoteReference when piece.Content is FootnoteReference or EndnoteReference:
                if (host.RegisteredNote(piece.Content) is { } mark)
                {
                    Flush(items, text, ref textRun);
                    items.Add(new TextSpan(mark.Text, format with { VerticalAlignment = RunVerticalAlignment.Superscript }));
                    if (piece.Content is FootnoteReference)
                    {
                        (_marks ??= []).Add(new NoteMark(items.Count - 1, mark));
                    }
                }

                break;
            case AtomicKind.NoteReference:
                if (Context.NoteMark is { } own)
                {
                    Flush(items, text, ref textRun);
                    items.Add(new TextSpan(own, format with { VerticalAlignment = RunVerticalAlignment.Superscript }));
                }

                break;
            case AtomicKind.Picture when piece.Content is Picture picture:
                Flush(items, text, ref textRun);
                var anchor = AnchorOf(picture, piece.Run);
                if (picture.Inline)
                {
                    items.Add(Box(picture, format, anchor));
                }
                else
                {
                    AddFloat(FloatReader.FromDrawing(picture.Raw, _probe, StoryKey)?.WithAnchor(anchor), items);
                }

                break;
            case AtomicKind.Placeholder when piece.Content is UnknownRunContent unknown:
                AddObject(unknown.Content.Element, format, items, text, ref textRun);
                break;
            default:
                break;
        }
    }

    // The text of a piece. A hidden piece has no length in the projection; its span is kept (the layouter ignores its text), so the items stay as they were.
    private static string PieceText(ProjectionPiece piece, string projected, ResolvedRun format)
    {
        if (piece.Length > 0)
        {
            return projected.Substring(piece.Start, piece.Length);
        }

        if (!format.Hidden)
        {
            return "";
        }

        return piece switch
        {
            TabPiece => "\t",
            _ when piece.Content is TextContent t => t.Text,
            _ when piece.Content is UnknownRunContent => "‑",
            _ => "\u200B",
        };
    }

    // A simple field without a run is drawn in the format of the paragraph mark.
    private ResolvedRun FieldFormat(ResolvedParagraph owner) => MarkRun(owner) with { ParagraphMarkOnly = false };

    private void AddObject(XElement element, ResolvedRun format, List<ParagraphItem> items, StringBuilder text, ref ResolvedRun? textRun)
    {
        Flush(items, text, ref textRun);
        switch (element.Name.LocalName)
        {
            case "AlternateContent" or "pict":
                var spec = element.Name.LocalName == "pict" ? FloatReader.FromVml(element, _probe, StoryKey) : FloatReader.FromAlternate(element, _probe, StoryKey);
                if (spec is null)
                {
                    items.Add(InlineBox.Placeholder(format));
                }
                else
                {
                    AddFloat(spec, items);
                }

                break;
            default:
                items.Add(InlineBox.Placeholder(format));
                break;
        }
    }

    private static void Append(string value, ResolvedRun format, List<ParagraphItem> items, StringBuilder text, ref ResolvedRun? textRun)
    {
        if (value.Length == 0)
        {
            return;
        }

        if (textRun is not null && !ReferenceEquals(textRun, format) && !textRun.Equals(format))
        {
            Flush(items, text, ref textRun);
        }

        textRun ??= format;
        text.Append(value);
    }

    // What the object map needs of a picture of the body: where it is in the model. Only a plain picture (pic:pic) of the body's own paragraphs has one: not a shape,
    // a text box or a chart, not a picture in a text box, header, footer or note.
    private PictureAnchor? AnchorOf(Picture picture, Run? run)
    {
        if (_planningBox || BodyBlocks is null || Story.Kind != StoryKind.Body || _current is null || run is null)
        {
            return null;
        }

        var container = picture.Raw.Element(Wp + "inline") ?? picture.Raw.Element(Wp + "anchor");
        var pic = container?.Element(A + "graphic")?.Element(A + "graphicData")?.Element(Pic + "pic");
        if (pic is null)
        {
            return null;
        }

        var rotation = (string?)pic.Element(Pic + "spPr")?.Element(A + "xfrm")?.Attribute("rot");
        return new PictureAnchor(Story, _current, run, picture, !picture.Inline, rotation is null or "0", BodyBlocks);
    }

    private InlineBox Box(Picture picture, ResolvedRun format, PictureAnchor? anchor)
    {
        var width = picture.WidthEmu / EmuPerPoint;
        var height = picture.HeightEmu / EmuPerPoint;
        if (picture.EmbedRelationshipId is not { } id)
        {
            var cap = width >= 1f && height >= 1f ? Math.Min(1f, MaximumBoxSize / Math.Max(width, height)) : 0f;
            return cap > 0f ? new InlineBox(width * cap, height * cap, null) : InlineBox.Placeholder(format);
        }

        // Only the header of the picture is read, and only to see whether it can be drawn and, when the file states no size, how big it is.
        id = ImageRef.Qualify(StoryKey, id);
        var info = _probe.Info(id);
        if (info is { Width: > 0, Height: > 0 } px && (width < 1f || height < 1f))
        {
            width = px.Width * 0.75f;
            height = px.Height * 0.75f;
        }

        if (width < 1f || height < 1f)
        {
            return InlineBox.Placeholder(format);
        }

        var limit = Math.Min(1f, MaximumBoxSize / Math.Max(width, height));
        width *= limit;
        height *= limit;
        if (height > TextAreaHeight)
        {
            // Taller than the text area: shrunk to it, aspect ratio kept (the width is scaled to the line width when the paragraph is laid out).
            width *= TextAreaHeight / height;
            height = TextAreaHeight;
        }

        return new InlineBox(width, height, info is null ? null : new ImageRef(id)) { Anchor = info is null ? null : anchor };
    }
}

/// <summary>A block the layout cannot draw yet: a marked box of fixed height.</summary>
internal sealed class PlaceholderPlan : BlockPlan
{
    private readonly float _height;

    public PlaceholderPlan(int bodyIndex, float height)
        : base(bodyIndex)
    {
        _height = height;
    }

    protected override IBlockFlow Make(float width) => new PlaceholderFlow(this, width, _height);
}

/// <summary>The flow of a placeholder: one unsplittable box as wide as the column.</summary>
internal sealed class PlaceholderFlow : IBlockFlow
{
    private const float After = 8f;

    private readonly PlaceholderPlan _plan;
    private readonly float _width;

    public PlaceholderFlow(PlaceholderPlan plan, float width, float height)
    {
        _plan = plan;
        _width = width;
        Height = height;
    }

    public int BodyIndex => _plan.BodyIndex;

    public bool IsFirstPiece => true;

    public float Height { get; }

    public float SpaceBefore => 0f;

    public float SpaceAfter => After;

    public bool KeepNext => false;

    public bool PageBreakBefore => false;

    public string? ContextualGroup => null;

    public float MinimumHead => Height;

    public BreakKind? EndBreak => null;

    public IReadOnlyList<NoteRef> Notes => [];

    public IBlockFlow? AfterBreak(float width) => null;

    public FlowSplit Split(float available, bool mustProgress) =>
        Height <= available || mustProgress ? new FlowSplit(this, null) : new FlowSplit(null, this);

    public void Emit(PageBuilder page, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(page);
        page.Add(new PlaceholderItem(x, y, _width, Height));
    }
}
