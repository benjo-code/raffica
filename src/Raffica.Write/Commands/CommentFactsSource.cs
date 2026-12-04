using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Commands;

/// <summary>
/// Why a comment command cannot run now, for the rules, read lazily per command like <see cref="ReviewFactsSource"/>: nothing exists before the first question, nothing is read for a tab without an editing session (the prefix
/// refusal is a flag of the file) and the answers are remembered for the model, its edit moves (an undo restores an old stamp with other paragraph objects; the move count never falls), the selection and the comment the comments
/// pane has chosen. The comments of a document are only looked up when it has some, and not at all above <see cref="MaxFactComments"/> (the answer is then permissive and the operation says what it cannot do). The asks come from the
/// refresh of the ribbon, never from the key path of typing.
/// </summary>
internal sealed class CommentFactsSource
{
    /// <summary>The most comments the facts look through; a document with more answers every command as offered.</summary>
    internal const int MaxFactComments = 2000;

    private ((WordDocument Model, long Moves, TextRange? Selection) Key, CommentRefusal Value)? _add;
    private ((WordDocument Model, long Moves, TextPosition? Caret, Comment? Chosen, bool Root) Key, Comment? Value)? _target;

    /// <summary>How many times the document was looked at for the facts (tests; 0 before the first ask).</summary>
    public int Reads { get; private set; }

    /// <summary>What stands in the way of the command <paramref name="id"/>; <paramref name="chosen"/> is the comment the comments pane has chosen, if any.</summary>
    public CommentAsk Read(WriteTab? tab, string id, Comment? chosen)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (tab is null || WriteCommandIds.IsCommentSwitch(id))
        {
            return CommentAsk.Clear;
        }

        if (tab.Docx.IsPrefix)
        {
            return new CommentAsk(CommentRefusal.PrefixDocument, CommentGap.None);
        }

        if (tab.Editor is not { BlockedReason: null } session)
        {
            return CommentAsk.Clear;
        }

        var model = tab.Docx.Model;
        if (id == WriteCommandIds.CommentAdd)
        {
            return new CommentAsk(AddRefusal(model, session), CommentGap.None);
        }

        if (model.CommentsUnreadable)
        {
            return new CommentAsk(CommentRefusal.CommentsPartUnreadable, CommentGap.None);
        }

        var count = model.Comments?.Comments.Count ?? 0;
        if (count == 0)
        {
            return new CommentAsk(CommentRefusal.None, CommentGap.NoComments);
        }

        if (count > MaxFactComments || id is WriteCommandIds.CommentNext or WriteCommandIds.CommentPrevious)
        {
            return CommentAsk.Clear;
        }

        return TargetOf(tab, chosen, root: id != WriteCommandIds.CommentDelete) is null ? new CommentAsk(CommentRefusal.None, CommentGap.NoneAtCaret) : CommentAsk.Clear;
    }

    /// <summary>
    /// The comment a command on a thread acts on: the one the pane has chosen, else the one whose range holds the caret (its thread's root, since a thread is what Resolve, Reply and Delete at the caret mean). With
    /// <paramref name="root"/> the chosen comment is turned into its thread's root too (Resolve and Reply act on the thread); Delete on a chosen reply deletes that reply. Null for none and while the editor cannot be asked.
    /// </summary>
    public Comment? TargetOf(WriteTab tab, Comment? chosen, bool root)
    {
        if (tab.Editor is not { BlockedReason: null } session)
        {
            return null;
        }

        var model = tab.Docx.Model;
        if (model.Comments is not { Comments.Count: > 0 })
        {
            return null;
        }

        var key = (model, model.Edits.Moves, session.Caret, chosen, root);
        if (_target is not { } known || !known.Key.Equals(key))
        {
            Reads++;
            Comment? found;
            try
            {
                var editor = session.Editor;
                var at = chosen ?? (session.Caret is { } caret ? editor.CommentAt(caret) : null);
                found = at is null ? null : root || chosen is null ? editor.RootOfComment(at) : at;
            }
            catch (StalePositionException)
            {
                found = null;
            }

            known = (key, found);
            _target = known;
        }

        return known.Value;
    }

    private CommentRefusal AddRefusal(WordDocument model, EditSession session)
    {
        var selection = session.Selection;
        var key = (model, model.Edits.Moves, selection);
        if (_add is not { } known || !known.Key.Equals(key))
        {
            Reads++;
            CommentRefusal refusal;
            try
            {
                refusal = selection is { } range ? session.Editor.RefusalForComment(range) : CommentRefusal.NoRange;
            }
            catch (StalePositionException)
            {
                // A selection that does not belong to the model has no facts; the next selection or edit reads again.
                refusal = CommentRefusal.None;
            }

            known = (key, refusal);
            _add = known;
        }

        return known.Value;
    }
}
