using Raffica.Write.Model;

namespace Raffica.Write.Layout;

/// <summary>Text a deletion or a move away shows in the markup: laid out and drawn at <see cref="At"/> (an offset of the paragraph's projection, which has none of it) in <see cref="Format"/>, and in no text.</summary>
internal sealed record Ghost(int At, string Text, ResolvedRun Format);

/// <summary>What the markup adds to one paragraph: the ghosts (in the order they stand), and the format that shows the runs of an insertion.</summary>
internal sealed class MarkupInfo
{
    public List<Ghost> Ghosts { get; } = [];

    /// <summary>The runs inside an insertion or a move to, with the format that draws them in the author's colour and underlined.</summary>
    public Dictionary<Run, ResolvedRun> Inserted { get; } = new(ReferenceEqualityComparer.Instance);
}

/// <summary>
/// Reads the tracked changes of one paragraph for the markup view: <see cref="ParagraphProjection"/> stays what it is (insertions in, deletions out), the ghosts are laid next to it by the planner. A
/// paragraph without a revision costs one walk of its inlines and gives null.
/// </summary>
internal static class LayoutMarkup
{
    private const int MaxDepth = 64;

    private static readonly System.Xml.Linq.XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>The pilcrow of a deleted paragraph mark.</summary>
    internal const string Pilcrow = "¶";

    /// <summary>Everything the markup adds to <paramref name="paragraph"/>, or null when it has no revision the markup shows.</summary>
    public static MarkupInfo? Read(Paragraph paragraph, ParagraphProjection projection, LayoutProjectionHost host, ResolvedRun markFormat)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(host);
        var markRevision = DeletedMarkAuthor(paragraph);
        if (!HasChange(paragraph.Inlines, 0) && markRevision is null)
        {
            return null;
        }

        var info = new MarkupInfo();
        var walk = new Walk(projection, host, info);
        walk.Inlines(paragraph.Inlines, 0, null);
        walk.Finish();
        if (markRevision is { } author)
        {
            var color = AuthorColors.For(author);
            info.Ghosts.Add(new Ghost(projection.Text.Length, Pilcrow, markFormat with { Color = color, Underline = UnderlineKind.None, Strike = false, Hidden = false, ParagraphMarkOnly = false, Mark = RevisionMark.Ghost }));
        }

        return info.Ghosts.Count == 0 && info.Inserted.Count == 0 ? null : info;
    }

    /// <summary>The ghosts of <paramref name="paragraph"/> (deleted text and a deleted paragraph mark), at the projection offsets they stand at; empty without revisions.</summary>
    public static IReadOnlyList<Ghost> GhostsOf(Paragraph paragraph, ParagraphProjection projection, LayoutProjectionHost host, ResolvedRun markFormat) =>
        Read(paragraph, projection, host, markFormat)?.Ghosts ?? [];

    /// <summary>True when the paragraph holds a tracked change the markup shows: one around inlines (anywhere inside a link, a field or a content control) or a deleted paragraph mark.</summary>
    internal static bool HoldsMarkup(Paragraph paragraph) => HasChange(paragraph.Inlines, 0) || DeletedMarkAuthor(paragraph) is not null;

    private static bool HasChange(IEnumerable<Inline> inlines, int depth)
    {
        if (depth > MaxDepth)
        {
            return false;
        }

        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case TrackedChange:
                    return true;
                case Hyperlink link when HasChange(link.Inlines, depth + 1):
                case SimpleField field when HasChange(field.Inlines, depth + 1):
                case ContentControlInline control when HasChange(control.Inlines, depth + 1):
                    return true;
                default:
                    break;
            }
        }

        return false;
    }

    // The author of a deleted (or moved away) paragraph mark, empty when the file names none; null when the mark is not deleted.
    private static string? DeletedMarkAuthor(Paragraph paragraph)
    {
        foreach (var child in paragraph.Properties.Children)
        {
            if (child.Name != W + "rPr")
            {
                continue;
            }

            foreach (var mark in child.Elements())
            {
                if (mark.Name == W + "del" || mark.Name == W + "moveFrom")
                {
                    return (string?)mark.Attribute(W + "author") ?? string.Empty;
                }
            }
        }

        return null;
    }

    private sealed class Walk(ParagraphProjection projection, LayoutProjectionHost host, MarkupInfo info)
    {
        private readonly List<(string Text, ResolvedRun Format)> _pending = [];
        private Dictionary<Run, int>? _starts;

        public void Finish()
        {
            foreach (var (text, format) in _pending)
            {
                info.Ghosts.Add(new Ghost(projection.Text.Length, text, format));
            }

            _pending.Clear();
        }

        public void Inlines(IEnumerable<Inline> inlines, int depth, uint? inserted)
        {
            if (depth > MaxDepth)
            {
                return;
            }

            foreach (var inline in inlines)
            {
                switch (inline)
                {
                    case Run run:
                        Live(run, inserted);
                        break;
                    case Hyperlink link:
                        Inlines(link.Inlines, depth + 1, inserted);
                        break;
                    case SimpleField field:
                        Inlines(field.Inlines, depth + 1, inserted);
                        break;
                    case ContentControlInline control:
                        Inlines(control.Inlines, depth + 1, inserted);
                        break;
                    case TrackedChange { Kind: TrackedChangeKind.Insert or TrackedChangeKind.MoveTo } change:
                        Inlines(change.Inlines, depth + 1, AuthorColors.For(change.Info.Author));
                        break;
                    case TrackedChange change:
                        Gone(change.Inlines, AuthorColors.For(change.Info.Author), 0);
                        break;
                    default:
                        break;
                }
            }
        }

        // A run that is part of the accepted text: it ends the wait of the ghosts before it, and an insertion draws it in the author's colour.
        private void Live(Run run, uint? inserted)
        {
            if (inserted is { } color && !host.IsHidden(run))
            {
                info.Inserted[run] = host.Format(run) with { Color = color, Underline = UnderlineKind.Solid, Mark = RevisionMark.Inserted };
            }

            if (_pending.Count == 0)
            {
                return;
            }

            _starts ??= Starts();
            if (_starts.TryGetValue(run, out var start))
            {
                foreach (var (text, format) in _pending)
                {
                    info.Ghosts.Add(new Ghost(start, text, format));
                }

                _pending.Clear();
            }
        }

        private Dictionary<Run, int> Starts()
        {
            var starts = new Dictionary<Run, int>(ReferenceEqualityComparer.Instance);
            foreach (var piece in projection.Pieces)
            {
                if (piece.Run is { } run)
                {
                    starts.TryAdd(run, piece.Start);
                }
            }

            return starts;
        }

        // The text of a deletion, one ghost for each run that shows text (a hidden run stays hidden).
        private void Gone(IEnumerable<Inline> inlines, uint color, int depth)
        {
            if (depth > MaxDepth)
            {
                return;
            }

            foreach (var inline in inlines)
            {
                switch (inline)
                {
                    case Run run when !host.IsHidden(run):
                        var text = TextOf(run);
                        if (text.Length > 0)
                        {
                            _pending.Add((text, host.Format(run) with { Color = color, Underline = UnderlineKind.None, Strike = true, Hidden = false, ParagraphMarkOnly = false, Highlight = null, Mark = RevisionMark.Ghost }));
                        }

                        break;
                    case Hyperlink link:
                        Gone(link.Inlines, color, depth + 1);
                        break;
                    case SimpleField field:
                        Gone(field.Inlines, color, depth + 1);
                        break;
                    case ContentControlInline control:
                        Gone(control.Inlines, color, depth + 1);
                        break;
                    case TrackedChange change:
                        Gone(change.Inlines, color, depth + 1);
                        break;
                    default:
                        break;
                }
            }
        }

        private static string TextOf(Run run)
        {
            System.Text.StringBuilder? text = null;
            foreach (var content in run.Content)
            {
                var piece = content switch
                {
                    TextContent t => t.Text,
                    DeletedText d => d.Text,
                    TabContent => " ",
                    BreakContent => " ",
                    _ => null,
                };
                if (piece is not null)
                {
                    (text ??= new()).Append(piece);
                }
            }

            if (text is null)
            {
                return string.Empty;
            }

            for (var i = 0; i < text.Length; i++)
            {
                if (char.IsControl(text[i]))
                {
                    text[i] = ' ';
                }
            }

            return text.ToString();
        }
    }
}
