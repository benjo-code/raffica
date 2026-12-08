using Avalonia.Controls;
using Raffica.Write.Documents;

namespace Raffica.Write.Editing;

/// <summary>
/// The frame's one notification row, shared by the once-per-document bars. Each document session offers at most one control per <see cref="NoticeKind"/>; the row shows the control of the active tab with the highest priority (the order of
/// <see cref="NoticeKind"/>), so a bar that is cleared or dismissed hands the row to the next one. The slot touches the row only through the two delegates and never replaces a control it did not put there.
/// </summary>
internal sealed class NoticeSlot(Func<Control?> current, Action<Control?> show)
{
    private static readonly NoticeKind[] s_byPriority = [.. Enum.GetValues<NoticeKind>().OrderBy(kind => (int)kind)];

    private readonly Dictionary<(WriteTab Tab, NoticeKind Kind), Control> _offered = [];
    private Control? _shown;

    /// <summary>The control the slot put into the row and that is still there; null when the row is empty or holds something else.</summary>
    public Control? Shown => _shown is not null && ReferenceEquals(current(), _shown) ? _shown : null;

    /// <summary>The control offered for a tab and kind; null when there is none.</summary>
    public Control? Offered(WriteTab tab, NoticeKind kind) => _offered.GetValueOrDefault((tab, kind));

    /// <summary>Registers (or replaces) the control of a kind for a tab. The row follows at the next <see cref="Sync"/>.</summary>
    public void Offer(WriteTab tab, NoticeKind kind, Control control)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(control);
        _offered[(tab, kind)] = control;
    }

    /// <summary>Takes the control of a kind away from a tab (dismissed, or not needed any more). The row follows at the next <see cref="Sync"/>.</summary>
    public void Clear(WriteTab tab, NoticeKind kind)
    {
        ArgumentNullException.ThrowIfNull(tab);
        _offered.Remove((tab, kind));
    }

    /// <summary>Takes every control of a closed tab away.</summary>
    public void Forget(WriteTab tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        foreach (var kind in s_byPriority)
        {
            _offered.Remove((tab, kind));
        }
    }

    /// <summary>Puts the control of the active tab with the highest priority into the row, or empties the row when it holds one of ours and the tab has none.</summary>
    public void Sync(WriteTab? activeTab)
    {
        if (activeTab is not null)
        {
            foreach (var kind in s_byPriority)
            {
                if (_offered.TryGetValue((activeTab, kind), out var control))
                {
                    if (!ReferenceEquals(current(), control))
                    {
                        show(control);
                    }

                    _shown = control;
                    return;
                }
            }
        }

        if (_shown is not null && ReferenceEquals(current(), _shown))
        {
            show(null);
        }

        _shown = null;
    }
}
