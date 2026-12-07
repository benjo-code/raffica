namespace Raffica.Write.Editing;

/// <summary>The kinds of bar that share the frame's notification row, in the order of their priority: the lower value is shown first. The values are only an order (nothing stores them).</summary>
internal enum NoticeKind
{
    /// <summary>The card of a running print or PDF export of the tab, with its Cancel: first, so a bar of the document never hides the only way to stop the job.</summary>
    Job = 0,

    /// <summary>The count of fields Write does not update.</summary>
    Fields = 1,

    /// <summary>The note that Track Changes is on in the document and Write's edits are not tracked.</summary>
    Tracking = 2,

    /// <summary>The note that the document holds right-to-left text, which Write shows left to right: last, it is only information.</summary>
    RightToLeft = 3,
}
