using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;

namespace Raffica.Sheets.Bars;

/// <summary>The notes about the sheet that is shown. What was on screen when the user closed the bar is not said again for that sheet; a note of another kind opens the bar again, alone.</summary>
internal sealed class NotesBar : UserControl
{
    private readonly HashSet<(int Sheet, SheetNoteKind Kind)> _closed = [];
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private int _sheet;
    private IReadOnlyList<SheetNote> _notes = [];

    public NotesBar()
    {
        AutomationProperties.SetName(this, SheetsStrings.SheetNotesName);
        var icon = new StrokeIcon { Size = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(StrokeIcon.DataProperty, this.GetResourceObservable("Raffica.Icon.Info"));
        icon.Bind(StrokeIcon.StrokeProperty, this.GetResourceObservable("Raffica.Brush.Text.Secondary"));
        CloseButton = BarParts.CloseButton(SheetsStrings.CloseSheetNotes, Close);
        Avalonia.Controls.Grid.SetColumn(_text, 1);
        Avalonia.Controls.Grid.SetColumn(CloseButton, 2);
        var frame = new Border
        {
            MinHeight = 34,
            Padding = new Thickness(8, 3, 6, 3),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { icon, _text, CloseButton } },
        };
        frame.Bind(Border.BackgroundProperty, this.GetResourceObservable("Raffica.Brush.Surface.Band"));
        frame.Bind(Border.BorderBrushProperty, this.GetResourceObservable("Raffica.Brush.Edge.Sheet"));
        Content = frame;
    }

    /// <summary>The user closed the bar, which is hidden now.</summary>
    public event Action? Closed;

    internal Button CloseButton { get; }

    internal string? Text => _text.Text;

    /// <summary>Shows what was not closed yet of the notes of a sheet, and nothing when there is none.</summary>
    public void Show(int sheet, IReadOnlyList<SheetNote> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        (_sheet, _notes) = (sheet, [.. notes.Where(n => !_closed.Contains((sheet, n.Kind)))]);
        _text.Text = string.Join(' ', _notes.Select(n => n.Text));
        IsVisible = _notes.Count > 0;
    }

    private void Close()
    {
        _closed.UnionWith(_notes.Select(n => (_sheet, n.Kind)));
        Show(_sheet, []);
        Closed?.Invoke();
    }
}
