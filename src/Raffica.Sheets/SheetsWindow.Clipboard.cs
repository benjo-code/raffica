using Avalonia.Input.Platform;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Editing;

namespace Raffica.Sheets;

/// <summary>Cut, copy and paste of the cells. A text box that has the keyboard has these keys for itself.</summary>
internal sealed partial class SheetsWindow
{
    private Func<ISheetsClipboard>? _openClipboard;

    /// <summary>Gives the clipboard, for the first command that needs it (tests replace it).</summary>
    internal Func<ISheetsClipboard> OpenClipboard
    {
        get => _openClipboard ??= () => new AvaloniaSheetsClipboard(() => Clipboard);
        set => _openClipboard = value;
    }

    /// <summary>What was cut or copied. Null as long as nobody did, nor pasted.</summary>
    internal CellClipboard? Clips { get; private set; }

    private CellClipboard ClipsMade()
    {
        if (Clips is null)
        {
            Clips = new CellClipboard(OpenClipboard());
            Clips.Changed += RefreshStateOfCell;
            Clips.Noted += note =>
            {
                // Out first, so that the same words again are read out again.
                Status.Message = null;
                Status.Message = note;
            };
        }

        return Clips;
    }

    private void TakeCells(bool isCut)
    {
        if (Workspace.Active is { } tab)
        {
            FocusDocument(evenFromAnotherPart: true);
            ClipsMade().Take(tab, isCut);
        }
    }

    private void PasteCells(PasteWhat? what)
    {
        if (Workspace.Active is { } tab && what is { } part)
        {
            FocusDocument(evenFromAnotherPart: true);
            ClipsMade().Paste(tab, part);
        }
    }

    private void AttachClipboard(SheetsTab tab)
    {
        tab.View.Cells.Escaped = () => Clips?.End() == true;
        tab.Changed += () => Clips?.Follow(tab);
    }
}
