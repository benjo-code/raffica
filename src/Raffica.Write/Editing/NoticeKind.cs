namespace Raffica.Write.Editing;

/// <summary>The kinds of bar that share the frame's notification row, in the order of their priority: the lower value is shown first.</summary>
internal enum NoticeKind
{
    /// <summary>The count of fields Write does not update.</summary>
    Fields = 0,

    /// <summary>The note that Track Changes is on in the document and Write's edits are not tracked.</summary>
    Tracking = 1,

    /// <summary>The card of a running print or PDF export of the tab, with its Cancel.</summary>
    Job = 2,
}
