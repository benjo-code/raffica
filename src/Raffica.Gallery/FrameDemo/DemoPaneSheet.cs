using Avalonia.Controls;
using Raffica.Shell.Frame;

namespace Raffica.Gallery.FrameDemo;

/// <summary>The content of a demo pane: the rows (or cards) of the pane, the count shown in its header and the control of its footer.</summary>
internal sealed class DemoPaneSheet : Border, IPaneSheet
{
    private int? _count;

    public DemoPaneSheet(Control content, Control? footer, int? count)
    {
        Child = content;
        Footer = footer;
        _count = count;
    }

    /// <inheritdoc />
    public event Action? SheetChanged;

    /// <inheritdoc />
    public int? Count
    {
        get => _count;
        set
        {
            if (_count != value)
            {
                _count = value;
                SheetChanged?.Invoke();
            }
        }
    }

    /// <inheritdoc />
    public Control? Footer { get; }
}
