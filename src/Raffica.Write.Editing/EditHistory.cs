using System.Text;
using System.Xml.Linq;
using Raffica.Write.Model;

namespace Raffica.Write.Editing;

/// <summary>
/// How much the history may keep. The oldest steps go first; the newest step is always kept, even when it alone is over
/// <paramref name="MaxBytes"/>. A step's size counts text and property bags of its snapshots only (see <see cref="EditHistory"/>).
/// </summary>
public sealed record HistoryLimits(int MaxSteps, long MaxBytes)
{
    /// <summary>
    /// 1000 steps and 16 MiB of snapshot estimate. On the generated thesis a paragraph's snapshot is about 2.2 KB (median; 4 KB at most),
    /// so a typing step (before and after) is about 4.4 KB and 1000 of them about 4.4 MB; the whole body is 3.6 MB estimated (5.3 MB
    /// real, the estimate is about 70 percent of the heap), so the byte limit holds four select-all deletes of the thesis.
    /// </summary>
    public static HistoryLimits Default { get; } = new(1000, 16L * 1024 * 1024);
}

/// <summary>
/// One linear undo and redo history for a document, across all of its stories. A step is the <see cref="BlockChange"/> of one
/// editing operation: clones of the blocks before and after, the story, the place of the list of blocks, the caret before and after and
/// the document revision at both ends. A replace is one step of many such places (<c>RecordBatch</c>). <see cref="UnknownContent"/> is shared with the document, never copied.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every edit of the document must go through the history's editor.</b> The history checks <see cref="DocumentEdits.Revision"/> before
/// it records, undoes or redoes: when the document was changed by anything else (the revision is not the one the history left it at),
/// the history is dropped and starts again, so a step is never applied to a document it does not fit.
/// </para>
/// <para>
/// Undo and redo put <em>clones</em> into the document, and every position of a step is an index, never an object: after an undo the
/// document holds objects it did not hold before, and the caret of the returned <see cref="EditResult"/> is the restored paragraph.
/// A list of blocks is named by its story and a path from the story's blocks (a block index, then the row items down to a cell, and so
/// on), resolved against the document at the time of the undo; so a step in a table cell still finds its cell after the undo of a
/// structural edit replaced the table by a clone. The blocks of the <see cref="BlockChange.OldBlocks"/> of an undo or redo are the
/// history's own snapshots (a move's OldBlocks are the live pre-move objects, never mutate them): callers must not change them.
/// </para>
/// <para>
/// <b>Coalescing.</b> Typing joins the previous step when all of this holds: the operation is an insert that replaced no selection and
/// has one line (no paragraph break); the text consists of letters and digits only; the previous step is the newest one, itself a
/// typing step, and nothing touched the document or the history since (no other operation, undo, redo or save on the
/// previous step's revision); the caret is where that step ended, in the same list of blocks; and less than two seconds passed since
/// the previous keystroke; and the text takes the same pending format as that step (none, or the same list), so a format command given in
/// between, like Ctrl+B, ends the step and the next character starts a new one, as in Word. Text with any other character (a blank,
/// punctuation, a tab) starts a new step, which following letters join: "hello world" is the steps "hello" and " world".
/// </para>
/// </remarks>
public sealed class EditHistory
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2);

    // Nudges of one picture within this time of the previous one are one step.
    private static readonly TimeSpan NudgePause = TimeSpan.FromSeconds(1);

    private readonly WordDocument _document;
    private readonly TimeProvider _time;
    private readonly HistoryLimits _limits;
    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    private long _undoBytes;
    private int _expected;
    private Step? _open;
    private IList<Block>? _openContainer;
    private long _openStamp;

    // The pictures a dropped step added: candidates for removal from the store (the redo stack cut by a new edit, the history cleared, the oldest steps trimmed). Only a step that carries media
    // is looked at, so typing pays a count check and nothing else.
    private readonly Dictionary<string, MediaRef> _dropped = new(StringComparer.Ordinal);

    // Candidates that were still referenced when their step was dropped (the document holds the picture, or a remaining step does). They are looked at again when a step that refers to one is dropped
    // (its snapshots are scanned for these ids only, which costs one paragraph's XML for a typing step) and when the history is cleared.
    private readonly Dictionary<string, MediaRef> _held = new(StringComparer.Ordinal);

    public EditHistory(WordDocument document, TimeProvider time, HistoryLimits limits)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(limits);
        _document = document;
        _time = time;
        _limits = limits;
        _expected = document.Edits.Revision;
    }

    public bool CanUndo
    {
        get
        {
            Validate();
            return _undo.Count > 0;
        }
    }

    public bool CanRedo
    {
        get
        {
            Validate();
            return _redo.Count > 0;
        }
    }

    /// <summary>The number of steps that can be undone.</summary>
    public int UndoCount
    {
        get
        {
            Validate();
            return _undo.Count;
        }
    }

    /// <summary>The estimated size of the steps that can be undone (text and property bags of their snapshots).</summary>
    public long UndoBytes
    {
        get
        {
            Validate();
            return _undoBytes;
        }
    }

    /// <summary>
    /// Undoes the newest step: the blocks it added are replaced by the ones it removed and the document's revision is set back to the one the step
    /// started from. The caret is where it was before the step. Null when there is nothing to undo.
    /// </summary>
    public EditResult? Undo()
    {
        Validate();
        if (_undo.Count == 0)
        {
            return null;
        }

        var step = _undo[^1];
        if (step.Move is not null)
        {
            return StepMove(step, undo: true);
        }

        if (step.Batch is not null)
        {
            return StepBatch(step, undo: true);
        }

        var derivedUndone = RevertDerived(step, out var complete);
        if (!complete)
        {
            return RollBackDerived(step, derivedUndone);
        }

        if (Resolve(step) is not { } container || !Fits(container, step.First, step.New.Length) || !SectionsApplicable(step, undo: true) || !ObjectsApplicable(step, undo: true) || !TrySwapStyle(step, undo: true))
        {
            return RollBackDerived(step, derivedUndone);
        }

        Swap(container, step.First, step.New.Length, step.Old, step.Sections?.CarriersBefore);
        SwapSections(step, undo: true);
        step.Objects?.Apply(_document, undo: true);
        _undo.RemoveAt(_undo.Count - 1);
        _undoBytes -= step.Bytes;
        _redo.Add(step);
        _document.Edits.Restore(step.StartRevision);
        _expected = step.StartRevision;
        _open = null;
        var undone = Finish(step, container, step.Before, step.New.Length, step.Old.Length, step.New, step.Objects?.Inverse);
        undone.Attribute(_document);
        return WithDerived(undone, derivedUndone, derivedFirst: true);
    }

    /// <summary>Redoes the step that was undone last. Null when there is nothing to redo.</summary>
    public EditResult? Redo()
    {
        Validate();
        if (_redo.Count == 0)
        {
            return null;
        }

        var step = _redo[^1];
        if (step.Move is not null)
        {
            return StepMove(step, undo: false);
        }

        if (step.Batch is not null)
        {
            return StepBatch(step, undo: false);
        }

        if (Resolve(step) is not { } container || !Fits(container, step.First, step.Old.Length) || !SectionsApplicable(step, undo: false) || !ObjectsApplicable(step, undo: false) || !TrySwapStyle(step, undo: false))
        {
            Clear();
            return null;
        }

        Swap(container, step.First, step.Old.Length, step.New, step.Sections?.CarriersAfter);
        SwapSections(step, undo: false);
        step.Objects?.Apply(_document, undo: false);
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(step);
        _undoBytes += step.Bytes;
        _document.Edits.Restore(step.EndRevision);
        _expected = step.EndRevision;
        _open = null;
        var redone = Finish(step, container, step.After, step.Old.Length, step.New.Length, step.Old, step.Objects);
        redone.Attribute(_document);
        return WithDerived(redone, ReplayDerived(step), derivedFirst: false);
    }

    /// <summary>Forgets every step (the file was reloaded, or the document was changed outside the history). The pictures only these steps referred to leave the document's picture store (see <see cref="MediaStore.Remove"/>).</summary>
    public void Clear()
    {
        Collect(_undo, _undo.Count);
        Collect(_redo, _redo.Count);
        foreach (var held in _held.Values)
        {
            _dropped[held.RelationshipId] = held;
        }

        _undo.Clear();
        _redo.Clear();
        _undoBytes = 0;
        _open = null;
        _openContainer = null;
        _expected = _document.Edits.Revision;
        PruneMedia();
    }

    // ---- derived records -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Attaches the structural change of a field refresh to the newest step, whatever its kind (every kind is the same step class), so that undo and redo keep the block indices of every older step true: undo reverts
    /// the record before the step's own blocks, redo replays it after them (the same blocks, not a new refresh). A step with a record never takes further typing. The revision is not raised and nothing is recorded as an edit.
    /// <see cref="AttachOutcome.MustWait"/> while a redo is pending, <see cref="AttachOutcome.NothingToProtect"/> when there is no step to carry it. The block lists of the record must be the live lists of the document
    /// and the change already made; the range each change added is cloned now. A record the history cannot place clears the history (nothing can be undone safely across it).
    /// </summary>
    public AttachOutcome AttachDerived(DerivedRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Validate();
        if (_redo.Count > 0)
        {
            return AttachOutcome.MustWait;
        }

        if (_undo.Count == 0 || record.Changes.Count == 0)
        {
            return AttachOutcome.NothingToProtect;
        }

        var entries = new List<DerivedEntry>(record.Changes.Count);
        foreach (var change in record.Changes)
        {
            if (Root(change.Story) is not { } root || PathTo(root, change.Container) is not { } path
                || change.OldBlocks.Count != change.Removed || !Fits(change.Container, change.First, change.Added))
            {
                Clear();
                return AttachOutcome.NothingToProtect;
            }

            entries.Add(new DerivedEntry(change.Story, path, change.First, CloneBlocks(change.OldBlocks), CloneRange(change.Container, change.First, change.Added)));
        }

        var step = _undo[^1];
        var bytes = entries.Sum(e => e.Bytes);
        (step.Derived ??= []).AddRange(entries);
        step.Bytes += bytes;
        _undoBytes += bytes;
        _open = null;
        _openContainer = null;
        Trim();
        return AttachOutcome.Attached;
    }

    // Reverts the records of a step, last to first, and returns the block changes this made, in that order. <paramref name="complete"/> is false when a record no longer fits: the list then holds the records
    // reverted so far (the caller rolls them back). A step without records gives an empty, complete list.
    private List<BlockChange> RevertDerived(Step step, out bool complete)
    {
        var changes = new List<BlockChange>();
        complete = true;
        if (step.Derived is not { } entries)
        {
            return changes;
        }

        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            if (Root(entry.Story) is not { } root || FollowPath(root, entry.Path) is not { } container || !Fits(container, entry.First, entry.New.Length))
            {
                complete = false;
                return changes;
            }

            Swap(container, entry.First, entry.New.Length, entry.Old);
            changes.Add(new BlockChange(entry.Story, container, entry.First, entry.New.Length, entry.Old.Length, CloneBlocks(entry.New)));
        }

        return changes;
    }

    // Replays the records of a step from <paramref name="start"/> on, in the order they were made (the stored blocks, never a new refresh), and stops at the first one that no longer fits.
    private List<BlockChange> ReplayEntries(Step step, int start, out bool complete)
    {
        var changes = new List<BlockChange>();
        complete = true;
        if (step.Derived is not { } entries)
        {
            return changes;
        }

        for (var i = start; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (Root(entry.Story) is not { } root || FollowPath(root, entry.Path) is not { } container || !Fits(container, entry.First, entry.Old.Length))
            {
                complete = false;
                return changes;
            }

            Swap(container, entry.First, entry.Old.Length, entry.New);
            changes.Add(new BlockChange(entry.Story, container, entry.First, entry.Old.Length, entry.New.Length, CloneBlocks(entry.Old)));
        }

        return changes;
    }

    // The redo of a step: its records are replayed after it. A record that no longer fits ends the replay and clears the history; the step itself is already redone and the result tells what was replayed.
    private List<BlockChange> ReplayDerived(Step step)
    {
        var changes = ReplayEntries(step, 0, out var complete);
        if (!complete)
        {
            Clear();
        }

        return changes;
    }

    // An undo that cannot go on after <paramref name="reverted"/> records were reverted (a later record, or the step itself, no longer fits): the reverted records are replayed in their original order so that
    // the document is as it was before the attempt, the history is cleared and null is returned (nothing happened). The swap puts equal clones in the document, so consumers are told through the derived version.
    // If a roll-back replay cannot be applied either, the document is as consistent as the blocks allow and the result carries every change made (no step changes), so that nobody works with stale blocks.
    private EditResult? RollBackDerived(Step step, List<BlockChange> reverted)
    {
        if (reverted.Count == 0)
        {
            Clear();
            return null;
        }

        var back = ReplayEntries(step, step.Derived!.Count - reverted.Count, out var complete);
        List<BlockChange> all = [.. reverted, .. back];
        _document.Edits.RaiseDerived();
        _document.Edits.AttributeDerived(all);
        var root = Root(step.Story);
        var first = root is null ? null : TextEditor.FirstParagraph(root);
        Clear();
        return complete || first is null ? null : new EditResult(new TextPosition(step.Story, first, 0), [], DerivedChanges: all);
    }

    // What an undo or redo did to derived content is told to the document (the trackers mark the blocks dirty, the derived version rises, the revision does not) and handed on in the result for the layout.
    private EditResult WithDerived(EditResult result, List<BlockChange> derived, bool derivedFirst)
    {
        if (derived.Count == 0)
        {
            return result;
        }

        _document.Edits.RaiseDerived();
        _document.Edits.AttributeDerived(derived);
        return result with { DerivedChanges = derived, DerivedFirst = derivedFirst };
    }

    private static Block[] CloneBlocks(IReadOnlyList<Block> blocks)
    {
        var clones = new Block[blocks.Count];
        for (var i = 0; i < clones.Length; i++)
        {
            clones[i] = blocks[i].Clone();
        }

        return clones;
    }

    // ---- pictures of dropped steps --------------------------------------------------------------------------------------------------------

    // The first <count> steps of a list: an index loop, so that trimming one step per edit at the limit allocates no iterator.
    private void Collect(List<Step> steps, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var step = steps[i];
            if (step.Objects is { MediaAdded.Count: > 0 } objects)
            {
                foreach (var media in objects.MediaAdded)
                {
                    _dropped[media.RelationshipId] = media;
                }
            }

            if (_held.Count > 0)
            {
                var unreferenced = new HashSet<string>(_held.Keys, StringComparer.Ordinal);
                MediaReferences.RemoveReferenced(PictureOperations.BlockRoots(step.Old), unreferenced);
                MediaReferences.RemoveReferenced(PictureOperations.BlockRoots(step.New), unreferenced);
                foreach (var id in _held.Keys.Where(k => !unreferenced.Contains(k)).ToList())
                {
                    _dropped[id] = _held[id];
                }
            }
        }
    }

    private void DropRedo()
    {
        if (_redo.Count > 0)
        {
            Collect(_redo, _redo.Count);
            _redo.Clear();
        }
    }

    /// <summary>
    /// Takes the pictures of dropped steps out of <see cref="WordDocument.Media"/> when nothing can bring them back: an entry goes only when no relationship attribute of the current document
    /// (every story the model owns) and none of the remaining steps (their old and new block snapshots, and what they added) refers to its id. An entry that is still referenced is remembered and looked at again
    /// when a step that refers to it is dropped later (its step A was dropped while a delete step B still held a snapshot with it, and B is dropped now). The scan is made only when a dropped step carried a picture or
    /// referred to a remembered one, on the thread of the edit under the edit lease. This is the history <em>dropping</em> a step, never an undo or a redo: those keep every entry (see <see cref="ObjectChange"/>).
    /// Ids are never reused by the store, so a pruned id cannot name another picture later.
    /// <para>
    /// Two notes for whoever extends this. The redo stack is empty right after <see cref="DropRedo"/> (every recording drops it first), so the scan of <c>_redo</c> below matters only for a prune that runs from
    /// <see cref="Clear"/> or a trim with redo steps present; it is kept as the defensive case. And the scan rests on this invariant: <b>pictures exist only in body blocks</b>. It covers the old and new snapshots of
    /// every step, what a step added (<see cref="ObjectChange.MediaAdded"/>) and the whole current model through <see cref="PictureOperations.DrawingRoots"/>; the notes of a step (<see cref="ObjectChange.NotesAdded"/>
    /// and <see cref="ObjectChange.NotesRemoved"/>) and the section carriers are not scanned, so a milestone that allows pictures in notes, headers and footers or comments must extend the scan first (an unscanned
    /// reference would let a picture leave the store while a note still names it).
    /// </para>
    /// </summary>
    private void PruneMedia()
    {
        if (_dropped.Count == 0)
        {
            return;
        }

        var candidates = _dropped.Values.ToList();
        _dropped.Clear();
        if (!_document.HasMedia)
        {
            _held.Clear();
            return;
        }

        var store = _document.Media;
        var unreferenced = candidates.Where(c => store.TryGet(c.RelationshipId) is not null).Select(c => c.RelationshipId).ToHashSet(StringComparer.Ordinal);
        var all = unreferenced.ToHashSet(StringComparer.Ordinal);
        MediaReferences.RemoveReferenced(PictureOperations.DrawingRoots(_document), unreferenced);
        foreach (var step in _undo.Concat(_redo))
        {
            if (unreferenced.Count == 0)
            {
                break;
            }

            if (step.Objects is { MediaAdded.Count: > 0 } objects)
            {
                unreferenced.ExceptWith(objects.MediaAdded.Select(m => m.RelationshipId));
            }

            MediaReferences.RemoveReferenced(PictureOperations.BlockRoots(step.Old), unreferenced);
            MediaReferences.RemoveReferenced(PictureOperations.BlockRoots(step.New), unreferenced);
        }

        foreach (var media in candidates)
        {
            if (!all.Contains(media.RelationshipId))
            {
                _held.Remove(media.RelationshipId);
            }
            else if (unreferenced.Contains(media.RelationshipId))
            {
                store.Remove(media);
                _held.Remove(media.RelationshipId);
            }
            else
            {
                _held[media.RelationshipId] = media;
            }
        }
    }

    /// <summary>
    /// Records the operation that just ran (see <see cref="RecordCore"/>) and then takes the pictures of the steps this dropped out of the document's picture store (<see cref="PruneMedia"/>).
    /// <paramref name="typed"/> is the inserted text when the operation was an insert without a selection and without a line break, else null.
    /// </summary>
    internal void Record(EditResult result, Point before, int revisionBefore, string? typed, object? typingFormat = null, bool keepsBodySelection = false, Point? after = null, object? nudge = null)
    {
        RecordCore(result, before, revisionBefore, typed, typingFormat, keepsBodySelection, after, nudge);
        PruneMedia();
    }

    /// <summary>
    /// Records a replace (or the resolution of revisions) as one step: for every <see cref="BlockChange"/> of the result the story, the path of the list, the place and clones of the blocks before and after. <paramref name="before"/> is
    /// the caret before the operation and <see cref="EditResult.Caret"/> the one after, both in the list of the first change. Undo puts every block back, redo replays them; the step never takes typing and counts against
    /// <see cref="HistoryLimits"/> with all its blocks. A change the history cannot place clears the history.
    /// <para>
    /// A change may replace any number of blocks by any number (a merge of paragraphs removes more than it adds), and the changes are <b>sequential and in document order</b>: a change names its place in the list as it stands after the
    /// changes before it in the result were applied, which is also its place in the list now (nothing behind it moved it), so the new blocks are read from there. Redo applies the changes in order, undo in reverse order.
    /// A list's path counts the blocks it stands behind, so when changes that remove blocks come before a table the path of its cells is not the same before the operation as after it:
    /// <paramref name="startPaths"/> gives the path of each changed list taken <b>before</b> the operation (<see cref="PathsBefore"/>); redo finds its lists by them, undo by the paths of now. Without
    /// it (a replace changes no number of blocks) the paths of now serve both.
    /// </para>
    /// </summary>
    internal void RecordBatch(EditResult result, Point before, int revisionBefore, IReadOnlyDictionary<IList<Block>, int[]>? startPaths = null)
    {
        var changes = result.Changes;
        if (changes.Count == 0)
        {
            return;
        }

        // One walk of each story gives the paths of all its lists: a walk for each change would cost the story times the changes.
        var paths = new Dictionary<IList<Block>, int[]>(ReferenceEqualityComparer.Instance);
        var stories = new StoryLookup(_document);
        foreach (var story in changes.GroupBy(change => change.Story))
        {
            if (stories.TryBlocks(story.Key) is not { } root)
            {
                Clear();
                return;
            }

            var wanted = new HashSet<IList<Block>>(story.Select(change => change.Container), ReferenceEqualityComparer.Instance);
            PathsOf(root, wanted, [], paths);
        }

        var places = new BatchPlace[changes.Count];
        var oldBlocks = new List<Block>(changes.Count);
        var addedBlocks = new List<Block>(changes.Count);
        for (var i = 0; i < changes.Count; i++)
        {
            var change = changes[i];
            if (change.OldBlocks.Count != change.Removed || change.Added < 0 || !paths.TryGetValue(change.Container, out var path) || !Fits(change.Container, change.First, change.Added))
            {
                Clear();
                return;
            }

            int[]? start = path;
            if (startPaths is not null && !startPaths.TryGetValue(change.Container, out start))
            {
                Clear();
                return;
            }

            places[i] = new BatchPlace(change.Story, path, change.First, change.Removed, change.Added, start);
            oldBlocks.AddRange(change.OldBlocks);
            for (var k = 0; k < change.Added; k++)
            {
                addedBlocks.Add(change.Container[change.First + k].Clone());
            }
        }

        var old = oldBlocks.ToArray();
        var added = addedBlocks.ToArray();

        var endRevision = _document.Edits.Revision;
        DropRedo();
        var step = new Step(places[0].Story, places[0].Path, places[0].Index, old, added, before, new Point(places[CaretPlace(places)].Index, result.Caret.Offset), revisionBefore, endRevision)
        {
            Batch = places,
            Objects = result.Objects,
            Sections = result.Sections,
        };
        step.Bytes = SizeOf(old) + SizeOf(added) + SizeOf(step.Objects) + SizeOf(step.Sections);
        _undo.Add(step);
        _undoBytes += step.Bytes;
        _expected = endRevision;
        _open = null;
        _openContainer = null;
        Trim();
        PruneMedia();
    }

    /// <summary>
    /// The path of each of the given lists of blocks as the document holds them now, to be taken before an operation that changes how many blocks come before a list and given to <see cref="RecordBatch"/> as its start paths;
    /// null when a story or a list cannot be found (the operation then runs without a history step to rely on).
    /// </summary>
    internal Dictionary<IList<Block>, int[]>? PathsBefore(IEnumerable<(StoryRef Story, IList<Block> Container)> lists)
    {
        var found = new Dictionary<IList<Block>, int[]>(ReferenceEqualityComparer.Instance);
        var stories = new StoryLookup(_document);
        foreach (var story in lists.GroupBy(list => list.Story))
        {
            if (stories.TryBlocks(story.Key) is not { } root)
            {
                return null;
            }

            var wanted = new HashSet<IList<Block>>(story.Select(list => list.Container), ReferenceEqualityComparer.Instance);
            PathsOf(root, wanted, [], found);
            if (wanted.Any(list => !found.ContainsKey(list)))
            {
                return null;
            }
        }

        return found;
    }

    // Undo or redo of a replace or of resolved revisions: every place is found and checked before the first block is swapped, so the step applies all or nothing. Redo walks the places in order and finds each list by its
    // path from before the operation, undo walks them in reverse order and finds each list by its path from after it (see RecordBatch); a place that replaces other numbers of blocks is checked against the size its list will
    // have at that moment.
    private EditResult? StepBatch(Step step, bool undo)
    {
        var derivedUndone = new List<BlockChange>();
        if (undo)
        {
            derivedUndone = RevertDerived(step, out var complete);
            if (!complete)
            {
                return RollBackDerived(step, derivedUndone);
            }
        }

        var places = step.Batch!;
        var containers = new IList<Block>[places.Length];
        var stories = new StoryLookup(_document);
        for (var i = 0; i < places.Length; i++)
        {
            if (stories.TryBlocks(places[i].Story) is not { } root || FollowPath(root, undo ? places[i].Path : places[i].StartPath) is not { } container)
            {
                return RollBackDerived(step, derivedUndone);
            }

            containers[i] = container;
        }

        // The blocks of each place in the flat lists of the step.
        var oldAt = new int[places.Length];
        var newAt = new int[places.Length];
        for (int i = 0, o = 0, n = 0; i < places.Length; i++)
        {
            (oldAt[i], newAt[i]) = (o, n);
            o += places[i].Removed;
            n += places[i].Added;
        }

        var order = undo ? Enumerable.Range(0, places.Length).Reverse().ToArray() : Enumerable.Range(0, places.Length).ToArray();
        var sizes = new Dictionary<IList<Block>, int>(ReferenceEqualityComparer.Instance);
        foreach (var i in order)
        {
            var (present, replacing) = undo ? (places[i].Added, places[i].Removed) : (places[i].Removed, places[i].Added);
            var size = sizes.TryGetValue(containers[i], out var known) ? known : containers[i].Count;
            if (places[i].Index < 0 || places[i].Index + present > size)
            {
                return RollBackDerived(step, derivedUndone);
            }

            sizes[containers[i]] = size - present + replacing;
        }

        if (!ObjectsApplicable(step, undo) || !SectionsApplicable(step, undo))
        {
            return RollBackDerived(step, derivedUndone);
        }

        var changes = new List<BlockChange>(places.Length);
        foreach (var i in order)
        {
            var place = places[i];
            var oldBlocks = new ArraySegment<Block>(step.Old, oldAt[i], place.Removed).ToArray();
            var newBlocks = new ArraySegment<Block>(step.New, newAt[i], place.Added).ToArray();
            var (leaving, entering) = undo ? (newBlocks, oldBlocks) : (oldBlocks, newBlocks);
            Swap(containers[i], place.Index, leaving.Length, entering);
            changes.Add(new BlockChange(place.Story, containers[i], place.Index, leaving.Length, entering.Length, leaving));
        }

        SwapSections(step, undo);
        step.Objects?.Apply(_document, undo);
        if (undo)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _undoBytes -= step.Bytes;
            _redo.Add(step);
        }
        else
        {
            _redo.RemoveAt(_redo.Count - 1);
            _undo.Add(step);
            _undoBytes += step.Bytes;
        }

        var revision = undo ? step.StartRevision : step.EndRevision;
        _document.Edits.Restore(revision);
        _expected = revision;
        _open = null;
        var caret = undo ? step.Before : step.After;
        var at = CaretPlace(places);
        // A place is named as its list stands after the places before it: where the blocks of the list stand once all are undone, the places before it in the same list (which removed or added blocks) have to be added back.
        var shift = 0;
        for (var j = 0; undo && j < at; j++)
        {
            if (ReferenceEquals(containers[j], containers[at]))
            {
                shift += places[j].Removed - places[j].Added;
            }
        }

        // A table (a place that holds one) puts the caret in its first paragraph.
        var caretIndex = places[at].Index + shift;
        var offset = caret.Offset;
        var block = caretIndex >= 0 && caretIndex < containers[at].Count ? containers[at][caretIndex] : null;
        var paragraph = block as Paragraph;
        if (paragraph is null)
        {
            paragraph = (block is null ? null : TextEditor.FirstParagraph([block])) ?? TextEditor.FirstParagraph(containers[at]) ?? throw new InvalidOperationException("The restored block is not a paragraph.");
            offset = 0;
        }

        var result = new EditResult(new TextPosition(places[at].Story, paragraph, offset), changes, Objects: undo ? step.Objects?.Inverse : step.Objects, Sections: step.Sections, Batch: true);
        result.Attribute(_document);
        return WithDerived(result, undo ? derivedUndone : ReplayDerived(step), derivedFirst: undo);
    }

    // The place that holds the caret of a batch step: the first that replaces blocks by blocks (a place that only removes some, an unknown block, has no paragraph to hold it), the first place when there is none.
    private static int CaretPlace(BatchPlace[] places)
    {
        var at = Array.FindIndex(places, place => place.Removed > 0 && place.Added > 0);
        return at < 0 ? 0 : at;
    }

    // The paths (see PathTo) of every wanted list of blocks below the list, found in one walk.
    private static void PathsOf(IList<Block> blocks, HashSet<IList<Block>> wanted, List<int> path, Dictionary<IList<Block>, int[]> found)
    {
        if (wanted.Contains(blocks))
        {
            found[blocks] = [.. path];
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            path.Add(i);
            switch (blocks[i])
            {
                case Table table:
                    PathsOfItems(table.Rows, wanted, path, found);
                    break;
                case ContentControlBlock control:
                    PathsOf(control.Content, wanted, path, found);
                    break;
                default:
                    break;
            }

            path.RemoveAt(path.Count - 1);
        }
    }

    private static void PathsOfItems(IList<RowItem> items, HashSet<IList<Block>> wanted, List<int> path, Dictionary<IList<Block>, int[]> found)
    {
        for (var i = 0; i < items.Count; i++)
        {
            path.Add(i);
            switch (items[i])
            {
                case TableCell cell:
                    PathsOf(cell.Blocks, wanted, path, found);
                    break;
                case TableRow row:
                    PathsOfItems(row.Items, wanted, path, found);
                    break;
                default:
                    break;
            }

            path.RemoveAt(path.Count - 1);
        }
    }

    /// <summary>The place in a list of blocks a caret has: the index of its paragraph and the offset.</summary>
    internal readonly record struct Point(int Index, int Offset);

    /// <summary>The revision to hand to <see cref="Record"/> as <c>revisionBefore</c>: the history drops its steps first when the document changed behind its back.</summary>
    internal int BeginOperation()
    {
        Validate();
        return _document.Edits.Revision;
    }

    // The recording itself: the step is made, coalesced into the open typing step or pushed, and the history is trimmed; the pictures of what it dropped are taken out by <see cref="Record"/>.
    private void RecordCore(EditResult result, Point before, int revisionBefore, string? typed, object? typingFormat = null, bool keepsBodySelection = false, Point? after = null, object? nudge = null)
    {
        if (result.Changes.Count > 1 || (result.Changes.Count == 0 && result.Style is null && result.Sections is null && result.Objects is null))
        {
            return;
        }

        if (result.Move is { } move)
        {
            RecordMove(result, move, revisionBefore);
            return;
        }

        if (result.Changes.Count == 0)
        {
            RecordStyleOnly(result, before, revisionBefore);
            return;
        }

        var change = result.Changes[0];
        // The caret of a step may lie in another story than its block change (a note inserted from the body): the step then names the place after the edit itself.
        var index = after is null ? change.Container.IndexOf(result.Caret.Paragraph) : 0;
        if (Root(change.Story) is not { } root || PathTo(root, change.Container) is not { } path || index < 0)
        {
            Clear();
            return;
        }

        var landing = after ?? new Point(index, result.Caret.Offset);
        var newBlocks = CloneRange(change.Container, change.First, change.Added);
        var stamp = _time.GetTimestamp();
        var endRevision = _document.Edits.Revision;
        DropRedo();

        var plain = result.Style is null && result.Sections is null && result.Objects is null;
        if (plain && ((typed is not null && IsWord(typed)) || nudge is not null) && CanJoin(change, before, stamp, revisionBefore, typingFormat, nudge))
        {
            var step = _open!;
            _undoBytes -= step.Bytes;
            step.New = newBlocks;
            step.After = landing;
            step.EndRevision = endRevision;
            step.Bytes = SizeOf(step.Old) + SizeOf(newBlocks);
            _undoBytes += step.Bytes;
            _openStamp = stamp;
            _expected = endRevision;
            return;
        }

        var added = new Step(change.Story, path, change.First, change.OldBlocks.ToArray(), newBlocks, before, landing, revisionBefore, endRevision)
        {
            Style = result.Style,
            Sections = result.Sections,
            Objects = result.Objects,
            TypingFormat = typed is not null && plain ? typingFormat : null,
            NudgeKey = plain ? nudge : null,
            KeepsBodySelection = keepsBodySelection,
        };
        added.Bytes = SizeOf(added.Old) + SizeOf(added.New) + SizeOf(added.Style) + SizeOf(added.Sections) + SizeOf(added.Objects);
        _undo.Add(added);
        _undoBytes += added.Bytes;
        _expected = endRevision;
        if ((typed is not null || nudge is not null) && plain)
        {
            _open = added;
            _openContainer = change.Container;
            _openStamp = stamp;
        }
        else
        {
            _open = null;
            _openContainer = null;
        }

        Trim();
    }

    // A move of top-level blocks: the step holds indices only (no block is cloned, the blocks are the document's own objects), so it costs next to nothing and never joins typing.
    private void RecordMove(EditResult result, BlockMove move, int revisionBefore)
    {
        var change = result.Changes[0];
        if (Root(move.Story) is not { } root || !ReferenceEquals(root, change.Container))
        {
            Clear();
            return;
        }

        var endRevision = _document.Edits.Revision;
        DropRedo();
        var step = new Step(move.Story, [], move.First, [], [], default, default, revisionBefore, endRevision)
        {
            Move = move,
            Bytes = 64,
        };
        _undo.Add(step);
        _undoBytes += step.Bytes;
        _expected = endRevision;
        _open = null;
        _openContainer = null;
        Trim();
    }

    // Undo or redo of a move: the same rotation (or its inverse) on the same objects, the revision set back like any step's.
    private EditResult? StepMove(Step step, bool undo)
    {
        var forward = step.Move!;
        var move = undo ? forward.Inverse : forward;
        var derivedUndone = new List<BlockChange>();
        if (undo)
        {
            derivedUndone = RevertDerived(step, out var complete);
            if (!complete)
            {
                return RollBackDerived(step, derivedUndone);
            }
        }

        if (Resolve(step) is not { } container || !move.IsValidFor(container.Count))
        {
            return RollBackDerived(step, derivedUndone);
        }

        var old = move.ApplyTo(container);
        if (undo)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _undoBytes -= step.Bytes;
            _redo.Add(step);
        }
        else
        {
            _redo.RemoveAt(_redo.Count - 1);
            _undo.Add(step);
            _undoBytes += step.Bytes;
        }

        var revision = undo ? step.StartRevision : step.EndRevision;
        _document.Edits.Restore(revision);
        _expected = revision;
        _open = null;
        var result = move.ResultIn(container, old);
        result.Attribute(_document);
        return WithDerived(result, undo ? derivedUndone : ReplayDerived(step), derivedFirst: undo);
    }

    // A style change without a block change (the paragraph held nothing to move, or a switch that touches styles only): the step has no blocks, only the caret and the style swap.
    // The caret paragraph's own container is the step's container, so undo and redo put the caret back in that paragraph.
    private void RecordStyleOnly(EditResult result, Point before, int revisionBefore)
    {
        var story = result.Caret.Story;
        if (Root(story) is not { } root)
        {
            Clear();
            return;
        }

        // The caret paragraph may sit in a table cell or a content control: the step keeps the path of its container, like a block step does.
        if (TextEditor.FindIn(root, result.Caret.Paragraph) is not { } found || PathTo(root, found.Container) is not { } path)
        {
            Clear();
            return;
        }

        var endRevision = _document.Edits.Revision;
        DropRedo();
        var step = new Step(story, path, 0, [], [], before, new Point(found.Index, result.Caret.Offset), revisionBefore, endRevision)
        {
            Style = result.Style,
            Sections = result.Sections,
            Objects = result.Objects,
        };
        step.Bytes = SizeOf(step.Style) + SizeOf(step.Sections) + SizeOf(step.Objects);
        _undo.Add(step);
        _undoBytes += step.Bytes;
        _expected = endRevision;
        _open = null;
        _openContainer = null;
        Trim();
    }

    // Puts the styles of the step (the style and its companions) into the sheet in place: Old on undo, New on redo, all of them or none. False (nothing changed) when the sheet or one style is gone.
    private bool TrySwapStyle(Step step, bool undo)
    {
        if (step.Style is not { } change)
        {
            return true;
        }

        var sheet = _document.Styles;
        if (sheet is null)
        {
            return false;
        }

        // All or nothing: every style of the step must still be there before the first one is swapped.
        var swaps = new List<(Style Current, Style Replacement)>();
        foreach (var item in change.All)
        {
            if (sheet.Find(item.New.Id) is not { } current)
            {
                return false;
            }

            swaps.Add((current, (undo ? item.Old : item.New).Clone()));
        }

        foreach (var (current, replacement) in swaps)
        {
            if (!sheet.Replace(current, replacement))
            {
                return false;
            }
        }

        return true;
    }

    // A step with section swaps needs every swapped section object in the document now, whether or not the step carries blocks: a block undo or redo keeps the section object of a replaced
    // carrier paragraph (see Swap), so a swap whose object is gone means the document no longer holds that section and the step cannot be applied. Checked before anything changes, so a step
    // applies all or nothing and never skips a swap silently. A flag that must become true needs the settings part.
    private bool SectionsApplicable(Step step, bool undo)
    {
        if (step.Sections is not { } change)
        {
            return true;
        }

        if (change.Swaps.Count > 0)
        {
            var present = new HashSet<SectionProperties>(SectionList.Of(_document).Select(section => section.Properties), ReferenceEqualityComparer.Instance);
            if (change.Swaps.Any(swap => !present.Contains(swap.Live)))
            {
                return false;
            }
        }

        return _document.Settings is not null || (undo ? change.EvenAndOddBefore : change.EvenAndOddAfter) is not true;
    }

    // Copies the content of every swapped section and the flag of left and right pages back (undo) or forward (redo). Runs after the blocks of the step were swapped; a Live object that the swap
    // of a block range could not keep (the range gained or lost a section break) is detached now and the copy is harmless.
    private void SwapSections(Step step, bool undo)
    {
        if (step.Sections is not { } change)
        {
            return;
        }

        foreach (var swap in change.Swaps)
        {
            swap.Live.CopyContentFrom(undo ? swap.Old : swap.New);
        }

        if ((undo ? change.EvenAndOddBefore : change.EvenAndOddAfter) is { } flag && _document.Settings is { } settings)
        {
            settings.EvenAndOddHeaders = flag;
        }
    }

    // Undo and redo of a step with notes need every note to remove in its part; checked before anything changes.
    private bool ObjectsApplicable(Step step, bool undo) => step.Objects is not { } change || change.CanApply(_document, undo);

    private bool CanJoin(BlockChange change, Point before, long stamp, int revisionBefore, object? typingFormat, object? nudge)
    {
        var step = _open;
        return step is not null
            && step.Derived is null
            && Equals(step.NudgeKey, nudge)
            && ReferenceEquals(step.TypingFormat, typingFormat)
            && _undo.Count > 0
            && ReferenceEquals(_undo[^1], step)
            && ReferenceEquals(_openContainer, change.Container)
            && step.EndRevision == revisionBefore
            && step.EndRevision != _document.Edits.SavedRevision
            && step.Story == change.Story
            && change.First == step.First
            && change.Removed == 1
            && change.Added == 1
            && before == step.After
            && _time.GetElapsedTime(_openStamp, stamp) < (nudge is null ? Pause : NudgePause);
    }

    private static bool IsWord(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var rune in text.EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(rune))
            {
                return false;
            }
        }

        return true;
    }

    private void Validate()
    {
        if (_document.Edits.Revision != _expected)
        {
            Clear();
        }
    }

    private void Trim()
    {
        var drop = 0;
        var bytes = _undoBytes;
        while (_undo.Count - drop > 1 && (_undo.Count - drop > _limits.MaxSteps || bytes > _limits.MaxBytes))
        {
            bytes -= _undo[drop].Bytes;
            drop++;
        }

        if (drop > 0)
        {
            Collect(_undo, drop);
            _undo.RemoveRange(0, drop);
            _undoBytes = bytes;
        }
    }

    private IList<Block>? Resolve(Step step) => Root(step.Story) is { } root ? FollowPath(root, step.Path) : null;

    private IList<Block>? Root(StoryRef story) => StoryResolver.TryBlocks(_document, story);

    private static bool Fits(IList<Block> container, int first, int count) => first >= 0 && first + count <= container.Count;

    // Replaces the blocks and keeps the section objects: Block.Clone clones a paragraph's section break, so a plain swap would detach the SectionSwap.Live of every section step that
    // names it. When the removed range and the inserted range hold the same number of section breaks (a typing step in a carrier paragraph, a split, a join), the n-th inserted break takes
    // the content of its clone into the n-th removed break's object and that object stays in the document. A step that adds or removes a break has no such pairing; a later section step
    // on a break it detached is then refused whole by SectionsApplicable (never skipped).
    private void Swap(IList<Block> container, int first, int remove, Block[] insert, IReadOnlyList<SectionProperties>? identities = null)
    {
        var removedBreaks = Carriers(container, first, remove);
        if (remove == 1 && insert.Length == 1)
        {
            // In place: taking the block out and putting its successor in would move everything behind it, for each of the many blocks of a replace.
            container[first] = insert[0].Clone();
        }
        else if (container is List<Block> list)
        {
            list.RemoveRange(first, remove);
            list.InsertRange(first, insert.Select(b => b.Clone()));
        }
        else
        {
            for (var i = remove - 1; i >= 0; i--)
            {
                container.RemoveAt(first + i);
            }

            for (var i = 0; i < insert.Length; i++)
            {
                container.Insert(first + i, insert[i].Clone());
            }
        }

        var insertedBreaks = Carriers(container, first, insert.Length);
        if (identities is { Count: > 0 } && insertedBreaks.Count == identities.Count && !AnyInDocument(identities))
        {
            // The step names the section objects its break paragraphs had: they come back, with the content of the restored breaks.
            for (var i = 0; i < identities.Count; i++)
            {
                identities[i].CopyContentFrom(insertedBreaks[i].SectionBreak!);
                insertedBreaks[i].SectionBreak = identities[i];
            }

            return;
        }

        if (removedBreaks.Count == 0)
        {
            return;
        }

        if (insertedBreaks.Count != removedBreaks.Count)
        {
            return;
        }

        for (var i = 0; i < removedBreaks.Count; i++)
        {
            var live = removedBreaks[i].SectionBreak!;
            live.CopyContentFrom(insertedBreaks[i].SectionBreak!);
            insertedBreaks[i].SectionBreak = live;
        }
    }

    // True when one of the objects is a section of the document now (an identity must never be attached twice).
    private bool AnyInDocument(IReadOnlyList<SectionProperties> sections)
    {
        var present = new HashSet<SectionProperties>(SectionList.Of(_document).Select(section => section.Properties), ReferenceEqualityComparer.Instance);
        return sections.Any(present.Contains);
    }

    // The paragraphs with a section break in a range of blocks, in order, looking through content controls as SectionList does.
    private static List<Paragraph> Carriers(IList<Block> container, int first, int count)
    {
        var found = new List<Paragraph>();
        for (var i = first; i < first + count && i < container.Count; i++)
        {
            Collect(container[i], found, 0);
        }

        return found;

        static void Collect(Block block, List<Paragraph> into, int depth)
        {
            if (block is ContentControlBlock control && depth < 32)
            {
                foreach (var inner in control.Content)
                {
                    Collect(inner, into, depth + 1);
                }
            }
            else if (block is Paragraph { SectionBreak: not null } paragraph)
            {
                into.Add(paragraph);
            }
        }
    }

    private static EditResult Finish(Step step, IList<Block> container, Point caret, int removed, int added, Block[] oldBlocks, ObjectChange? objects)
    {
        var index = Math.Clamp(caret.Index, 0, Math.Max(0, container.Count - 1));
        var at = index < container.Count ? container[index] : null;
        var paragraph = at as Paragraph;
        if (paragraph is null && at is Table && TextEditor.FirstParagraph([at]) is { } inTable)
        {
            // A table operation names the table itself as its place: the caret goes to the first paragraph of its first cell.
            paragraph = inTable;
            caret = caret with { Offset = 0 };
        }

        paragraph ??= container.OfType<Paragraph>().FirstOrDefault();
        if (paragraph is null)
        {
            // A story of a table or a block content control only (a footer or header of a real file): the caret goes to the first paragraph inside, wherever it is.
            paragraph = TextEditor.FirstParagraph(container) ?? throw new InvalidOperationException("The restored blocks hold no paragraph.");
            caret = caret with { Offset = 0 };
        }

        IReadOnlyList<BlockChange> changes = removed == 0 && added == 0 && (step.Style is not null || step.Sections is not null || step.Objects is not null)
            ? []
            : [new BlockChange(step.Story, container, step.First, removed, added, oldBlocks)];
        return new EditResult(new TextPosition(step.Story, paragraph, caret.Offset), changes, null, step.Style, KeepSelection: step.KeepsBodySelection, Sections: step.Sections, Objects: objects);
    }

    private static Block[] CloneRange(IList<Block> container, int first, int count)
    {
        var clones = new Block[count];
        for (var i = 0; i < count; i++)
        {
            clones[i] = container[first + i].Clone();
        }

        return clones;
    }

    // The path of a list of blocks below the root list: a block index (a table, or a content control whose step ends in its content list), then row item indices down to a cell, then the next
    // block index when the list is inside a nested table, and so on. An empty path is the root list itself.
    private static int[]? PathTo(IList<Block> root, IList<Block> target)
    {
        var path = new List<int>();
        return Search(root, target, path) ? path.ToArray() : null;
    }

    private static bool Search(IList<Block> blocks, IList<Block> target, List<int> path)
    {
        if (ReferenceEquals(blocks, target))
        {
            return true;
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            path.Add(i);
            var found = blocks[i] switch
            {
                Table table => SearchItems(table.Rows, target, path),
                ContentControlBlock control => Search(control.Content, target, path),
                _ => false,
            };
            if (found)
            {
                return true;
            }

            path.RemoveAt(path.Count - 1);
        }

        return false;
    }

    private static bool SearchItems(IList<RowItem> items, IList<Block> target, List<int> path)
    {
        for (var i = 0; i < items.Count; i++)
        {
            path.Add(i);
            var found = items[i] switch
            {
                TableCell cell => Search(cell.Blocks, target, path),
                TableRow row => SearchItems(row.Items, target, path),
                _ => false,
            };
            if (found)
            {
                return true;
            }

            path.RemoveAt(path.Count - 1);
        }

        return false;
    }

    private static IList<Block>? FollowPath(IList<Block> root, int[] path)
    {
        var blocks = root;
        var at = 0;
        while (at < path.Length)
        {
            if (path[at] < 0 || path[at] >= blocks.Count)
            {
                return null;
            }

            var step = blocks[path[at]];
            at++;
            if (step is ContentControlBlock control)
            {
                blocks = control.Content;
                continue;
            }

            if (step is not Table table)
            {
                return null;
            }

            var items = table.Rows;
            while (true)
            {
                if (at >= path.Length || path[at] < 0 || path[at] >= items.Count)
                {
                    return null;
                }

                var item = items[path[at++]];
                if (item is TableCell cell)
                {
                    blocks = cell.Blocks;
                    break;
                }

                if (item is not TableRow row)
                {
                    return null;
                }

                items = row.Items;
            }
        }

        return blocks;
    }

    /// <summary>The estimated size of the text and the property bags of the blocks in bytes; <see cref="UnknownContent"/> is shared with the document and not counted.</summary>
    internal static long SizeOf(IEnumerable<Block> blocks)
    {
        long size = 0;
        foreach (var block in blocks)
        {
            size += SizeOf(block);
        }

        return size;
    }

    private static long SizeOf(Block block) => block switch
    {
        Paragraph p => 48 + SizeOf(p.Properties) + SizeOf(p.Inlines),
        Table t => 64 + SizeOf(t.Properties) + (t.GridColumns.Count * 4L) + t.Rows.Sum(SizeOf),
        ContentControlBlock c => 48 + SizeOf(c.Properties) + SizeOf(c.Content),
        _ => 32,
    };

    private static long SizeOf(RowItem item) => item switch
    {
        TableRow r => 48 + SizeOf(r.Properties) + r.Items.Sum(SizeOf),
        TableCell c => 48 + SizeOf(c.Properties) + SizeOf(c.Blocks),
        _ => 32,
    };

    // Indexes and the sibling links of the XML, no iterators: every step sizes the blocks it keeps, and a table of contents is hundreds of them.
    private static long SizeOf(IList<Inline> inlines)
    {
        long size = 0;
        for (var k = 0; k < inlines.Count; k++)
        {
            var inline = inlines[k];
            size += 32;
            if (inline is Run run)
            {
                size += SizeOf(run.Properties);
                for (var c = 0; c < run.Content.Count; c++)
                {
                    size += 32 + run.Content[c] switch
                    {
                        TextContent t => 2L * t.Text.Length,
                        DeletedText d => 2L * d.Text.Length,
                        InstructionText i => 2L * i.Text.Length,
                        _ => 0,
                    };
                }
            }
            else if (ParagraphMap.ChildrenOf(inline) is { } children)
            {
                size += SizeOf(children);
            }
        }

        return size;
    }

    // The notes a step holds (the live objects, kept for undo or redo): their blocks count like any snapshot.
    private static long SizeOf(ObjectChange? change) => change is null ? 0 : change.NotesAdded.Concat(change.NotesRemoved).Sum(note => 64 + SizeOf(note.Content.Blocks)) + change.CommentsAdded.Concat(change.CommentsRemoved).Sum(snapshot => 96 + SizeOf(snapshot.Comment.Content.Blocks));

    internal static long SizeOf(SectionChange? change) => change is null ? 0 : change.Swaps.Sum(swap => SizeOf(swap.Old) + SizeOf(swap.New));

    internal static long SizeOf(SectionProperties properties) => SizeOf((PropertyBag)properties) + (64L * properties.HeaderFooterReferences.Count);

    private static long SizeOf(StyleChange? change) => change is null ? 0 : change.All.Sum(item => SizeOf(item.Old) + SizeOf(item.New));

    private static long SizeOf(Style style)
    {
        long size = 64;
        foreach (var text in new[] { style.Id, style.Type, style.Name, style.BasedOn, style.Next, style.Link, style.DefaultAttribute })
        {
            size += 2L * (text?.Length ?? 0);
        }

        return size + SizeOf(style.ParagraphProperties) + SizeOf(style.RunProperties) + SizeOf(style.TableProperties);
    }

    private static long SizeOf(PropertyBag bag)
    {
        long size = 32;
        var children = bag.Children;
        for (var i = 0; i < children.Count; i++)
        {
            size += SizeOf(children[i]);
        }

        return size;
    }

    private static long SizeOf(XElement element)
    {
        long size = 48 + (2L * element.Name.LocalName.Length);
        for (var attribute = element.FirstAttribute; attribute is not null; attribute = attribute.NextAttribute)
        {
            size += 32 + (2L * attribute.Value.Length);
        }

        for (var node = element.FirstNode; node is not null; node = node.NextNode)
        {
            size += node switch
            {
                XElement child => SizeOf(child),
                XText text => 24 + (2L * text.Value.Length),
                _ => 24,
            };
        }

        return size;
    }

    private sealed class Step(StoryRef story, int[] path, int first, Block[] old, Block[] added, Point before, Point after, int startRevision, int endRevision)
    {
        public StoryRef Story { get; } = story;

        public int[] Path { get; } = path;

        public int First { get; } = first;

        public Block[] Old { get; } = old;

        public Block[] New { get; set; } = added;

        public Point Before { get; } = before;

        public Point After { get; set; } = after;

        public int StartRevision { get; } = startRevision;

        public int EndRevision { get; set; } = endRevision;

        public long Bytes { get; set; }

        public StyleChange? Style { get; init; }

        public SectionChange? Sections { get; init; }

        /// <summary>The notes the step added and removed (undo and redo apply them with the blocks), or null.</summary>
        public ObjectChange? Objects { get; init; }

        /// <summary>The structural changes field refreshes made after the step (<see cref="AttachDerived"/>), in the order they were made, or null. Undo reverts them last to first before the step's blocks, redo replays them after.</summary>
        public List<DerivedEntry>? Derived { get; set; }

        /// <summary>Set for a move of top-level blocks: the step then holds no blocks.</summary>
        public BlockMove? Move { get; init; }

        /// <summary>Set for a replace: the place of each block of <see cref="Old"/> and <see cref="New"/>, which are then one for one and need not stand side by side.</summary>
        public BatchPlace[]? Batch { get; init; }

        /// <summary>The pending format the typed text of this step took (the list of the session, compared by reference), or null for plain typing.</summary>
        public object? TypingFormat { get; init; }

        /// <summary>The identity of the picture a nudge step moved (compared by value), or null: consecutive nudges of one picture join one step.</summary>
        public object? NudgeKey { get; init; }

        /// <summary>Set for a step recorded from a caret in the body that changed only a header or footer story (insert page number): undo and redo carry <see cref="EditResult.KeepSelection"/>, so the owner keeps the body selection it has instead of moving it into that story.</summary>
        public bool KeepsBodySelection { get; init; }
    }

    /// <summary>The place of one block of a replace: the list by story and path, and the index in it.</summary>
    private readonly record struct BatchPlace(StoryRef Story, int[] Path, int Index, int Removed, int Added, int[] StartPath);

    /// <summary>One block change of a derived record, as the history keeps it: the list by story and path, the place, and clones of the blocks before and after.</summary>
    private sealed record DerivedEntry(StoryRef Story, int[] Path, int First, Block[] Old, Block[] New)
    {
        public long Bytes => SizeOf(Old) + SizeOf(New);
    }
}
