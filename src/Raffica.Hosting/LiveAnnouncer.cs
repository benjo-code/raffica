using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Raffica.Shell.Frame;

namespace Raffica.Hosting;

/// <summary>
/// Tells a screen reader a text that no control shows: it is put into a one pixel, invisible text block that is an assertive live region, and the reader says what the block's name becomes.
/// For a control that draws its content itself and exposes no text to assistive technology.
/// </summary>
/// <remarks>
/// The block is made by the first text, on the UI thread, and given to the owner once (the <c>attach</c> of the constructor puts it among its children, raises the change of its automation children and
/// lays it out at one pixel). The first text is delayed by <see cref="FirstDelay"/> once: a platform bridge creates the node of a new child only when a reader asks for the children, which it
/// does a few milliseconds after the change of children is raised, and a name change before that has no node to raise an event (measured on Windows with UI Automation,
/// <c>tools/live/uia-live-region.ps1</c>). Narrator does not ask at all, so <see cref="ReaderNode"/> makes the node on Windows. A text said within the delay replaces the pending one. The block and its peer are one place: the peer raises the name change that the live region
/// needs, as a plain <see cref="TextBlock"/> does not. UI thread only.
/// </remarks>
internal sealed class LiveAnnouncer
{
    private readonly Action<Control> _attach;
    private Region? _region;
    private bool _toggle;
    private string? _pendingText;
    private bool _firstPending;
    private bool _released;

    /// <param name="attach">Puts the region into the owner; called once, at the first text.</param>
    public LiveAnnouncer(Action<Control> attach)
    {
        ArgumentNullException.ThrowIfNull(attach);
        _attach = attach;
    }

    /// <summary>How long the first text waits for a reader to find the new live region; zero in tests that look at the first text at once.</summary>
    public TimeSpan FirstDelay { get; set; } = TimeSpan.FromMilliseconds(120);

    /// <summary>How many texts were said.</summary>
    public int Count { get; private set; }

    /// <summary>How many times a text was put into the live region (a second text inside the first delay does not add one).</summary>
    public int Speaks { get; private set; }

    /// <summary>The last text said, whether or not it is in the region yet; null before the first.</summary>
    public string? Last { get; private set; }

    /// <summary>The text the live region holds now (the first one is delayed).</summary>
    public string? RegionText => _region?.Text?.TrimEnd();

    /// <summary>Whether the live region exists: not before the first text.</summary>
    public bool Exists => _region is not null;

    /// <summary>Says the text. The same text twice in a row would not change the region, so every other one gets a trailing space (a reader ignores it).</summary>
    public void Say(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_released)
        {
            return;
        }

        Last = text;
        Count++;
        if (_firstPending)
        {
            // The reader has not found the region yet: only the newest text is kept and the one timer speaks it (a text spoken now could be lost).
            _pendingText = text;
            return;
        }

        if (_region is null)
        {
            _region = new Region();
            _attach(_region);
            if (FirstDelay > TimeSpan.Zero)
            {
                _firstPending = true;
                _pendingText = text;
                DispatcherTimer.RunOnce(SpeakPending, FirstDelay);
                return;
            }
        }

        Speak(text);
    }

    /// <summary>The owner is gone: nothing is said any more, a text that waits for the first delay included.</summary>
    public void Release() => _released = true;

    private void SpeakPending()
    {
        _firstPending = false;
        var text = _pendingText;
        _pendingText = null;
        if (text is not null)
        {
            Speak(text);
        }
    }

    private void Speak(string text)
    {
        if (_released || _region is not { } region)
        {
            return;
        }

        _toggle = string.Equals(region.Text?.TrimEnd(), text, StringComparison.Ordinal) && !_toggle;
        Speaks++;
        region.Speak(_toggle ? text + " " : text);
    }

    /// <summary>The live region: a text block of one pixel that is invisible, takes no input and no focus, and raises a name change through its peer whenever it is given a text.</summary>
    private sealed class Region : TextBlock
    {
        public Region()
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
            ReaderNode.Ensure(this);
            (ControlAutomationPeer.FromElement(this) as RegionPeer)?.NameChanged(old, text);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new RegionPeer(this);
    }

    private sealed class RegionPeer(Region owner) : ControlAutomationPeer(owner)
    {
        internal void NameChanged(string? oldName, string? newName) => RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, oldName, newName);

        protected override string? GetNameCore() => owner.Text;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }
}
