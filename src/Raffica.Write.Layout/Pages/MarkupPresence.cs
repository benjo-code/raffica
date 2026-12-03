using Raffica.Write.Model;

namespace Raffica.Write.Layout;

/// <summary>
/// Whether a document holds anything the markup view draws: a tracked insertion, deletion or move in a paragraph, or a deleted paragraph mark, in the body, a table cell, a content control, a note, a header or a footer. The
/// app asks it once for the prefix of a file (a few blocks) and once for the whole model after the file is open, never per frame and never for a paragraph the layout is about to plan: a document with no revision is laid out
/// without markup, so it costs nothing and its strips keep their width. A property change is no markup (the layout draws none), so it does not count here. The walk uses an explicit stack with a depth limit; a block nested deeper is not looked at.
/// </summary>
public static class MarkupPresence
{
    private const int MaxDepth = 64;

    /// <summary>True when <paramref name="document"/> holds a tracked change that the markup view shows.</summary>
    public static bool Holds(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (Holds(document.Body.Blocks))
        {
            return true;
        }

        if (document.Footnotes is { } footnotes)
        {
            foreach (var note in footnotes.Notes)
            {
                if (Holds(note.Content.Blocks))
                {
                    return true;
                }
            }
        }

        if (document.Endnotes is { } endnotes)
        {
            foreach (var note in endnotes.Notes)
            {
                if (Holds(note.Content.Blocks))
                {
                    return true;
                }
            }
        }

        foreach (var part in document.HeadersFooters.Values)
        {
            if (Holds(part.Content.Blocks))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Holds(IList<Block> blocks)
    {
        var work = new Stack<(IList<Block> Blocks, int Depth)>();
        work.Push((blocks, 0));
        while (work.Count > 0)
        {
            var (list, depth) = work.Pop();
            for (var i = 0; i < list.Count; i++)
            {
                switch (list[i])
                {
                    case Paragraph paragraph when LayoutMarkup.HoldsMarkup(paragraph):
                        return true;
                    case Table table when depth < MaxDepth:
                        foreach (var row in table.Rows.OfType<TableRow>())
                        {
                            foreach (var cell in row.Items.OfType<TableCell>())
                            {
                                work.Push((cell.Blocks, depth + 1));
                            }
                        }

                        break;
                    case ContentControlBlock control when depth < MaxDepth:
                        work.Push((control.Content, depth + 1));
                        break;
                    default:
                        break;
                }
            }
        }

        return false;
    }
}
