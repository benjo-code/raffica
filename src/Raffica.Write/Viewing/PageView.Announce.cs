using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Raffica.Write.Layout;
using Raffica.Write.Model;

namespace Raffica.Write.Viewing;

/// <summary>
/// What the page view tells a screen reader about the caret (milestone 4.8). The page view exposes no text to assistive technology (no value or text pattern), so after a navigation key
/// has moved the caret, the text it passed over or reached (<see cref="CaretAnnouncer"/>) is put into a one pixel, invisible text block that is an assertive live region: the reader says
/// what the block's name becomes. Typing, deleting, undo and redo announce nothing (the reader echoes typed keys itself, and an edit is not a move).
/// </summary>
/// <remarks>
/// Nothing of this exists before the first navigation key (no block, no peer, no text, no read of the model). The block is made by the first announcement, on the UI thread, and
/// every announcement is made once, right after the caret has moved, by the key handler (never from a timer or from the render pass; it reads the model only through the projection of
/// the two paragraphs involved). The first announcement of a view is delayed by <see cref="FirstAnnouncementDelay"/> once: a platform bridge creates the node of a new child only when a
/// reader asks for the children, which it does a few milliseconds after the change of children is raised, and a name change before that has no node to raise an event (measured on
/// Windows with UI Automation, <c>tools/live/uia-live-region.ps1</c>). A key pressed within the delay replaces the pending text. The block and its peer are one place: the peer raises the
/// name change that the live region needs, as a plain <see cref="TextBlock"/> does not.
/// </remarks>
internal sealed partial class PageView
{
    private AnnouncerBlock? _announcer;
    private bool _announceToggle;
    private int _announcements;
    private string? _announced;

    /// <summary>How long the first announcement of a view waits for a reader to find the new live region; zero in tests that look at the first text at once.</summary>
    internal TimeSpan FirstAnnouncementDelay { get; set; } = TimeSpan.FromMilliseconds(120);

    /// <summary>How many announcements were made (tests).</summary>
    internal int AnnouncementCount => _announcements;

    /// <summary>The text of the last announcement as it was decided (tests); null before the first.</summary>
    internal string? LastAnnouncement => _announced;

    /// <summary>The text the live region holds now (tests; the first announcement is delayed).</summary>
    internal string? LiveRegionText => _announcer?.Text?.TrimEnd();

    /// <summary>Whether the hidden live region exists (tests: it must not before the first navigation key).</summary>
    internal bool HasAnnouncer => _announcer is not null;

    // Called once by a key that moved the caret, after it moved: from the position it was at to where it is now (the anchor is the other end of the selection).
    private void Announce(CaretMove move, TextPosition from, TextPosition anchor, TextPosition to, bool extend)
    {
        if (_released || SamePosition(from, to) || from.Story.Kind == StoryKind.HeaderFooter || to.Story.Kind == StoryKind.HeaderFooter || ActiveLayout() is not { } layout)
        {
            return;
        }

        var before = ProjectionOf(layout, from);
        var after = ReferenceEquals(from.Paragraph, to.Paragraph) ? before : ProjectionOf(layout, to);

        // A move that makes the selection shorter (the caret goes back towards the anchor, in one paragraph) takes text out of it.
        var unselecting = extend && ReferenceEquals(anchor.Paragraph, from.Paragraph) && ReferenceEquals(anchor.Paragraph, to.Paragraph)
            && Math.Abs(to.Offset - anchor.Offset) < Math.Abs(from.Offset - anchor.Offset);
        (int Start, int End)? line = null;
        if (!extend && move is CaretMove.Up or CaretMove.Down or CaretMove.PageUp or CaretMove.PageDown or CaretMove.LineStart or CaretMove.LineEnd
            && layout.Move(to, CaretMove.LineStart, null, PageHint) is { } start && layout.Move(to, CaretMove.LineEnd, null, PageHint) is { } end
            && ReferenceEquals(start.Paragraph, to.Paragraph) && ReferenceEquals(end.Paragraph, to.Paragraph))
        {
            line = (start.Offset, end.Offset);
        }

        if (CaretAnnouncer.Describe(CaretAnnouncer.KindOf(move), before, from.Offset, after, to.Offset, extend && !unselecting, unselecting, line) is { } text)
        {
            Say(text);
        }
    }

    // One announcement: the text goes into the live region. The same text twice in a row would not change the region, so every other one gets a trailing space (a reader ignores it).
    private void Say(string text)
    {
        _announced = text;
        _announcements++;
        if (_announcer is null)
        {
            var block = new AnnouncerBlock();
            VisualChildren.Insert(VisualChildren.IndexOf(_vertical), block);
            LogicalChildren.Add(block);
            _announcer = block;
            InvalidateMeasure();
            (ControlAutomationPeer.FromElement(this) as PageViewAutomationPeer)?.RaiseChildrenChanged();
            var generation = _announcements;
            if (FirstAnnouncementDelay > TimeSpan.Zero)
            {
                DispatcherTimer.RunOnce(() => Speak(text, generation), FirstAnnouncementDelay);
                return;
            }
        }

        Speak(text, _announcements);
    }

    private void Speak(string text, int generation)
    {
        // A newer announcement was made while this one waited: it has spoken, this one is stale.
        if (_released || _announcer is not { } block || generation != _announcements)
        {
            return;
        }

        _announceToggle = string.Equals(block.Text?.TrimEnd(), text, StringComparison.Ordinal) && !_announceToggle;
        block.Speak(_announceToggle ? text + " " : text);
    }

    /// <summary>The live region: a text block of one pixel that is invisible, takes no input and no focus, and raises a name change through its peer whenever it is given a text.</summary>
    private sealed class AnnouncerBlock : TextBlock
    {
        public AnnouncerBlock()
        {
            Width = 1;
            Height = 1;
            Opacity = 0;
            IsHitTestVisible = false;
            Focusable = false;
            ClipToBounds = true;
            AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Assertive);
        }

        internal void Speak(string text)
        {
            var old = Text;
            Text = text;
            (ControlAutomationPeer.FromElement(this) as AnnouncerPeer)?.NameChanged(old, text);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new AnnouncerPeer(this);
    }

    private sealed class AnnouncerPeer(AnnouncerBlock owner) : ControlAutomationPeer(owner)
    {
        internal void NameChanged(string? oldName, string? newName) => RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, oldName, newName);

        protected override string? GetNameCore() => owner.Text;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }
}
