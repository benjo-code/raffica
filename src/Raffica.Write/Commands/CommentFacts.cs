using Raffica.Write.Editing;

namespace Raffica.Write.Commands;

/// <summary>What a comment command needs and does not have, apart from a refusal of the editor.</summary>
internal enum CommentGap
{
    /// <summary>Nothing is missing.</summary>
    None,

    /// <summary>The document has no comment (the walk and the commands on a thread have nothing to go to).</summary>
    NoComments,

    /// <summary>The caret is in no comment and the comments pane has none chosen.</summary>
    NoneAtCaret,
}

/// <summary>
/// Why a comment command cannot run now, for the rules: the refusal of the editor (<see cref="Refusal"/>: where a comment cannot be put, a prefix document) or what is missing (<see cref="Gap"/>). Both are clear when the command is
/// offered; the operation decides when it runs.
/// </summary>
internal readonly record struct CommentAsk(CommentRefusal Refusal, CommentGap Gap)
{
    /// <summary>Nothing stands in the way.</summary>
    public static CommentAsk Clear => default;

    /// <summary>Whether the command is offered.</summary>
    public bool IsClear => Refusal == CommentRefusal.None && Gap == CommentGap.None;
}

/// <summary>The words for the gaps of the comment commands (the refusals of the editor are worded by <see cref="Panes.CommentWording"/>).</summary>
internal static class CommentAskWording
{
    /// <summary>The reason of a disabled comment command, null when it is offered.</summary>
    public static string? ReasonText(CommentAsk ask) => ask.Refusal != CommentRefusal.None
        ? Panes.CommentWording.ReasonText(ask.Refusal)
        : ReasonText(ask.Gap);

    /// <summary>The words for a gap, null for none.</summary>
    public static string? ReasonText(CommentGap gap) => gap switch
    {
        CommentGap.None => null,
        CommentGap.NoComments => WriteStrings.ReasonCommentNone,
        CommentGap.NoneAtCaret => WriteStrings.ReasonCommentNoneAtCaret,
        _ => throw new ArgumentOutOfRangeException(nameof(gap)),
    };
}
