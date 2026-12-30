using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Grid;

// A short note beside a cell, with at most one thing to do about it. It goes with the next key or press.
internal sealed partial class GridView
{
    // Away from the cell that was entered into and from the one the input went to.
    private const double NoteGap = 6;

    private Border? _note;
    private CellRef _noteCell;

    /// <summary>The note beside a cell, null while there is none.</summary>
    internal Border? Note => _note;

    /// <param name="action">The button, or null for none: what it says, its whole name and what it does.</param>
    public void ShowNote(CellRef cell, string text, (string Label, string Name, Action Run)? action)
    {
        HideNote();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var words = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        words.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Raffica.Brush.Text.Primary"));
        row.Children.Add(words);
        if (action is { } todo)
        {
            // The keyboard stays in the cells.
            var button = new Button { Content = todo.Label, Focusable = false };
            AutomationProperties.SetName(button, todo.Name);
            button.Click += (_, _) =>
            {
                HideNote();
                todo.Run();
            };
            row.Children.Add(button);
        }

        _noteCell = cell;
        _note = new Border { Child = row, Padding = new Thickness(8, 3), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) };
        _note.Bind(Border.BackgroundProperty, this.GetResourceObservable("Raffica.Brush.Surface.Band"));
        _note.Bind(Border.BorderBrushProperty, this.GetResourceObservable("Raffica.Brush.Edge.Sheet"));
        VisualChildren.Insert(VisualChildren.IndexOf(_vertical), _note);
        LogicalChildren.Add(_note);
        InvalidateMeasure();
    }

    public void HideNote()
    {
        if (_note is { } note)
        {
            _note = null;
            VisualChildren.Remove(note);
            LogicalChildren.Remove(note);
        }
    }

    private void ArrangeNote()
    {
        if (_note is not { } note || Scene is not { } scene)
        {
            return;
        }

        var (place, region) = PlaceOf(scene.Sheet.MergeAt(_noteCell) ?? new CellRange(_noteCell, _noteCell));
        var size = note.DesiredSize;
        var x = Math.Max(region.X, Math.Min(place.Right + NoteGap, _view.Width - size.Width));
        var y = Math.Max(region.Y, Math.Min(place.Bottom + NoteGap, _view.Height - size.Height));
        note.Arrange(new Rect(x, y, size.Width, size.Height));
    }
}
