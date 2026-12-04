namespace Raffica.Write.Model;

/// <summary>
/// What changed in the body since the last <see cref="Take"/>, for a reader that keeps something derived from the top-level blocks (the recovery snapshot keeps their serialized
/// form). The editor reports every model change twice: <see cref="DocumentEdits.Raise"/> or <see cref="DocumentEdits.Restore"/> (the revision moved) and
/// <see cref="DocumentEdits.Attribute"/> (the block ranges that moved it). A change that was raised and not attributed makes the answer incomplete, so a reader must then start from nothing.
/// </summary>
/// <remarks>
/// <b>Threads.</b> The editor writes on the editing (UI) thread; the reader takes under the edit lease, so no edit runs while it does and the lease hand-over orders the memory.
/// </remarks>
public sealed class EditTracker
{
    private readonly IList<Block> _body;
    private readonly HashSet<Block> _dirty = new(ReferenceEqualityComparer.Instance);
    private int _raised;
    private int _attributed;
    private bool _nested;
    private bool _otherStory;
    private readonly HashSet<Block> _nestedDirty = new(ReferenceEqualityComparer.Instance);

    internal EditTracker(IList<Block> body) => _body = body;

    /// <summary>What <see cref="Take"/> found.</summary>
    /// <param name="Complete">Every raise since the last take was attributed. When false nothing else is to be trusted.</param>
    /// <param name="Dirty">The top-level blocks that stand in a changed range of the body now (a removed block is not in it).</param>
    /// <param name="NestedChanged">A block list inside a top-level block (a table cell, a content control) changed: any top-level block that is not a paragraph may have changed.</param>
    public sealed record Changes(bool Complete, IReadOnlySet<Block> Dirty, bool NestedChanged)
    {
        /// <summary>The blocks inside a nested block list of the body (a table cell, a content control) that stand in a changed range now; with <see cref="NestedChanged"/> it says which nested blocks changed.</summary>
        public IReadOnlySet<Block> NestedDirty { get; init; } = new HashSet<Block>();

        /// <summary>A block list of another story (a note, a header, a footer, a comment) changed: no text of the body changed with it (a note added or removed is told by the notes themselves).</summary>
        public bool OtherStoryChanged { get; init; }
    }

    /// <summary>Returns what changed since the last take (or since the tracker was made) and starts over.</summary>
    public Changes Take()
    {
        var result = new Changes(_raised == _attributed, new HashSet<Block>(_dirty, ReferenceEqualityComparer.Instance), _nested) { NestedDirty = new HashSet<Block>(_nestedDirty, ReferenceEqualityComparer.Instance), OtherStoryChanged = _otherStory };
        _nestedDirty.Clear();
        _otherStory = false;
        _dirty.Clear();
        _raised = 0;
        _attributed = 0;
        _nested = false;
        return result;
    }

    internal void Raised() => _raised++;

    internal void Attributed(IReadOnlyList<BlockChange> changes)
    {
        _attributed++;
        MarkDirty(changes);
    }

    internal void AttributedDerived(IReadOnlyList<BlockChange> changes) => MarkDirty(changes);

    private void MarkDirty(IReadOnlyList<BlockChange> changes)
    {
        foreach (var change in changes)
        {
            if (ReferenceEquals(change.Container, _body))
            {
                var end = Math.Min(change.First + change.Added, _body.Count);
                for (var i = Math.Max(0, change.First); i < end; i++)
                {
                    _dirty.Add(_body[i]);
                }
            }
            else if (change.Story.Kind == StoryKind.Body)
            {
                _nested = true;
                var nestedEnd = Math.Min(change.First + change.Added, change.Container.Count);
                for (var i = Math.Max(0, change.First); i < nestedEnd; i++)
                {
                    _nestedDirty.Add(change.Container[i]);
                }
            }
            else
            {
                _otherStory = true;
            }
        }
    }
}
