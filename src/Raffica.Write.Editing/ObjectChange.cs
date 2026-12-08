using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// A comment as the history keeps it: the <paramref name="Comment"/> object (with its <c>w14:paraId</c> on its last paragraph, its extended state, done and parent, and its author and date) and the place
/// <paramref name="Index"/> it has in the list of the comments part (in the list as it stands <em>after</em> the operation for a comment that was added, and as it stood <em>before</em> it for one that was removed).
/// <b>The object is never changed after a step holds it:</b> an operation that changes a comment (a new text, resolved, a reply that gives its root a key) removes the old object and adds a changed copy at the same index,
/// so an undo puts the very object back that was there.
/// </summary>
public sealed record CommentSnapshot(Comment Comment, int Index);

/// <summary>
/// The document objects (as opposed to blocks, styles and sections) an operation, an undo or a redo added to or removed from the document: footnotes and endnotes
/// (<paramref name="NotesAdded"/> and <paramref name="NotesRemoved"/> are the live note objects, never copies; a note's kind of part is read from its element name, see <see cref="NoteType"/>),
/// picture parts (<paramref name="MediaAdded"/> and <paramref name="MediaRemoved"/>, empty until pictures can be inserted) and comments (<see cref="CommentsAdded"/> and <see cref="CommentsRemoved"/>, see <see cref="CommentSnapshot"/>).
/// The media lists are informational for the history:
/// undo and redo never call <see cref="MediaStore.Remove"/> or <see cref="MediaStore.Add"/> (the history <em>dropping</em> a step is another thing: <see cref="EditHistory"/> removes the entries of dropped steps that nothing refers to any more, see its pruning), because a save writes a picture only when the document still refers to its relationship id (an undone
/// picture leaves no part, and a redo finds its bytes in the store again). The history keeps the change in its step and applies it, or its
/// <see cref="Inverse"/>, with the block swap of the step, so a reference and its note, or a comment and its markers, come and go together.
/// </summary>
public sealed record ObjectChange(IReadOnlyList<Note> NotesAdded, IReadOnlyList<Note> NotesRemoved, IReadOnlyList<MediaRef> MediaAdded, IReadOnlyList<MediaRef> MediaRemoved)
{
    /// <summary>The comments the operation added (their index is that of the list after it), in the order of their index.</summary>
    public IReadOnlyList<CommentSnapshot> CommentsAdded { get; init; } = [];

    /// <summary>The comments the operation removed (their index is that of the list before it), in the order of their index.</summary>
    public IReadOnlyList<CommentSnapshot> CommentsRemoved { get; init; } = [];

    /// <summary>True when the operation made the comments part (the document had none): an undo takes the then empty part away again, a redo makes it.</summary>
    public bool CommentsPartMade { get; init; }

    /// <summary>True when nothing was added or removed.</summary>
    public bool IsEmpty => NotesAdded.Count == 0 && NotesRemoved.Count == 0 && MediaAdded.Count == 0 && MediaRemoved.Count == 0 && CommentsAdded.Count == 0 && CommentsRemoved.Count == 0;

    /// <summary>What an undo of this change does: what was added is removed and the other way round.</summary>
    public ObjectChange Inverse => new(NotesRemoved, NotesAdded, MediaRemoved, MediaAdded)
    {
        CommentsAdded = CommentsRemoved,
        CommentsRemoved = CommentsAdded,
        CommentsPartMade = CommentsPartMade,
    };

    /// <summary>The kind of notes part a note belongs to, from the name of its element (<c>w:endnote</c> is an endnote, anything else a footnote).</summary>
    public static NoteType TypeOf(Note note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return note.Content.Root.Name.LocalName == "endnote" ? NoteType.Endnote : NoteType.Footnote;
    }

    // True when the change can be applied to the document as it is now: every note and comment to remove is in its part (by reference).
    internal bool CanApply(WordDocument document, bool undo)
    {
        var remove = undo ? NotesAdded : NotesRemoved;
        foreach (var note in remove)
        {
            var collection = TypeOf(note) == NoteType.Endnote ? document.Endnotes : document.Footnotes;
            if (collection is null || !collection.Notes.Any(n => ReferenceEquals(n, note)))
            {
                return false;
            }
        }

        foreach (var snapshot in undo ? CommentsAdded : CommentsRemoved)
        {
            if (document.Comments is not { } comments || !comments.Comments.Any(c => ReferenceEquals(c, snapshot.Comment)))
            {
                return false;
            }
        }

        return true;
    }

    // Removes the notes the step added (undo) or removed (redo: the ones the operation removed) and puts back the others; a note comes back at the place that keeps the ids in order.
    internal void Apply(WordDocument document, bool undo)
    {
        var remove = undo ? NotesAdded : NotesRemoved;
        var add = undo ? NotesRemoved : NotesAdded;
        foreach (var note in remove)
        {
            var collection = TypeOf(note) == NoteType.Endnote ? document.Endnotes : document.Footnotes;
            for (var i = 0; collection is not null && i < collection.Notes.Count; i++)
            {
                if (ReferenceEquals(collection.Notes[i], note))
                {
                    collection.Notes.RemoveAt(i);
                    break;
                }
            }
        }

        foreach (var note in add)
        {
            var collection = NotesParts.Ensure(document, TypeOf(note));
            var at = 0;
            while (at < collection.Notes.Count && collection.Notes[at].Id <= note.Id)
            {
                at++;
            }

            collection.Notes.Insert(at, note);
        }

        ApplyComments(document, undo);
    }

    // The comments the step added come out (undo) or go in (redo) by reference; the others do the opposite. The ones that go in are put at their index in ascending order, so a list that has all the others in their old order
    // is the list as it was. An undo of the operation that made the part takes the empty part away.
    private void ApplyComments(WordDocument document, bool undo)
    {
        var remove = undo ? CommentsAdded : CommentsRemoved;
        var add = undo ? CommentsRemoved : CommentsAdded;
        if (remove.Count == 0 && add.Count == 0)
        {
            return;
        }

        if (document.Comments is { } existing)
        {
            foreach (var snapshot in remove)
            {
                existing.Remove(snapshot.Comment);
            }
        }

        if (add.Count > 0)
        {
            var collection = CommentParts.Ensure(document);
            foreach (var snapshot in add.OrderBy(s => s.Index))
            {
                collection.Comments.Insert(Math.Clamp(snapshot.Index, 0, collection.Comments.Count), snapshot.Comment);
            }
        }

        if (undo && CommentsPartMade && document.Comments is { Comments.Count: 0 })
        {
            document.Comments = null;
        }
    }
}
