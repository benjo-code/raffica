using Avalonia.Input;
using Raffica.Write.Editing;
using Raffica.Write.Model;

namespace Raffica.Write.Panes;

/// <summary>
/// One row of the comments pane: what the pane shows of a comment, in the order of the text with every reply right after its thread's root. The row is a value: two reads that find the same comment at the same place give equal
/// rows, so a pane that reads again after every edit makes no row again when nothing it shows changed. A row carries no object of the model: the comment it names is the one at its position in <see cref="CommentsView.Comments"/>
/// of the read of the moment, and the action checks that identity again (see <see cref="CommentsPane"/>).
/// </summary>
/// <param name="Id">The comment's number in the file; two comments can carry one (<see cref="CommentProblem.DuplicateId"/>), so it never names a comment alone.</param>
/// <param name="Author">The author's name as the file has it, empty for none; the interface only, never a log or an exception.</param>
/// <param name="Date">When it was written, if the file says (shown as the digits the file has, see <see cref="ReviewDateWording"/>).</param>
/// <param name="Text">The text of the comment, one line break between paragraphs, cut to <see cref="CommentsSource.MaxShownText"/> characters for the display.</param>
/// <param name="IsReply">Whether it is a reply to the root of its thread.</param>
/// <param name="Done">Whether its thread is resolved.</param>
/// <param name="Problem">What is odd about its place in the file, <see cref="CommentProblem.None"/> for a comment that lies as it should.</param>
/// <param name="IsPlain">Whether Write can change its text (<see cref="CommentText.IsPlain"/>); a comment that is not plain is shown and never rewritten.</param>
internal sealed record CommentRow(int Id, string Author, DateTimeOffset? Date, string Text, bool IsReply, bool Done, CommentProblem Problem, bool IsPlain);

/// <summary>What the pane shows after a read: the rows (at most <see cref="CommentsSource.MaximumRows"/>), the comment of every row, how many threads pass the filter and how many comments the document has.</summary>
/// <param name="Rows">The rows in order.</param>
/// <param name="Comments">The live comment of each row, at the same index (what the actions check; never kept across a refresh).</param>
/// <param name="Total">How many comments the document has.</param>
/// <param name="Matching">How many rows pass the filter (before the limit).</param>
/// <param name="Threads">How many threads pass the filter.</param>
/// <param name="Unreadable">The file has a comments part that could not be read (no row, and no comment can be made).</param>
internal sealed record CommentsView(IReadOnlyList<CommentRow> Rows, IReadOnlyList<Comment> Comments, int Total, int Matching, int Threads, bool Unreadable = false);

/// <summary>What a button of a row asks: resolve or reopen the thread, or delete the comment (and the replies of a root).</summary>
internal enum CommentRowCommand
{
    Resolve,
    Reopen,
    Delete,
}

/// <summary>A row action: the comment is the live one of the scan the row came from.</summary>
internal sealed record CommentRowAction(CommentRowCommand Command, Comment Comment);

/// <summary>What the composer posts.</summary>
internal enum CommentPostKind
{
    /// <summary>A new comment on the selection.</summary>
    Add,

    /// <summary>A reply to the thread of <see cref="CommentPost.Target"/>.</summary>
    Reply,

    /// <summary>A new text for <see cref="CommentPost.Target"/>.</summary>
    Edit,
}

/// <summary>A post of the composer: the text and, for a reply or an edit, the live comment it is about.</summary>
internal sealed record CommentPost(CommentPostKind Kind, string Text, Comment? Target);

/// <summary>What the comments pane may ask of the window.</summary>
/// <param name="BlockedReason">Why the controls cannot work now (a save is running, the document is still opening, a failed session), null when they can.</param>
/// <param name="AddReason">Why a comment cannot be put on the selection now, null when it can.</param>
/// <param name="Run">Resolves, reopens or deletes; false when the view refused it before anything changed (it says why in a note).</param>
/// <param name="Post">Adds, replies or edits inside one editing operation; false when it was refused (it says why in a note).</param>
/// <param name="GoTo">Selects the range of a comment and scrolls there.</param>
/// <param name="CommentAtCaret">The comment whose range holds the caret, null for none.</param>
/// <param name="EnsureAuthorAsync">Asks for the author's name once if there is none; true when there is one (false: the user cancelled and nothing may be written).</param>
/// <param name="Note">Shows a short note in the window; null in a pane without a window.</param>
/// <param name="FocusPage">Puts the keyboard focus on the page, where the composer's focus goes when no list is shown; null in a pane without a window.</param>
/// <param name="LastInput">How the user acted last, with the pointer or the keyboard: a focus the pane moves shows its ring for the keyboard only. Null in a pane without a window (then the keyboard).</param>
internal sealed record CommentsPaneActions(
    Func<string?> BlockedReason,
    Func<string?> AddReason,
    Func<CommentRowAction, bool> Run,
    Func<CommentPost, bool> Post,
    Func<Comment, bool> GoTo,
    Func<Comment?> CommentAtCaret,
    Func<Task<bool>> EnsureAuthorAsync,
    Action<string>? Note = null,
    Action? FocusPage = null,
    Func<NavigationMethod>? LastInput = null);

/// <summary>
/// Reads the comments of a document for the comments pane, the way the revisions pane reads revisions: on the UI thread where the model is edited, remembered for the model and its edit moves (an undo restores an old stamp
/// with other objects, a move count that never falls does not), bounded (<see cref="MaximumRows"/>), and nothing exists and nothing is read before the first ask. The place of a comment is read without any offset (the order
/// of the markers and the problems do not depend on the layout's offsets, and projecting every paragraph that holds a marker was most of the cost of opening the pane); going to a comment asks the editor.
/// </summary>
internal sealed class CommentsSource
{
    /// <summary>The most rows the pane lists; with more it lists the first ones and says how many there are.</summary>
    internal const int MaximumRows = 2000;

    /// <summary>The most characters of a comment's text a row holds (the display only; editing reads the whole text from the comment).</summary>
    internal const int MaxShownText = 2000;

    private ((WordDocument Model, long Moves) Key, CommentListing View)? _read;
    private (CommentListing View, bool ShowResolved, CommentsView Result)? _result;

    /// <summary>How many times the document was read (tests; 0 before the first ask).</summary>
    public int Reads { get; private set; }

    /// <summary>The view of the model as it is now; resolved threads are left out unless <paramref name="showResolved"/>.</summary>
    public CommentsView Read(WordDocument model, bool showResolved)
    {
        ArgumentNullException.ThrowIfNull(model);
        var view = Viewed(model);
        if (_result is { } known && ReferenceEquals(known.View, view) && known.ShowResolved == showResolved)
        {
            return known.Result;
        }

        var rows = new List<CommentRow>();
        var comments = new List<Comment>();
        var matching = 0;
        var threads = 0;
        foreach (var thread in view.Threads)
        {
            if (!showResolved && thread.Root.Done)
            {
                continue;
            }

            threads++;
            matching += 1 + thread.Replies.Count;
            if (rows.Count >= MaximumRows)
            {
                continue;
            }

            Add(rows, comments, view, thread.Root, false);
            foreach (var reply in thread.Replies)
            {
                if (rows.Count < MaximumRows)
                {
                    Add(rows, comments, view, reply, true);
                }
            }
        }

        var result = new CommentsView(rows, comments, model.Comments?.Comments.Count ?? 0, matching, threads, model.CommentsUnreadable);
        _result = (view, showResolved, result);
        return result;
    }

    private static void Add(List<CommentRow> rows, List<Comment> comments, CommentListing view, Comment comment, bool reply)
    {
        var text = CommentText.PlainText(comment);
        if (text.Length > MaxShownText)
        {
            var keep = char.IsHighSurrogate(text[MaxShownText - 1]) ? MaxShownText - 2 : MaxShownText - 1;
            text = string.Concat(text.AsSpan(0, keep), "…");
        }

        rows.Add(new CommentRow(comment.Id, comment.Author ?? string.Empty, comment.Date, text, reply, comment.Done, view.ProblemOf(comment), CommentText.IsPlain(comment)));
        comments.Add(comment);
    }

    private CommentListing Viewed(WordDocument model)
    {
        var key = (model, model.Edits.Moves);
        if (_read is { } known && known.Key == key)
        {
            return known.View;
        }

        Reads++;
        var view = CommentAnchors.Listing(model);
        _read = (key, view);
        _result = null;
        return view;
    }
}

/// <summary>The words for a row of the comments pane and for the refusals of the comment operations, in the UI language.</summary>
internal static class CommentWording
{
    /// <summary>The author as shown ("Unknown author" for none, a long name shortened).</summary>
    public static string Author(CommentRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Author.Length == 0 ? WriteStrings.RevisionsUnknownAuthor : RevisionRowWording.Shown(row.Author);
    }

    /// <summary>The date of a row, empty when the file has none (the digits of the file, see <see cref="ReviewDateWording"/>).</summary>
    public static string Date(CommentRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ReviewDateWording.Shown(row.Date);
    }

    /// <summary>What is odd about the place of a comment, null for none.</summary>
    public static string? ProblemReason(CommentProblem problem) => problem switch
    {
        CommentProblem.None => null,
        CommentProblem.NoMarkers => WriteStrings.CommentProblemNoMarkers,
        CommentProblem.MarkersWithoutComment => WriteStrings.CommentProblemMarkersWithoutComment,
        CommentProblem.EndBeforeStart => WriteStrings.CommentProblemEndBeforeStart,
        CommentProblem.DuplicateId => WriteStrings.CommentProblemDuplicateId,
        CommentProblem.MissingParent => WriteStrings.CommentProblemMissingParent,
        CommentProblem.NoReferenceRun => WriteStrings.CommentProblemNoReferenceRun,
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };

    /// <summary>Why a comment operation refused, null for <see cref="CommentRefusal.None"/>.</summary>
    public static string? ReasonText(CommentRefusal refusal) => refusal switch
    {
        CommentRefusal.None => null,
        CommentRefusal.NoRange => WriteStrings.ReasonCommentNoRange,
        CommentRefusal.InHeaderOrFooter => WriteStrings.ReasonCommentInHeaderOrFooter,
        CommentRefusal.InNote => WriteStrings.ReasonCommentInNote,
        CommentRefusal.InComment => WriteStrings.ReasonCommentInComment,
        CommentRefusal.CrossesField => WriteStrings.ReasonCommentCrossesField,
        CommentRefusal.CrossesControlEdge => WriteStrings.ReasonCommentCrossesControlEdge,
        CommentRefusal.PrefixDocument => WriteStrings.ReasonCommentPrefixDocument,
        CommentRefusal.NotPlain => WriteStrings.ReasonCommentNotPlain,
        CommentRefusal.UnknownComment => WriteStrings.ReasonCommentUnknownComment,
        CommentRefusal.EmptyText => WriteStrings.ReasonCommentEmptyText,
        CommentRefusal.CommentsPartUnreadable => WriteStrings.ReasonCommentCommentsPartUnreadable,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
    };
}
