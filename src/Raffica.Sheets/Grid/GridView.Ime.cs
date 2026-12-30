using Avalonia;
using Avalonia.Input.TextInput;

namespace Raffica.Sheets.Grid;

// What an input method sees of the cells: only where the cell is. What it composes shows in its own window, and the finished text comes as typed characters, which open the entry.
internal sealed partial class GridView
{
    private ImeClient? _ime;

    private void AttachIme() => TextInputMethodClientRequested += (_, e) => e.Client = _ime ??= new ImeClient(this);

    private Rect PlaceOfInput() => Scene is null || _geometry is null ? default : PlaceOf(new Model.CellRange(_selection.Input, _selection.Input)).Place;

    private sealed class ImeClient(GridView view) : TextInputMethodClient
    {
        public override Visual TextViewVisual => view;

        public override bool SupportsPreedit => false;

        public override bool SupportsSurroundingText => false;

        public override string SurroundingText => string.Empty;

        public override Rect CursorRectangle => view.PlaceOfInput();

        public override TextSelection Selection { get => default; set { } }

        public void Moved() => RaiseCursorRectangleChanged();
    }
}
