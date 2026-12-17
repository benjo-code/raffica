using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// What the edits of a document changed in its body, for a reader that keeps something per block or paragraph (the spell check, the word count): the model's <see cref="EditTracker"/> and the one rule of an edit that cannot be placed.
/// It sees what happens from its making on. UI thread.
/// </summary>
internal sealed class BodyEditReader
{
    private readonly EditTracker _tracker;
    private long _moves;
    private (int Footnotes, int Endnotes) _notes;

    public BodyEditReader(WordDocument model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Model = model;
        _tracker = model.Edits.Track(model.Body.Blocks);
        _moves = model.Edits.Moves;
        _notes = NoteCounts(model);
    }

    public WordDocument Model { get; }

    /// <summary>Whether the content moved since the last take (an edit, an undo, a redo or a field refresh; see <see cref="DocumentEdits.Moves"/>).</summary>
    public bool HasMoved => Model.Edits.Moves != _moves;

    /// <summary>
    /// Takes what changed since the last take. False when the change cannot be placed, so everything kept is to be read again: the edit record is incomplete, the notes were added or removed (every later note reference is renumbered, and
    /// the mark text of a reference is part of the text of its paragraph, which no tracker lists as changed), or the content moved with nothing in the body to show for it (a style change, an undo that put other paragraphs in).
    /// </summary>
    /// <remarks>
    /// An edit of another story (a note, a header, a comment) places itself: no text of the body changed. Page numbers: the result of a PAGE or NUMPAGES field is the layout's and changes with the pagination, not with an edit of its
    /// paragraph; that is not covered (see the known limits).
    /// </remarks>
    public bool TryTake(out EditTracker.Changes changes)
    {
        changes = _tracker.Take();
        var notes = NoteCounts(Model);
        var moves = Model.Edits.Moves;
        var notesChanged = notes != _notes;
        var moved = moves != _moves;
        _notes = notes;
        _moves = moves;
        return !notesChanged && changes.Complete && (changes.Dirty.Count > 0 || changes.NestedChanged || changes.OtherStoryChanged || !moved);
    }

    private static (int Footnotes, int Endnotes) NoteCounts(WordDocument model) => (model.Footnotes?.Notes.Count ?? 0, model.Endnotes?.Notes.Count ?? 0);
}
