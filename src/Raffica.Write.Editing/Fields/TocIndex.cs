using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// The fields that span paragraphs of the lists of blocks of one document, the tables of contents among them, kept between edits. Finding them walks every paragraph of a list, which an edit that touches no field markup must
/// not pay: the answer is kept while <see cref="DocumentEdits.FieldMarkEpoch"/> is the one it was made at (an edit that cannot have moved a field mark or a block index leaves it alone, anything else, an undo or redo and a
/// derived change included, changes it, and then the next question starts again) and while the list still has as many blocks. A list of blocks is told apart by reference.
/// </summary>
internal sealed class TocIndex(DocumentEdits edits)
{
    private readonly Dictionary<IList<Block>, Entry> _entries = new(ReferenceEqualityComparer.Instance);
    private int _epoch = -1;

    /// <summary>The tables of contents of the list (null for none).</summary>
    public List<TocRange>? RangesOf(IList<Block> container) => EntryOf(container).Tocs;

    /// <summary>The fields that span paragraphs of the list, in order (<see cref="FieldRanges.In"/>); null when it has none.</summary>
    public List<FieldRange>? FieldsOf(IList<Block> container) => EntryOf(container).Fields;

    /// <summary>True when the block at <paramref name="index"/> lies in a field that spans paragraphs of the list (<see cref="FieldRanges"/>), the paragraphs of its first and last mark included.</summary>
    public bool IsInField(IList<Block> container, int index)
    {
        if (EntryOf(container).Fields is not { } fields)
        {
            return false;
        }

        foreach (var field in fields)
        {
            if (index >= field.First && index <= field.Last)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The table of contents that holds the block at <paramref name="index"/>, or null.</summary>
    public TocRange? Around(IList<Block> container, int index)
    {
        if (RangesOf(container) is not { } ranges)
        {
            return null;
        }

        foreach (var range in ranges)
        {
            if (index >= range.First && index <= range.Last)
            {
                return range;
            }
        }

        return null;
    }

    private Entry EntryOf(IList<Block> container)
    {
        if (edits.FieldMarkEpoch != _epoch)
        {
            _entries.Clear();
            _epoch = edits.FieldMarkEpoch;
        }

        if (_entries.TryGetValue(container, out var entry) && entry.Count == container.Count)
        {
            return entry;
        }

        var fields = FieldRanges.In(container);
        entry = new Entry(container.Count, fields, TocRanges.Among(fields));
        _entries[container] = entry;
        return entry;
    }

    private readonly record struct Entry(int Count, List<FieldRange>? Fields, List<TocRange>? Tocs);
}
