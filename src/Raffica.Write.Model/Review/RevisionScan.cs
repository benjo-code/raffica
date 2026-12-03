namespace Raffica.Write.Model;

/// <summary>The result of <see cref="RevisionScanner.Scan"/>: the revisions in document order and the authors in the order they first appear.</summary>
public sealed class RevisionScan
{
    internal RevisionScan(IReadOnlyList<RevisionItem> items, IReadOnlyList<string> authors)
    {
        Items = items;
        Authors = authors;
    }

    public IReadOnlyList<RevisionItem> Items { get; }

    public int Count => Items.Count;

    /// <summary>The distinct non-empty author names.</summary>
    public IReadOnlyList<string> Authors { get; }
}
