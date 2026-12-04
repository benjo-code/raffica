using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// The property side of resolving revisions: <c>w:rPrChange</c>, <c>w:pPrChange</c>, <c>w:sectPrChange</c>, <c>w:tblPrChange</c>, <c>w:trPrChange</c> and <c>w:tcPrChange</c> (Word's rules,
/// <c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"). Accepting drops the change element and nothing else. Rejecting puts back the old properties the change element holds: the children of the
/// bag are replaced by the old ones in the order the file had them, what is not a property of that kind (the revision marks of a paragraph mark or a row, the numbering and cell revisions Write leaves alone, the
/// paragraph mark's own <c>w:rPr</c>) stays where the schema puts it, and a property element that ends up empty is removed (Word writes none; the properties of a table and of a section stay as elements).
/// Everything works on live objects in place: the editor takes its history snapshot before, and a shared <see cref="UnknownContent"/> is never changed (see <see cref="TableRevisions"/>).
/// </summary>
internal static class PropertyRevisions
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // What stays in a property element when its old content comes back: the revision marks of a row or a paragraph mark, the cell revisions Write does not resolve, the mark's own run properties.
    private static readonly HashSet<XName> s_keepInParagraph = [W + "rPr", W + "sectPr"];
    private static readonly HashSet<XName> s_keepInRow = [W + "ins", W + "del"];
    private static readonly HashSet<XName> s_keepInCell = [W + "cellIns", W + "cellDel", W + "cellMerge"];
    private static readonly HashSet<XName> s_keepInMarkRun = [W + "ins", W + "del", W + "moveFrom", W + "moveTo"];
    private static readonly HashSet<XName> s_keepNothing = [];

    /// <summary>True when the change element is where the model keeps it for its owner, so it can be resolved in place.</summary>
    public static bool CanResolve(RevisionItem item) => item.Target switch
    {
        RevisionTarget.RunProperties when item.Owner is Run run => ContainsHandle(run.Properties, item.Handle),
        RevisionTarget.RunProperties when item.Owner is Paragraph paragraph => MarkRun(paragraph, item.Handle) is not null,
        RevisionTarget.ParagraphProperties when item.Owner is Paragraph paragraph => ContainsHandle(paragraph.Properties, item.Handle),
        RevisionTarget.TableProperties when item.Owner is Table table => ContainsHandle(table.Properties, item.Handle),
        RevisionTarget.RowProperties when item.Owner is TableRow row => ContainsHandle(row.Properties, item.Handle),
        RevisionTarget.CellProperties when item.Owner is TableCell cell => ContainsHandle(cell.Properties, item.Handle),
        RevisionTarget.SectionProperties when item.Owner is SectionProperties section => ContainsHandle(section, item.Handle),
        _ => false,
    };

    /// <summary>Accepts or rejects a change of run properties (a run's, or a paragraph mark's).</summary>
    public static void ResolveRunProperties(RevisionItem item, bool accept)
    {
        if (item.Owner is Run run)
        {
            Resolve(run.Properties, (XElement)item.Handle, accept, s_keepNothing, removeWhenEmpty: true);
            return;
        }

        var paragraph = (Paragraph)item.Owner!;
        var holder = MarkRun(paragraph, item.Handle) ?? throw new InvalidOperationException("The change is not in the paragraph mark's run properties.");
        var change = (XElement)item.Handle;
        change.Remove();
        if (!accept)
        {
            var kept = holder.Elements().Where(e => s_keepInMarkRun.Contains(e.Name)).ToList();
            holder.RemoveNodes();
            holder.Add(kept);
            holder.Add(OldChildren(change).Select(e => new XElement(e)));
        }

        if (!holder.HasElements && !holder.HasAttributes)
        {
            paragraph.Properties.Remove(W + "rPr");
        }

        if (paragraph.Properties.Children.Count == 0 && paragraph.Properties.UnknownAttributes.Count == 0)
        {
            paragraph.Properties.WasPresent = false;
        }
    }

    /// <summary>Accepts or rejects a change of paragraph properties.</summary>
    public static void ResolveParagraphProperties(Paragraph paragraph, XElement change, bool accept) =>
        Resolve(paragraph.Properties, change, accept, s_keepInParagraph, removeWhenEmpty: true);

    /// <summary>Accepts or rejects a change of table properties; an emptied <c>w:tblPr</c> stays.</summary>
    public static void ResolveTableProperties(Table table, XElement change, bool accept) =>
        Resolve(table.Properties, change, accept, s_keepNothing, removeWhenEmpty: false);

    /// <summary>Accepts or rejects a change of row properties.</summary>
    public static void ResolveRowProperties(TableRow row, XElement change, bool accept) =>
        Resolve(row.Properties, change, accept, s_keepInRow, removeWhenEmpty: true);

    /// <summary>Accepts or rejects a change of cell properties.</summary>
    public static void ResolveCellProperties(TableCell cell, XElement change, bool accept) =>
        Resolve(cell.Properties, change, accept, s_keepInCell, removeWhenEmpty: true);

    /// <summary>Accepts or rejects a change of section properties (header and footer references and the attributes stay).</summary>
    public static void ResolveSectionProperties(SectionProperties section, XElement change, bool accept) =>
        Resolve(section, change, accept, s_keepNothing, removeWhenEmpty: false);

    /// <summary>The old children a change element holds: the children of its one property element (<c>w:rPr</c>, <c>w:pPr</c>, <c>w:tblPr</c>, ...), none when it holds none.</summary>
    internal static IEnumerable<XElement> OldChildren(XElement change) => change.Elements().FirstOrDefault()?.Elements() ?? [];

    private static void Resolve(PropertyBag bag, XElement change, bool accept, HashSet<XName> keep, bool removeWhenEmpty)
    {
        if (!ContainsHandle(bag, change))
        {
            throw new InvalidOperationException("The change is not in the property element.");
        }

        if (accept)
        {
            bag.Remove(change.Name);
        }
        else
        {
            var kept = bag.Children.Where(c => keep.Contains(c.Name) && !ReferenceEquals(c, change)).ToList();
            var old = OldChildren(change).ToList();
            while (bag.Children.Count > 0)
            {
                bag.Remove(bag.Children[0].Name);
            }

            // The old content comes back as the file had it; what stays goes where the schema order puts it.
            foreach (var child in old)
            {
                bag.AddLoaded(child);
            }

            foreach (var child in kept)
            {
                bag.Set(child.Name, child);
            }
        }

        if (removeWhenEmpty && bag.Children.Count == 0 && bag.UnknownAttributes.Count == 0)
        {
            bag.WasPresent = false;
        }
    }

    private static bool ContainsHandle(PropertyBag bag, object handle)
    {
        foreach (var child in bag.Children)
        {
            if (ReferenceEquals(child, handle))
            {
                return true;
            }
        }

        return false;
    }

    // The mark's own w:rPr that holds the change, when it is a child of the paragraph's properties.
    private static XElement? MarkRun(Paragraph paragraph, object handle)
    {
        if (handle is not XElement { Parent: { } holder } || holder.Name != W + "rPr")
        {
            return null;
        }

        return ContainsHandle(paragraph.Properties, holder) ? holder : null;
    }
}
