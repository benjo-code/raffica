using System.Globalization;
using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>Who a new comment is from: the name and initials Word writes as <c>w:author</c> and <c>w:initials</c>.</summary>
public sealed record CommentAuthor(string Name, string Initials);

/// <summary>
/// What the comment operations make and look for in the model: the ids, the date, the styles Word's comments use (found by their built-in <b>name</b>, never by id: the ids are localized), the comment itself, a copy of a comment
/// for a change, and where the markers and reference runs of every comment lie. Nothing here records history.
/// </summary>
internal static class CommentOperations
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    /// <summary>
    /// The one gatherer of comment ids: one above the highest id of the comments and of every range marker and reference the document holds in any story, in the content the model keeps and in drawings (a marker whose comment is gone
    /// must not come to mean a new comment); 0 for none. Null when the ids are used up.
    /// </summary>
    public static int? NextId(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var highest = -1L;
        foreach (var comment in document.Comments?.Comments ?? [])
        {
            highest = Math.Max(highest, comment.Id);
        }

        foreach (var id in BookmarkOperations.CommentMarkerIds(document))
        {
            highest = Math.Max(highest, id);
        }

        return highest >= int.MaxValue ? null : (int)(highest + 1);
    }

    /// <summary>The <c>w:date</c> Word writes: the local wall-clock time to the minute with a <c>Z</c> (the true UTC stands only in a part Write does not write).</summary>
    public static string DateOf(TimeProvider time) =>
        time.GetLocalNow().ToString("yyyy-MM-dd'T'HH:mm':00Z'", CultureInfo.InvariantCulture);

    /// <summary>The ids of the styles of a comment: the character style of the reference marks and the paragraph style of the text; null for one the document has no style sheet for.</summary>
    public readonly record struct StyleIds(string? Reference, string? Text);

    /// <summary>
    /// The styles <c>annotation reference</c> (character) and <c>annotation text</c> (paragraph) as the document has them, found by name; one that is missing is added to the style sheet with Word's definition (<c>Docs/write-word-check.md</c>, "Comments")
    /// under an id no style has, and returned as the companions of a style change (the history swaps them, the layout starts over). No style sheet: no styles, and the comment is made without them.
    /// </summary>
    public static (StyleChange? Change, StyleIds Ids) EnsureStyles(WordDocument document)
    {
        var sheet = document.Styles;
        if (sheet is null)
        {
            return (null, default);
        }

        var made = new List<StyleChange>();
        var reference = FindByName(sheet, "annotation reference", "character");
        if (reference is null)
        {
            var parent = sheet.Styles.FirstOrDefault(s => s.Type == "character" && s.IsDefault)?.Id ?? (sheet.Find("DefaultParagraphFont") is null ? null : "DefaultParagraphFont");
            reference = new Style { Id = FreeId(sheet, "CommentReference"), Type = "character", Name = "annotation reference", BasedOn = parent };
            reference.RunProperties.Set(W + "sz", new XElement(W + "sz", new XAttribute(W + "val", "16")));
            reference.RunProperties.Set(W + "szCs", new XElement(W + "szCs", new XAttribute(W + "val", "16")));
            Priority(reference);
            sheet.Styles.Add(reference);
            made.Add(new StyleChange(reference.Clone(), reference.Clone()));
        }

        var text = FindByName(sheet, "annotation text", "paragraph");
        if (text is null)
        {
            var parent = sheet.Styles.FirstOrDefault(s => (s.Type ?? "paragraph") == "paragraph" && s.IsDefault)?.Id ?? (sheet.Find("Normal") is null ? null : "Normal");
            text = new Style { Id = FreeId(sheet, "CommentText"), Type = "paragraph", Name = "annotation text", BasedOn = parent };
            text.ParagraphProperties.Set(W + "spacing", new XElement(W + "spacing", new XAttribute(W + "line", "240"), new XAttribute(W + "lineRule", "auto")));
            text.RunProperties.Set(W + "sz", new XElement(W + "sz", new XAttribute(W + "val", "20")));
            text.RunProperties.Set(W + "szCs", new XElement(W + "szCs", new XAttribute(W + "val", "20")));
            Priority(text);
            sheet.Styles.Add(text);
            made.Add(new StyleChange(text.Clone(), text.Clone()));
        }

        return (made.Count == 0 ? null : made[0] with { Companions = [.. made.Skip(1)] }, new StyleIds(reference.Id, text.Id));
    }

    /// <summary>The ids of the comment styles the document has, without adding any.</summary>
    public static StyleIds FindStyles(WordDocument document) => document.Styles is { } sheet
        ? new StyleIds(FindByName(sheet, "annotation reference", "character")?.Id, FindByName(sheet, "annotation text", "paragraph")?.Id)
        : default;

    private static Style? FindByName(StyleSheet sheet, string name, string type) =>
        sheet.Styles.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase) && (s.Type ?? "paragraph") == type);

    private static string FreeId(StyleSheet sheet, string wanted)
    {
        var id = wanted;
        for (var n = 2; sheet.Find(id) is not null; n++)
        {
            id = wanted + n.ToString(CultureInfo.InvariantCulture);
        }

        return id;
    }

    private static void Priority(Style style)
    {
        style.KeptChildren.Add(new KeptChild(OrderedElement.NewPosition, new UnknownContent(new XElement(W + "uiPriority", new XAttribute(W + "val", "99")))));
        style.KeptChildren.Add(new KeptChild(OrderedElement.NewPosition, new UnknownContent(new XElement(W + "semiHidden"))));
        style.KeptChildren.Add(new KeptChild(OrderedElement.NewPosition, new UnknownContent(new XElement(W + "unhideWhenUsed"))));
    }

    /// <summary>The run of a line: its text, a tab as a tab; no content for an empty line (the caller leaves the run out).</summary>
    public static Run? TextRun(string line, PropertyBag? properties)
    {
        if (line.Length == 0)
        {
            return null;
        }

        var run = new Run();
        properties?.CopyStateTo(run.Properties);
        var parts = line.Split('\t');
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                run.Content.Add(new TabContent());
            }

            if (parts[i].Length > 0)
            {
                run.Content.Add(new TextContent(parts[i]));
            }
        }

        return run;
    }

    /// <summary>The paragraphs of a comment text: the paragraph style, in the first the run that holds the comment's own mark (<c>w:annotationRef</c> in the reference style), then the text.</summary>
    public static List<Paragraph> Paragraphs(string text, StyleIds ids, PropertyBag? paragraphProperties, Run? annotationRun, PropertyBag? textProperties)
    {
        var paragraphs = new List<Paragraph>();
        var lines = TextBoundaries.Lines(text);
        for (var i = 0; i < lines.Count; i++)
        {
            var paragraph = new Paragraph();
            if (paragraphProperties is not null)
            {
                paragraphProperties.CopyStateTo(paragraph.Properties);
            }
            else if (ids.Text is not null)
            {
                paragraph.Properties.StyleId = ids.Text;
            }

            if (i == 0)
            {
                paragraph.Inlines.Add(annotationRun ?? AnnotationRun(ids));
            }

            if (TextRun(lines[i], textProperties) is { } run)
            {
                paragraph.Inlines.Add(run);
            }

            paragraphs.Add(paragraph);
        }

        return paragraphs;
    }

    /// <summary>The run with a comment's own mark in its first paragraph.</summary>
    public static Run AnnotationRun(StyleIds ids)
    {
        var run = new Run();
        if (ids.Reference is not null)
        {
            run.Properties.StyleId = ids.Reference;
        }

        run.Content.Add(new UnknownRunContent(new UnknownContent(new XElement(W + "annotationRef"))));
        return run;
    }

    /// <summary>The run in the body that holds the reference to a comment (the reference style; Word's own direct size on it is not copied).</summary>
    public static Run ReferenceRun(int id, StyleIds ids)
    {
        var run = new Run();
        if (ids.Reference is not null)
        {
            run.Properties.StyleId = ids.Reference;
        }

        run.Content.Add(new CommentReference(id));
        return run;
    }

    /// <summary>A new comment of a text; no extended state (a reply or a resolved thread adds it).</summary>
    public static Comment Create(int id, CommentAuthor author, string date, string text, StyleIds ids)
    {
        var comment = new Comment(id, new Story(new OoxmlRoot(W + "comment", [])))
        {
            Author = author.Name,
            Initials = author.Initials,
            DateText = date,
        };
        foreach (var paragraph in Paragraphs(text, ids, null, null, null))
        {
            comment.Content.Blocks.Add(paragraph);
        }

        return comment;
    }

    /// <summary>A copy of a comment that shares nothing with it (the paragraphs are cloned): the form a change takes, because the object a step holds is never changed.</summary>
    public static Comment Copy(Comment source)
    {
        var copy = new Comment(source.Id, new Story(source.Content.Root))
        {
            Author = source.Author,
            Initials = source.Initials,
            DateText = source.DateText,
            ParentParaId = source.ParentParaId,
            DoneText = source.DoneText,
            Position = source.Position,
            ExtendedPosition = source.ExtendedPosition,
        };
        CopyElementState(source, copy);
        CopyElementState(source.Content, copy.Content);
        foreach (var block in source.Content.Blocks)
        {
            copy.Content.Blocks.Add(block.Clone());
        }

        foreach (var content in source.Content.LeadingContent)
        {
            copy.Content.LeadingContent.Add(content);
        }

        foreach (var content in source.Content.TrailingContent)
        {
            copy.Content.TrailingContent.Add(content);
        }

        foreach (var attribute in source.ExtendedAttributes)
        {
            copy.ExtendedAttributes.Add(new XAttribute(attribute));
        }

        return copy;
    }

    private static void CopyElementState(OoxmlElement from, OoxmlElement to)
    {
        foreach (var attribute in from.UnknownAttributes)
        {
            to.UnknownAttributes.Add(new XAttribute(attribute));
        }

        if (from is OrderedElement ordered && to is OrderedElement target)
        {
            foreach (var kept in ordered.KeptChildren)
            {
                target.KeptChildren.Add(kept);
            }

            foreach (var (key, position) in ordered.ChildPositions)
            {
                target.ChildPositions[key] = position;
            }
        }
    }

    /// <summary>Gives the last paragraph of the comment a new key (the one the extended part names it by); the comment gets one first when it has none (see <see cref="CommentCollection.EnsureParaId"/>).</summary>
    public static void SetParaId(Comment comment, string id)
    {
        if (comment.Content.Blocks.OfType<Paragraph>().LastOrDefault() is { } last)
        {
            last.UnknownAttributes.Add(new XAttribute(W14 + "paraId", id));
        }
    }

    /// <summary>One marker or reference run of a comment in the body and where it lies.</summary>
    internal sealed record Site(StoryRef Story, Paragraph Paragraph, Inline Inline, int Sequence, CommentReference? Reference = null);

    /// <summary>
    /// Every comment range start, range end and reference run of the stories the anchors read, by id, in document order (the same order <see cref="CommentAnchors"/> reads, so the k-th comment of an id has the k-th site of it).
    /// A reference site's inline is the run, and its content is found in it.
    /// </summary>
    internal sealed class Sites
    {
        private readonly IList<Comment> _comments;

        private Sites(IList<Comment> comments)
        {
            _comments = comments;
        }

        public Dictionary<int, List<Site>> Starts { get; } = [];

        public Dictionary<int, List<Site>> Ends { get; } = [];

        public Dictionary<int, List<Site>> References { get; } = [];

        /// <summary>
        /// The sites of the comments whose ids are in <paramref name="ids"/> (every id when null): a command that acts on one thread has no use for the sites of the others, and a site is an object each. The sequence numbers
        /// are those of a read of every id, so the sites of one read are in the order of the document either way.
        /// </summary>
        public static Sites Read(WordDocument document, IReadOnlySet<int>? ids = null)
        {
            var sites = new Sites(document.Comments?.Comments ?? []);
            var sequence = 0;
            foreach (var (story, blocks) in CommentAnchors.Stories(document))
            {
                foreach (var paragraph in BookmarkOperations.ParagraphsOf(blocks))
                {
                    foreach (var inline in BookmarkOperations.InlinesOf(paragraph.Inlines))
                    {
                        switch (inline)
                        {
                            case CommentRangeStart start:
                                if (ids is null || ids.Contains(start.Id))
                                {
                                    Add(sites.Starts, start.Id, new Site(story, paragraph, inline, sequence));
                                }

                                sequence++;
                                break;
                            case CommentRangeEnd end:
                                if (ids is null || ids.Contains(end.Id))
                                {
                                    Add(sites.Ends, end.Id, new Site(story, paragraph, inline, sequence));
                                }

                                sequence++;
                                break;
                            case Run run:
                                foreach (var content in run.Content)
                                {
                                    if (content is CommentReference reference)
                                    {
                                        if (ids is null || ids.Contains(reference.Id))
                                        {
                                            Add(sites.References, reference.Id, new Site(story, paragraph, inline, sequence, reference));
                                        }

                                        sequence++;
                                    }
                                }

                                break;
                            default:
                                break;
                        }
                    }
                }
            }

            return sites;
        }

        /// <summary>True when no other comment of the part has the id of <paramref name="comment"/> (the k-th comment of an id belongs to the k-th set of markers, so a shared id makes the answer depend on the others).</summary>
        public bool HasUniqueId(Comment comment)
        {
            foreach (var other in _comments)
            {
                if (!ReferenceEquals(other, comment) && other.Id == comment.Id)
                {
                    return false;
                }
            }

            return true;
        }

        private static void Add(Dictionary<int, List<Site>> into, int id, Site site)
        {
            if (!into.TryGetValue(id, out var list))
            {
                into[id] = list = [];
            }

            list.Add(site);
        }

        /// <summary>The start, end and reference sites of the comment: the k-th of its id for the k-th comment of that id.</summary>
        public (Site? Start, Site? End, Site? Reference) Of(Comment comment)
        {
            var k = 0;
            foreach (var other in _comments)
            {
                if (ReferenceEquals(other, comment))
                {
                    break;
                }

                if (other.Id == comment.Id)
                {
                    k++;
                }
            }

            return (Nth(Starts, comment.Id, k), Nth(Ends, comment.Id, k), Nth(References, comment.Id, k));
        }

        private static Site? Nth(Dictionary<int, List<Site>> from, int id, int k) =>
            from.TryGetValue(id, out var list) && k < list.Count ? list[k] : null;
    }
}
