namespace Raffica.Write.Commands;

/// <summary>Why a Review command cannot run now (a refusal of the facts; the block of a save, an opening or a failed session is the rules' own).</summary>
internal enum ReviewRefusal
{
    /// <summary>Only the first blocks of the file are open: nothing can be accepted or rejected.</summary>
    PrefixDocument,

    /// <summary>The document has no tracked change (that the command can use).</summary>
    NoChanges,

    /// <summary>The caret is in no tracked change.</summary>
    NoneAtCaret,
}

/// <summary>The words for the reasons of the Review commands (the rules show them as the reason of a disabled command).</summary>
internal static class ReviewWording
{
    /// <summary>The words for a refusal, in the UI language.</summary>
    public static string ReasonText(ReviewRefusal refusal) => refusal switch
    {
        ReviewRefusal.PrefixDocument => WriteStrings.ReasonReviewPrefix,
        ReviewRefusal.NoChanges => WriteStrings.ReasonReviewNone,
        ReviewRefusal.NoneAtCaret => WriteStrings.ReasonReviewNoneAtCaret,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal)),
    };

    /// <summary>The note after Accept all, Reject all and the author commands that left some changes as they were (how many).</summary>
    public static string LeftNote(int left) => left == 1 ? WriteStrings.NoteReviewLeftOne : WriteStrings.Fill(WriteStrings.NoteReviewLeftMany, left);
}
