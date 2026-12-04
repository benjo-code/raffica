using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// The paragraph-mark side of resolving revisions. A paragraph mark that takes effect joins its paragraph to the one after it: the text of both stands in the later paragraph, which keeps its properties as they are (Word: the earlier
/// paragraph's properties are dropped, also when they differ; <c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"). A mark that does not take effect only loses its marker.
/// </summary>
internal static class ParagraphMerge
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>The names of the elements that mark a paragraph mark as inserted, deleted or moved.</summary>
    public static bool IsMarkElement(XElement element) =>
        element.Name.Namespace == W && element.Name.LocalName is "ins" or "del" or "moveFrom" or "moveTo";

    /// <summary>
    /// True when the paragraph can be joined into the one behind it without losing anything but what Word loses: it ends no section, and its properties hold no revision that is not about to be resolved too
    /// (<paramref name="resolvedMarks"/> are the marks and property changes of this paragraph that are being resolved too): a change of its properties or of the formatting of its mark, a change of its numbering or another author's mark stay a revision of
    /// their own and are never dropped with the properties.
    /// </summary>
    public static bool CanBeJoined(Paragraph earlier, ISet<XElement> resolvedMarks)
    {
        if (earlier.SectionBreak is not null)
        {
            return false;
        }

        foreach (var child in earlier.Properties.Children)
        {
            if (child.Name == W + "pPrChange" && !resolvedMarks.Contains(child))
            {
                return false;
            }

            if (child.Name == W + "rPr" && child.Elements().Any(e => (e.Name == W + "rPrChange" || IsMarkElement(e)) && !resolvedMarks.Contains(e)))
            {
                return false;
            }

            if (child.Name == W + "numPr" && child.Elements().Any(e => e.Name == W + "ins" || e.Name == W + "numberingChange"))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The inlines of the earlier paragraphs, in order, go in front of the later paragraph's own; its properties are untouched.</summary>
    public static void Join(IReadOnlyList<Paragraph> earlier, Paragraph later)
    {
        var at = 0;
        foreach (var paragraph in earlier)
        {
            foreach (var inline in paragraph.Inlines)
            {
                later.Inlines.Insert(at++, inline);
            }
        }
    }

    /// <summary>
    /// Takes a mark marker out of the paragraph's properties: the element in its <c>w:rPr</c>, then the <c>w:rPr</c> when that holds nothing else and the <c>w:pPr</c> when that holds nothing at all (Word writes neither empty);
    /// false when the marker is not in the paragraph (it was taken already).
    /// </summary>
    public static bool RemoveMarker(Paragraph paragraph, XElement marker)
    {
        if (marker.Parent is not { } parent || parent.Name != W + "rPr" || !paragraph.Properties.Children.Any(c => ReferenceEquals(c, parent)))
        {
            return false;
        }

        marker.Remove();
        if (!parent.HasElements && !parent.HasAttributes)
        {
            paragraph.Properties.Remove(W + "rPr");
        }

        if (paragraph.Properties.Children.Count == 0 && paragraph.Properties.UnknownAttributes.Count == 0)
        {
            paragraph.Properties.WasPresent = false;
        }

        return true;
    }
}
