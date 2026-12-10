using Raffica.Shell.Frame;

namespace Raffica.Write;

/// <summary>
/// The Alt key tips of the window: a bare Alt (or F10) shows the letters of the ribbon tabs, then the codes of the commands; <c>Q</c> goes to the command search, <c>6</c> to the outline pane and <c>7</c> to the pane
/// of the right slot (the two while they are open), <c>S</c> is File (Start) and <c>1</c>, <c>2</c> and <c>3</c> are Save, Undo and Redo of quick access (while they show). macOS has none, as in the PDF app: Option types characters there and the menu bar replaces the codes.
/// </summary>
internal sealed partial class WriteWindow
{
    private const string OutlineKeyTip = "6";
    private const string RightPaneKeyTip = "7";

    private IDisposable? _keyTips;

    /// <summary>Whether the window offers the Alt key tips.</summary>
    internal bool HasKeyTips { get; }

    private void AttachKeyTips()
    {
        if (!HasKeyTips)
        {
            return;
        }

        FieldCodeTarget[] targets =
        [
            new("Q", TitleSearch.FocusAndSelect),
            new(OutlineKeyTip, () => FocusPaneByKeyTip(_outlineHost)),
            new(RightPaneKeyTip, () => FocusPaneByKeyTip(_formattingHost)),
            new(StartKeyTip, ShowStart),
            new(QuickAccessKeyTip(0), () => RunQuickAccess(0)),
            new(QuickAccessKeyTip(1), () => RunQuickAccess(1)),
            new(QuickAccessKeyTip(2), () => RunQuickAccess(2)),
        ];
        _keyTips = FieldCodeInput.Attach(this, new FieldCodeSession(Ribbon.Definition!), Ribbon, Status, targets);
    }

    private void FocusPaneByKeyTip(Pane? pane)
    {
        if (pane is not null)
        {
            _paneFocus.Focus(pane);
        }
    }

    // A pane carries its code from the moment it is made; the badge shows only while the pane is on screen.
    private void MarkKeyTip(Pane pane, string code)
    {
        if (HasKeyTips)
        {
            FieldCodeBadge.SetCode(pane, code);
        }
    }
}
