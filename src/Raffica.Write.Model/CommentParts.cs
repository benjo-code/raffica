using System.Xml.Linq;

namespace Raffica.Write.Model;

/// <summary>
/// Makes the comments part of a document when it has none. The new collection is empty (no separators, no settings entry, unlike
/// <see cref="NotesParts"/>); the save writes <c>word/comments.xml</c> with its relationship and content type as a created part, and the extended part
/// only when a comment has done state or a parent (Word reads a file with <c>comments.xml</c> alone without repair).
/// </summary>
public static class CommentParts
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>
    /// The comments of <paramref name="document"/>, made (and set on the document) when it has none; a collection that exists is returned as it is. The root declares
    /// <c>w</c>, <c>w14</c> (the paragraph ids) and <c>w15</c> and lists the two in <c>mc:Ignorable</c>, as Word does for the namespaces a reader may not know.
    /// </summary>
    public static CommentCollection Ensure(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Comments is { } existing)
        {
            return existing;
        }

        var root = new OoxmlRoot(
            W + "comments",
            [
                new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName),
                new XAttribute(Mc + "Ignorable", "w14 w15"),
            ]);
        var collection = new CommentCollection(root);
        document.Comments = collection;
        return collection;
    }
}
