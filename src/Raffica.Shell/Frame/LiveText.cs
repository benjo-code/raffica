using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Raffica.Shell.Frame;

/// <summary>
/// A text that a screen reader reads out when it changes: an assertive live region whose peer says that its name changed, which the peer of a plain
/// <see cref="TextBlock"/> does not. A text that goes is not told (there is nothing to read), so the same words set again after an empty text are read again. It stays an element for assistive technology while it is empty, so the region is known before its first text.
/// </summary>
internal sealed class LiveText : TextBlock
{
    static LiveText() => TextProperty.Changed.AddClassHandler<LiveText>((text, e) =>
    {
        ReaderNode.Ensure(text);
        (ControlAutomationPeer.FromElement(text) as LiveTextPeer)?.NameChanged(e.OldValue as string, e.NewValue as string);
    });

    public LiveText() => AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Assertive);

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override AutomationPeer OnCreateAutomationPeer() => new LiveTextPeer(this);

    private sealed class LiveTextPeer(LiveText owner) : ControlAutomationPeer(owner)
    {
        internal void NameChanged(string? oldName, string? newName)
        {
            if (!string.IsNullOrEmpty(newName))
            {
                RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, oldName, newName);
            }
        }

        protected override string? GetNameCore() => owner.Text;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }
}
