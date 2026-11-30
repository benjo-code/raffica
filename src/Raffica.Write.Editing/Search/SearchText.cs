using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// The searchable text of one paragraph: the text of its plain projection (the stored field results; hidden runs as the effective format says, never a layout host) with every mark, picture, placeholder and break
/// replaced by one separator (U+FFFC), and the way back from a character to its run content. What a hit needs to be replaceable is read on the first hit of the paragraph.
/// </summary>
internal sealed class SearchText
{
    private static readonly string s_separator = ParagraphProjection.ObjectChar.ToString();

    private readonly Paragraph _paragraph;
    private readonly ParagraphProjection _projection;
    private Dictionary<RunContent, Mark>? _marks;

    private SearchText(Paragraph paragraph, ParagraphProjection projection, string text, List<RunContent>? noteReferences)
    {
        _paragraph = paragraph;
        _projection = projection;
        Text = text;
        NoteReferences = noteReferences;
    }

    /// <summary>The string to search; its offsets are those of the plain projection.</summary>
    public string Text { get; }

    /// <summary>The footnote and endnote references that show in the paragraph, in order; null when there is none.</summary>
    public IReadOnlyList<RunContent>? NoteReferences { get; }

    public static SearchText Of(StoryRef story, Paragraph paragraph, IEffectiveFormat format)
    {
        var projection = ParagraphProjection.Build(paragraph, new Host(story, paragraph, format));
        char[]? separated = null;
        List<RunContent>? notes = null;
        foreach (var piece in projection.Pieces)
        {
            if (piece.Length == 0 || IsText(piece))
            {
                continue;
            }

            separated ??= projection.Text.ToCharArray();
            separated.AsSpan(piece.Start, piece.Length).Fill(ParagraphProjection.ObjectChar);
            if (piece.Content is FootnoteReference or EndnoteReference)
            {
                (notes ??= []).Add(piece.Content);
            }
        }

        return new SearchText(paragraph, projection, separated is null ? projection.Text : new string(separated), notes);
    }

    /// <summary>The hit of the characters [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>) of <see cref="Text"/>, none of them a separator.</summary>
    public SearchHit Hit(StoryRef story, int start, int length, bool inField, EditStamp stamp)
    {
        var first = _projection.PieceAt(start)!;
        var last = _projection.PieceAt(start + length - 1)!;
        var (from, to) = (first.Content!, last.Content!);
        var replaceable = false;
        if (!inField)
        {
            var marks = _marks ??= Marks.Of(_paragraph);
            var (head, tail) = (marks[from], marks[to]);
            replaceable = !head.Blocked && !tail.Blocked && head.Region == tail.Region;
        }

        return new SearchHit(story, _paragraph, from, start - first.Start + first.ContentOffset, to, start + length - last.Start + last.ContentOffset, replaceable, stamp);
    }

    // The pieces whose characters can be matched: text, a tab, and the text of a field result.
    private static bool IsText(ProjectionPiece piece) => piece is TextPiece or TabPiece || piece is AtomicPiece { Atomic: AtomicKind.FieldResult, Content: TextContent };

    private sealed class Host(StoryRef story, Paragraph paragraph, IEffectiveFormat format) : IProjectionHost
    {
        public string? FieldValue(string instruction) => null;

        // Every mark is one separator, also a note's own mark, which a host without a text leaves out.
        public string? NoteMarkText(RunContent reference) => s_separator;

        public bool IsHidden(Run run) => format.ForRun(story, paragraph, run).Hidden;

        // A comment reference shows nothing, so it does not end a word.
        public bool HasText(RunContent content) => content is not CommentReference;
    }

    /// <summary>A content's place: two contents of the same region have nothing between them that a replace must not remove or cross.</summary>
    private readonly record struct Mark(int Region, bool Blocked);

    // One walk over every inline of the paragraph, tracked deletions included: the region number rises at everything a replaced hit must not hold or cross.
    private sealed class Marks
    {
        private readonly Dictionary<RunContent, Mark> _found = new(ReferenceEqualityComparer.Instance);
        private int _region;
        private int _fields;
        private int _moved;

        public static Dictionary<RunContent, Mark> Of(Paragraph paragraph)
        {
            var marks = new Marks();
            marks.Walk(paragraph.Inlines, deleted: false);
            return marks._found;
        }

        private void Walk(IList<Inline> inlines, bool deleted)
        {
            for (var i = 0; i < inlines.Count; i++)
            {
                switch (inlines[i])
                {
                    case Run run:
                        Add(run, deleted);
                        break;
                    case SimpleField field:
                        _region++;
                        _fields++;
                        Walk(field.Inlines, deleted);
                        _fields--;
                        _region++;
                        break;
                    case TrackedChange { Kind: TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom } gone:
                        // It stays where it is when the text around it is replaced.
                        Walk(gone.Inlines, deleted: true);
                        break;
                    case TrackedChange change:
                        // Text moved here has its other half elsewhere: it is not replaced.
                        var moved = change.Kind == TrackedChangeKind.MoveTo ? 1 : 0;
                        _moved += moved;
                        Inside(change.Inlines, deleted);
                        _moved -= moved;
                        break;
                    case Hyperlink link:
                        Inside(link.Inlines, deleted);
                        break;
                    case ContentControlInline control:
                        Inside(control.Inlines, deleted);
                        break;
                    case UnknownInline unknown when unknown.Content.Element.Name.LocalName != "proofErr":
                        _region++;
                        break;
                    default:
                        break;
                }
            }
        }

        // A container: its edges bound a region, unless it is deleted and so not there.
        private void Inside(IList<Inline> inlines, bool deleted)
        {
            var edge = deleted ? 0 : 1;
            _region += edge;
            Walk(inlines, deleted);
            _region += edge;
        }

        private void Add(Run run, bool deleted)
        {
            for (var i = 0; i < run.Content.Count; i++)
            {
                var content = run.Content[i];
                var unknown = false;
                switch (content)
                {
                    case FieldChar mark:
                        _region++;
                        if (!deleted)
                        {
                            _fields = mark.Kind switch
                            {
                                FieldCharKind.Begin => _fields + 1,
                                FieldCharKind.End => Math.Max(0, _fields - 1),
                                _ => _fields,
                            };
                        }

                        continue;
                    case UnknownRunContent other:
                        // The cached page break of Word holds nothing.
                        unknown = other.Content.Element.Name.LocalName != "lastRenderedPageBreak";
                        break;
                    default:
                        break;
                }

                if (unknown)
                {
                    _region++;
                }

                if (!deleted)
                {
                    _found[content] = new Mark(_region, unknown || _fields > 0 || _moved > 0);
                }

                if (unknown)
                {
                    _region++;
                }
            }
        }
    }
}
