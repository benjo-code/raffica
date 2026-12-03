namespace Raffica.Write.Model;

/// <summary>One revision of a document, found by <see cref="RevisionScanner"/>. A snapshot: it names a state of the model by <see cref="Stamp"/> and goes stale with the next edit.</summary>
public sealed class RevisionItem
{
    internal RevisionItem(
        RevisionKind kind,
        TrackedChangeKind? change,
        RevisionTarget target,
        int id,
        string? author,
        DateTimeOffset? date,
        StoryRef story,
        TextPosition position,
        string excerpt,
        RevisionSupport support,
        EditStamp stamp,
        object handle,
        object? owner,
        string? moveName = null)
    {
        Kind = kind;
        Change = change;
        Target = target;
        Id = id;
        Author = author ?? string.Empty;
        Date = date;
        Story = story;
        Position = position;
        Excerpt = excerpt;
        Support = support;
        Stamp = stamp;
        Handle = handle;
        Owner = owner;
        MoveName = moveName;
    }

    /// <summary>What happened. Check <see cref="Target"/> first: <see cref="RevisionKind.Insert"/> and <see cref="RevisionKind.Delete"/> are also used for a <see cref="RevisionTarget.Row"/>, a <see cref="RevisionTarget.CellChange"/> and a <see cref="RevisionTarget.RowItem"/>, not only for <see cref="RevisionTarget.Content"/>.</summary>
    public RevisionKind Kind { get; }

    /// <summary>Insertion, deletion or move of a <see cref="RevisionKind.ParagraphMark"/>; null for the other kinds.</summary>
    public TrackedChangeKind? Change { get; }

    /// <summary>The part of the document the revision is about.</summary>
    public RevisionTarget Target { get; }

    /// <summary>The <c>w:id</c> as read, 0 when absent or not a number.</summary>
    public int Id { get; }

    /// <summary>The author, empty when the file names none (callers show "Unknown author").</summary>
    public string Author { get; }

    public DateTimeOffset? Date { get; }

    public StoryRef Story { get; }

    /// <summary>Where the revision starts: a layout offset into the paragraph's accepted text (<see cref="ParagraphProjection"/> with no field values). A mark is at the end of its paragraph, a property change of a paragraph at 0, a revision of a row or table in its first paragraph. A revision of the body's final section anchors on the body's first paragraph (or a detached empty paragraph) and comes after the other items of the body in <see cref="RevisionScan.Items"/>; one of an unknown row item anchors on a detached empty paragraph that is not in the document.</summary>
    public TextPosition Position { get; }

    /// <summary>At most 60 characters of the changed text, for the interface only (never put into a log or exception).</summary>
    public string Excerpt { get; }

    public RevisionSupport Support { get; internal set; }

    /// <summary>The <see cref="DocumentEdits.Stamp"/> the scan read.</summary>
    public EditStamp Stamp { get; }

    /// <summary>The live object of the model the revision is: the <see cref="TrackedChange"/>, the element of a property bag or grid, or the <see cref="UnknownRowItem"/>. For the editor.</summary>
    internal object Handle { get; }

    /// <summary>The <c>w:name</c> of the move range a <see cref="RevisionTarget.Content"/> moveFrom or moveTo wrapper belongs to (both halves of a pair have the same name), or null for every other revision and for a move wrapper outside a named range.</summary>
    public string? MoveName { get; }

    /// <summary>The object that holds <see cref="Handle"/> (paragraph, row, cell, table, section), or null.</summary>
    internal object? Owner { get; }
}
