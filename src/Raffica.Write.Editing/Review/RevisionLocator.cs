using System.Globalization;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// Where a revision is for the Review commands (milestone 4.6a): the revision at a caret, and the next or previous one in document order. The facts come from a scan (<see cref="RevisionScanner"/>) and the offsets are
/// the accepted-text offsets of <see cref="ParagraphProjection"/>, as the scan's own <see cref="RevisionItem.Position"/>. Nothing here changes a document or keeps a state.
/// </summary>
public static class RevisionLocator
{
    private const int MaxDepth = 64;

    /// <summary>
    /// The revision a caret is in: an item of the same paragraph whose extent holds the caret at either edge. An insertion or move-to covers its text, a deletion and a paragraph mark only the place where they stand, a
    /// change of properties its run or its paragraph. When several match, a change of the text is taken before a property change, then the shortest. Null when none is there.
    /// </summary>
    public static RevisionItem? At(RevisionScan scan, TextPosition caret)
    {
        ArgumentNullException.ThrowIfNull(scan);
        RevisionItem? best = null;
        var bestRank = int.MaxValue;
        var bestLength = int.MaxValue;
        ParagraphProjection? projection = null;
        foreach (var item in scan.Items)
        {
            if (!item.Story.Equals(caret.Story) || !ReferenceEquals(item.Position.Paragraph, caret.Paragraph))
            {
                continue;
            }

            projection ??= ParagraphProjection.Build(caret.Paragraph, ProjectionHost.Plain);
            var (start, end, rank) = ExtentOf(item, projection);
            if (caret.Offset < start || caret.Offset > end)
            {
                continue;
            }

            var length = end - start;
            if (rank < bestRank || (rank == bestRank && length < bestLength))
            {
                best = item;
                bestRank = rank;
                bestLength = length;
            }
        }

        return best;
    }

    /// <summary>
    /// The first revision after (<paramref name="forward"/>) or before the caret in document order, going on from the other end when there is none. The body comes first, then (with <paramref name="includeNotes"/>) the
    /// footnotes and the endnotes in the order of the file; revisions in headers, footers and comments are not offered (the view cannot take the caret there), and neither are notes where the view draws none (the writing
    /// view: pass false). Null when the document has no such revision. A caret that is in none of the offered stories counts as the start of the body.
    /// </summary>
    public static RevisionItem? Step(WordDocument document, RevisionScan scan, TextPosition? caret, bool forward, bool includeNotes = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(scan);
        var stories = StoryOrder(document, includeNotes);
        var paragraphs = new Dictionary<StoryRef, Dictionary<Paragraph, int>>();
        var sorted = Offered(document, scan, stories, paragraphs);
        if (sorted.Count == 0)
        {
            return null;
        }

        var from = (Story: 0, Paragraph: 0, Offset: 0);
        if (caret is { } position && stories.TryGetValue(position.Story, out var caretStory))
        {
            var order = ParagraphOrder(document, position.Story, paragraphs);
            from = (caretStory, order is not null && order.TryGetValue(position.Paragraph, out var index) ? index : 0, position.Offset);
        }

        if (forward)
        {
            foreach (var entry in sorted)
            {
                if (entry.Key.CompareTo(from) > 0)
                {
                    return entry.Item;
                }
            }

            return sorted[0].Item;
        }

        for (var i = sorted.Count - 1; i >= 0; i--)
        {
            if (sorted[i].Key.CompareTo(from) < 0)
            {
                return sorted[i].Item;
            }
        }

        return sorted[^1].Item;
    }

    /// <summary>How many revisions <see cref="Step"/> can go to with the same <paramref name="includeNotes"/> (they share one filter: an item whose story or paragraph is not in the document is in neither).</summary>
    public static int Navigable(WordDocument document, RevisionScan scan, bool includeNotes = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(scan);
        return Offered(document, scan, StoryOrder(document, includeNotes), []).Count;
    }

    /// <summary>
    /// Whether <see cref="Step"/> can go to <paramref name="item"/> (the same filter: its story is one the caret can be in, with <paramref name="includeNotes"/> as for <see cref="Step"/>, and its paragraph is in that story). A row of a pane
    /// asks this before it moves the caret: an item in a header, a footer or a comment, a note where the view draws none, and an item anchored on a paragraph that is not in the document are not offered.
    /// </summary>
    public static bool Offers(WordDocument document, RevisionItem item, bool includeNotes = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(item);
        if (!StoryOrder(document, includeNotes).ContainsKey(item.Story))
        {
            return false;
        }

        var order = ParagraphOrder(document, item.Story, []);
        return order is not null && order.ContainsKey(item.Position.Paragraph);
    }

    // The items Step can go to, in document order (a stable sort: items at one place keep the order of the scan).
    private static List<(RevisionItem Item, (int Story, int Paragraph, int Offset) Key, int Index)> Offered(WordDocument document, RevisionScan scan, Dictionary<StoryRef, int> stories, Dictionary<StoryRef, Dictionary<Paragraph, int>> paragraphs)
    {
        var ordered = new List<(RevisionItem Item, (int Story, int Paragraph, int Offset) Key, int Index)>();
        foreach (var item in scan.Items)
        {
            if (!stories.TryGetValue(item.Story, out var story))
            {
                continue;
            }

            var order = ParagraphOrder(document, item.Story, paragraphs);
            if (order is null || !order.TryGetValue(item.Position.Paragraph, out var paragraph))
            {
                continue;
            }

            ordered.Add((item, (story, paragraph, item.Position.Offset), ordered.Count));
        }

        return [.. ordered.OrderBy(e => e.Key).ThenBy(e => e.Index)];
    }

    // The stories the caret can be in, in document order: the body, the footnotes, then the endnotes.
    private static Dictionary<StoryRef, int> StoryOrder(WordDocument document, bool includeNotes)
    {
        var stories = new Dictionary<StoryRef, int> { [StoryRef.Body] = 0 };
        if (!includeNotes)
        {
            return stories;
        }

        if (document.Footnotes is { } footnotes)
        {
            foreach (var note in footnotes.Notes)
            {
                stories.TryAdd(new StoryRef(StoryKind.Note, note.Id.ToString(CultureInfo.InvariantCulture)), stories.Count);
            }
        }

        if (document.Endnotes is { } endnotes)
        {
            foreach (var note in endnotes.Notes)
            {
                stories.TryAdd(new StoryRef(StoryKind.Note, "endnote:" + note.Id.ToString(CultureInfo.InvariantCulture)), stories.Count);
            }
        }

        return stories;
    }

    private static Dictionary<Paragraph, int>? ParagraphOrder(WordDocument document, StoryRef story, Dictionary<StoryRef, Dictionary<Paragraph, int>> cache)
    {
        if (cache.TryGetValue(story, out var known))
        {
            return known;
        }

        if (TextUnits.BlocksOf(document, story) is not { } blocks)
        {
            return null;
        }

        var order = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        foreach (var paragraph in BookmarkOperations.ParagraphsOf(blocks))
        {
            order.TryAdd(paragraph, order.Count);
        }

        cache[story] = order;
        return order;
    }

    // The extent of a revision in its paragraph's accepted text and how it ranks as a match for a caret (lower first: text changes, then run property changes, then the rest).
    private static (int Start, int End, int Rank) ExtentOf(RevisionItem item, ParagraphProjection projection)
    {
        var offset = item.Position.Offset;
        switch (item.Target)
        {
            case RevisionTarget.Content when item.Handle is TrackedChange change:
                {
                    var runs = new HashSet<Run>(ReferenceEqualityComparer.Instance);
                    CollectRuns(change.Inlines, runs, 0);
                    var start = int.MaxValue;
                    var end = int.MinValue;
                    foreach (var piece in projection.Pieces)
                    {
                        if (piece.Run is { } run && runs.Contains(run))
                        {
                            start = Math.Min(start, piece.Start);
                            end = Math.Max(end, piece.Start + piece.Length);
                        }
                    }

                    return start > end ? (offset, offset, 0) : (start, end, 0);
                }

            case RevisionTarget.ParagraphMark:
                return (offset, offset, 0);
            case RevisionTarget.RunProperties when item.Owner is Run owner:
                {
                    foreach (var piece in projection.Pieces)
                    {
                        if (ReferenceEquals(piece.Run, owner))
                        {
                            return (piece.Start, piece.Start + piece.Length, 1);
                        }
                    }

                    return (offset, offset, 1);
                }

            case RevisionTarget.RunProperties:
                return (offset, offset, 1);
            default:
                // The paragraph itself: its properties, its numbering, its section, and the row or table that anchors on it.
                return (0, projection.Text.Length, 2);
        }
    }

    private static void CollectRuns(IList<Inline> inlines, HashSet<Run> runs, int depth)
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
                    runs.Add(run);
                    break;
                case TrackedChange change:
                    CollectRuns(change.Inlines, runs, depth + 1);
                    break;
                case Hyperlink link:
                    CollectRuns(link.Inlines, runs, depth + 1);
                    break;
                case SimpleField field:
                    CollectRuns(field.Inlines, runs, depth + 1);
                    break;
                case ContentControlInline control:
                    CollectRuns(control.Inlines, runs, depth + 1);
                    break;
                default:
                    break;
            }
        }
    }
}
