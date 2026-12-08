using Avalonia.Controls;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Rtl;

namespace Raffica.Write;

/// <summary>
/// The note that a document holds right-to-left text. The tab's runner scans the whole model once, after the file is open whole, and tells the UI thread; the note is then offered once per document session of the tab, shares the
/// notification row at the lowest priority (a job card, the fields bar and the tracking bar come first), is dismissible and never returns for that tab. Nothing exists before the scan finds something (and a measurement run scans nothing).
/// </summary>
internal sealed partial class WriteWindow
{
    private readonly Dictionary<WriteTab, (RtlNote Note, Control Control)> _rtlNotes = [];

    /// <summary>The note of the active tab while it is on the screen (tests); null otherwise.</summary>
    internal RtlNote? ShownRtlNote => Workspace.Active is { } tab && _rtlNotes.TryGetValue(tab, out var entry) && entry.Note.IsShown && ReferenceEquals(Frame.Notification, entry.Control) ? entry.Note : null;

    /// <summary>The control of the note made for a tab (tests); null when none was made.</summary>
    internal Control? RtlNoteControl(WriteTab tab) => _rtlNotes.TryGetValue(tab, out var entry) ? entry.Control : null;

    // Called for a tab once (the runner raises it once): a tab that has its note already (dismissed or not) gets no second one.
    private void WatchRightToLeft(WriteTab tab)
    {
        tab.Runner.ScansRightToLeft = !_options.IsMeasuring;
        tab.Runner.RightToLeftFound += () => OfferRtlNote(tab);
        if (tab.Runner.HoldsRightToLeft)
        {
            OfferRtlNote(tab);
        }
    }

    internal void OfferRtlNote(WriteTab tab)
    {
        if (_options.IsMeasuring || tab.IsDisposed || _rtlNotes.ContainsKey(tab))
        {
            return;
        }

        var note = new RtlNote();
        if (!note.Offer())
        {
            return;
        }

        var control = note.Build(SyncNotices);
        _rtlNotes[tab] = (note, control);
        Notices.Offer(tab, NoticeKind.RightToLeft, control);
        SyncNotices();
    }

    private void ForgetRightToLeft(WriteTab tab) => _rtlNotes.Remove(tab);
}
