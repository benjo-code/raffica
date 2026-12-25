using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Raffica.Hosting;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace Raffica.Write.Viewing;

/// <summary>
/// What the page view tells a screen reader about the caret (milestone 4.8). The page view exposes no text to assistive technology (no value or text pattern), so after a navigation key
/// has moved the caret, the text it passed over or reached (<see cref="CaretAnnouncer"/>) goes to the hidden live region of <see cref="LiveAnnouncer"/>. Typing, deleting, undo and redo
/// announce nothing (the reader echoes typed keys itself, and an edit is not a move).
/// </summary>
/// <remarks>
/// Nothing of this exists before the first navigation key (no live region, no peer, no text, no read of the model). Every announcement is made once, right after the caret has moved, by the
/// key handler (never from a timer or from the render pass; it reads the model only through the projection of the two paragraphs involved). The first one of a view is delayed once by
/// <see cref="FirstAnnouncementDelay"/>, until a reader can have found the new region; a key pressed within the delay replaces the pending text.
/// </remarks>
internal sealed partial class PageView
{
    private readonly LiveAnnouncer _announcer;
    private Control? _liveRegion;

    /// <summary>How long the first announcement of a view waits for a reader to find the new live region; zero in tests that look at the first text at once.</summary>
    internal TimeSpan FirstAnnouncementDelay
    {
        get => _announcer.FirstDelay;
        set => _announcer.FirstDelay = value;
    }

    /// <summary>How many announcements were made (tests).</summary>
    internal int AnnouncementCount => _announcer.Count;

    /// <summary>The text of the last announcement as it was decided (tests); null before the first.</summary>
    internal string? LastAnnouncement => _announcer.Last;

    /// <summary>The text the live region holds now (tests; the first announcement is delayed).</summary>
    internal string? LiveRegionText => _announcer.RegionText;

    /// <summary>How many times a text was put into the live region (tests: a second key inside the first delay must not add one).</summary>
    internal int LiveRegionSpeaks => _announcer.Speaks;

    /// <summary>Whether the hidden live region exists (tests: it must not before the first navigation key).</summary>
    internal bool HasAnnouncer => _announcer.Exists;

    // Called once by a key that moved the caret, after it moved: from the position it was at to where it is now (the anchor is the other end of the selection).
    private void Announce(CaretMove move, TextPosition from, TextPosition anchor, TextPosition to, bool extend)
    {
        if (_released || SamePosition(from, to) || from.Story.Kind == StoryKind.HeaderFooter || to.Story.Kind == StoryKind.HeaderFooter || ActiveLayout() is not { } layout)
        {
            return;
        }

        // A selection move is judged by where the caret was and is against the anchor, in document order (never by offsets alone: the paragraphs may differ).
        // When that order cannot be told (the layout has no caret box for a position), it is a grow: "selected" is the safe wording, "unselected" is never said by guess.
        var unselecting = false;
        var origin = from;
        if (extend && Side(layout, from, anchor) is { } sideBefore && Side(layout, to, anchor) is { } sideAfter)
        {
            if (sideAfter == 0)
            {
                // Back at the anchor: the whole selection is taken out.
                unselecting = sideBefore != 0;
            }
            else if (sideBefore == sideAfter)
            {
                // The same side: shorter when the caret is nearer to the anchor than it was, which is earlier on the later side and later on the earlier one.
                unselecting = Order(layout, to, from) is { } order && order * sideAfter < 0;
            }
            else if (sideBefore != 0)
            {
                // Over the anchor to the other side: the text from the anchor to the caret is newly selected.
                origin = anchor;
            }
        }

        var before = ProjectionOf(layout, origin);
        var after = ReferenceEquals(origin.Paragraph, to.Paragraph) ? before : ProjectionOf(layout, to);
        (int Start, int End)? line = null;
        if (!extend && move is CaretMove.Up or CaretMove.Down or CaretMove.PageUp or CaretMove.PageDown or CaretMove.LineStart or CaretMove.LineEnd
            && layout.Move(to, CaretMove.LineStart, null, PageHint) is { } start && layout.Move(to, CaretMove.LineEnd, null, PageHint) is { } end
            && ReferenceEquals(start.Paragraph, to.Paragraph) && ReferenceEquals(end.Paragraph, to.Paragraph))
        {
            line = (start.Offset, end.Offset);
        }

        if (CaretAnnouncer.Describe(CaretAnnouncer.KindOf(move), before, origin.Offset, after, to.Offset, extend && !unselecting, unselecting, line) is { } text)
        {
            _announcer.Say(text);
        }
    }

    // Which side of the anchor a position is on: -1 before it, 0 at it, 1 after it; null when the order cannot be told.
    private int? Side(DocumentLayout layout, TextPosition position, TextPosition anchor) => Order(layout, position, anchor) is { } order ? Math.Sign(order) : null;

    /// <summary>The caret box of a position; tests replace it to make an order unknown.</summary>
    internal Func<DocumentLayout, TextPosition, CaretBox?>? CaretBoxSource { get; set; }

    // Document order of two positions of one story: negative when a is before b; null when it cannot be told (a place the layout cannot show).
    private int? Order(DocumentLayout layout, TextPosition a, TextPosition b)
    {
        if (ReferenceEquals(a.Paragraph, b.Paragraph))
        {
            return a.Offset.CompareTo(b.Offset);
        }

        var source = CaretBoxSource ?? ((l, p) => l.Caret(p, PageHint));
        if (source(layout, a) is not { } boxA || source(layout, b) is not { } boxB)
        {
            return null;
        }

        var byPage = boxA.Page.CompareTo(boxB.Page);
        if (byPage != 0)
        {
            return byPage;
        }

        var byTop = boxA.Top.CompareTo(boxB.Top);
        return byTop != 0 ? byTop : boxA.X.CompareTo(boxB.X);
    }

    // Once, at the first announcement: the region goes below the scroll bars and a reader is told that there is a new child.
    private void AttachLiveRegion(Control region)
    {
        VisualChildren.Insert(VisualChildren.IndexOf(_vertical), region);
        LogicalChildren.Add(region);
        _liveRegion = region;
        InvalidateMeasure();
        (ControlAutomationPeer.FromElement(this) as PageViewAutomationPeer)?.RaiseChildrenChanged();
    }
}
