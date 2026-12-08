using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>What accepting or rejecting one tracked insertion, deletion or move wrapper does to the inlines it stands in.</summary>
/// <param name="Remove">The wrapper and everything in it go (anchors and comment references move out, see <see cref="RevisionOperations.Apply"/>); else the wrapper is replaced by its content.</param>
/// <param name="Restore">Only for a wrapper that stays as content: its deleted text (<c>w:delText</c>, <c>w:delInstrText</c>) becomes text again.</param>
internal readonly record struct ContentDecision(bool Remove, bool Restore);

/// <summary>
/// The inline-level work of resolving revisions, free of any editor state: one pass over a paragraph's inlines that applies the decisions made for its wrappers. Every walk has a depth limit (<see cref="RevisionScanner.MaxDepth"/>
/// for the recursion over wrappers that are not decided, <see cref="FlattenDepth"/> for the walks over removed content), because the depth of a file is not bounded.
/// </summary>
internal static class RevisionOperations
{
    /// <summary>How deep the content of a removed wrapper is read for its anchors, references and fields; what lies deeper is dropped with the wrapper and its anchors and references are not looked for.</summary>
    public const int FlattenDepth = 256;

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>
    /// Applies the decisions to the paragraph's inlines, in place. A wrapper to remove takes its content with it, except the zero-width anchors: the bookmark and comment range marks stay (in order) where the wrapper was, and a comment reference
    /// stays as a run of its own (a comment or a bookmark is never deleted by a revision; a recorded deviation from Word, which removes them), while the note references of the removed content are put into <paramref name="removedReferences"/>
    /// (the caller removes their notes). A wrapper to keep is replaced by its content, in place and in order; with <see cref="ContentDecision.Restore"/> the deleted text in it becomes text. Decisions of wrappers inside a wrapper are
    /// applied first. A hyperlink the removal left without content goes (Word leaves an empty element; it reads the same). Returns true when anything changed.
    /// </summary>
    public static bool Apply(Paragraph paragraph, IReadOnlyDictionary<TrackedChange, ContentDecision> decisions, List<RunContent> removedReferences)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(removedReferences);
        return Process(paragraph.Inlines, decisions, removedReferences, 0);
    }

    private static bool Process(IList<Inline> list, IReadOnlyDictionary<TrackedChange, ContentDecision> decisions, List<RunContent> removedReferences, int depth)
    {
        if (depth > RevisionScanner.MaxDepth)
        {
            return false;
        }

        var output = new List<Inline>(list.Count);
        var changed = false;
        foreach (var inline in list)
        {
            if (inline is TrackedChange wrapper && decisions.TryGetValue(wrapper, out var decision))
            {
                changed = true;
                if (decision.Remove)
                {
                    TakeAnchors(wrapper.Inlines, output, removedReferences);
                }
                else
                {
                    Process(wrapper.Inlines, decisions, removedReferences, depth + 1);
                    if (decision.Restore)
                    {
                        RestoreText(wrapper.Inlines);
                    }

                    output.AddRange(wrapper.Inlines);
                }

                continue;
            }

            if (ParagraphMap.ChildrenOf(inline) is { } children)
            {
                var before = children.Count;
                if (Process(children, decisions, removedReferences, depth + 1))
                {
                    changed = true;
                    if (inline is Hyperlink && before > 0 && children.Count == 0)
                    {
                        continue;
                    }
                }
            }

            output.Add(inline);
        }

        if (changed)
        {
            list.Clear();
            foreach (var inline in output)
            {
                list.Add(inline);
            }
        }

        return changed;
    }

    // The anchors of a removed subtree go to the output in the order they stood in, a comment reference as a run holding only it; the note references are handed back.
    internal static void TakeAnchors(IList<Inline> removed, List<Inline> output, List<RunContent> removedReferences)
    {
        foreach (var inline in Flatten(removed))
        {
            switch (inline)
            {
                case BookmarkStart or BookmarkEnd or CommentRangeStart or CommentRangeEnd:
                    output.Add(inline);
                    break;
                case Run run:
                    Run? stub = null;
                    foreach (var content in run.Content)
                    {
                        switch (content)
                        {
                            case CommentReference:
                                stub ??= StubOf(run);
                                stub.Content.Add(content);
                                break;
                            case FootnoteReference or EndnoteReference:
                                removedReferences.Add(content);
                                break;
                            default:
                                break;
                        }
                    }

                    if (stub is not null)
                    {
                        output.Add(stub);
                    }

                    break;
                default:
                    break;
            }
        }
    }

    // A run with the properties of the run a comment reference stood in (the reference's character style) and nothing else.
    private static Run StubOf(Run run)
    {
        var stub = new Run();
        run.Properties.CopyStateTo(stub.Properties);
        // A change of the run's formatting went with the removed text; the stub must not repeat its revision id.
        stub.Properties.Remove(W + "rPrChange");
        return stub;
    }

    /// <summary>
    /// The inlines of a list and of everything in them, in document order (an inline before what it holds), down to <see cref="FlattenDepth"/>, found with an explicit stack.
    /// </summary>
    public static IEnumerable<Inline> Flatten(IList<Inline> inlines)
    {
        var stack = new Stack<(IList<Inline> List, int Index, int Depth)>();
        stack.Push((inlines, 0, 0));
        while (stack.Count > 0)
        {
            var (list, index, depth) = stack.Pop();
            while (index < list.Count)
            {
                var inline = list[index++];
                yield return inline;
                if (ParagraphMap.ChildrenOf(inline) is { } children && depth < FlattenDepth)
                {
                    stack.Push((list, index, depth));
                    stack.Push((children, 0, depth + 1));
                    break;
                }
            }
        }
    }

    // Deleted text in the content becomes text again; what is still deleted (a deletion that was not decided, inside) is left as it is.
    private static void RestoreText(IList<Inline> inlines)
    {
        var stack = new Stack<(IList<Inline> List, int Depth)>();
        stack.Push((inlines, 0));
        while (stack.Count > 0)
        {
            var (list, depth) = stack.Pop();
            foreach (var inline in list)
            {
                if (inline is Run run)
                {
                    RestoreContent(run);
                }
                else if (inline is not TrackedChange { Kind: TrackedChangeKind.Delete or TrackedChangeKind.MoveFrom } && ParagraphMap.ChildrenOf(inline) is { } children && depth < FlattenDepth)
                {
                    stack.Push((children, depth + 1));
                }
            }
        }
    }

    private static void RestoreContent(Run run)
    {
        for (var i = 0; i < run.Content.Count; i++)
        {
            switch (run.Content[i])
            {
                case DeletedText deleted:
                    var text = new TextContent(deleted.Text);
                    deleted.CopyAttributesTo(text);
                    run.Content[i] = text;
                    break;
                case UnknownRunContent { Content.Element: { } element } when element.Name == W + "delInstrText":
                    run.Content[i] = new InstructionText(element.Value);
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>
    /// True when the field characters of the content, in document order, are whole fields: every separate and end belongs to a begin of the content and every begin is ended in it. Removing content that is not balanced
    /// would cut a field in two.
    /// </summary>
    public static bool FieldsAreWhole(IEnumerable<Inline> content)
    {
        var depth = 0;
        foreach (var inline in content)
        {
            if (inline is not Run run)
            {
                continue;
            }

            foreach (var item in run.Content)
            {
                if (item is not FieldChar field)
                {
                    continue;
                }

                switch (field.Kind)
                {
                    case FieldCharKind.Begin:
                        depth++;
                        break;
                    case FieldCharKind.Separate when depth == 0:
                    case FieldCharKind.End when depth == 0:
                        return false;
                    case FieldCharKind.End:
                        depth--;
                        break;
                    default:
                        break;
                }
            }
        }

        return depth == 0;
    }

    /// <summary>Removes the given unknown inlines (range markers) from the inlines, at any depth down to <see cref="RevisionScanner.MaxDepth"/>; true when one went.</summary>
    public static bool RemoveInlines(IList<Inline> list, HashSet<UnknownInline> markers, int depth = 0)
    {
        if (depth > RevisionScanner.MaxDepth)
        {
            return false;
        }

        var changed = false;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] is UnknownInline unknown && markers.Contains(unknown))
            {
                list.RemoveAt(i);
                changed = true;
            }
            else if (ParagraphMap.ChildrenOf(list[i]) is { } children && RemoveInlines(children, markers, depth + 1))
            {
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>The name of a move range marker (<c>moveFromRangeStart</c> and the like) with its direction and kind, or null for any other element.</summary>
    public static (bool From, bool Start)? MoveMarkerOf(XElement element)
    {
        if (element.Name.Namespace != W)
        {
            return null;
        }

        return element.Name.LocalName switch
        {
            "moveFromRangeStart" => (true, true),
            "moveFromRangeEnd" => (true, false),
            "moveToRangeStart" => (false, true),
            "moveToRangeEnd" => (false, false),
            _ => null,
        };
    }

    /// <summary>The <c>w:id</c> of a range marker, 0 when absent or not a number.</summary>
    public static int MarkerId(XElement element) =>
        int.TryParse((string?)element.Attribute(W + "id"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : 0;

    /// <summary>The <c>w:name</c> of a range marker start, or null.</summary>
    public static string? MarkerName(XElement element) => (string?)element.Attribute(W + "name");
}
