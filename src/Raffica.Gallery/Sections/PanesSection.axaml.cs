using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Raffica.Gallery.FrameDemo;

namespace Raffica.Gallery.Sections;

/// <summary>
/// The side indexes, the panes and the status bar as the apps use them, on a strip of desk: a side index with a pane sheet (count, rows and footer)
/// at each side of the window, and below it the status bar of buttons (page, word count and language items, the view switch and the zoom cluster).
/// The tabs swap the panes and the buttons answer, nothing else happens; they are the very parts of the frame demo (<c>--view frame</c>).
/// </summary>
internal sealed partial class PanesSection : UserControl
{
    public PanesSection()
    {
        InitializeComponent();
        Title.Text = GalleryStrings.SectionPanes;

        var panes = new DemoPaneSet(_ => { }, () => { });
        var strip = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,48,Auto,Auto"), Height = 360, HorizontalAlignment = HorizontalAlignment.Left };
        Place(strip, panes.LeftIndex, 0);
        Place(strip, panes.LeftPane, 1);
        Place(strip, panes.RightPane, 3);
        Place(strip, panes.RightIndex, 4);
        AddRow(GalleryStrings.RowPaneSheet, Desk(strip));

        var status = new DemoStatus(_ => { }, panes.Commands[(int)DemoPane.Outline]);
        status.Bar.Width = 900;
        status.Bar.HorizontalAlignment = HorizontalAlignment.Left;
        AddRow(GalleryStrings.RowStatusBar, Desk(status.Bar));
    }

    private static void Place(Grid grid, Control part, int column)
    {
        Grid.SetColumn(part, column);
        grid.Children.Add(part);
    }

    // The parts stand on the desk of the window, as they do in the frame.
    private static Border Desk(Control content)
    {
        var desk = new Border { Child = content, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0) };
        desk.Bind(Border.BackgroundProperty, desk.GetResourceObservable("Raffica.Brush.Surface.Desk"));
        return desk;
    }

    private void AddRow(string label, Control content)
    {
        Rows.Children.Add(new TextBlock { Text = label, Classes = { "label" } });
        Rows.Children.Add(content);
    }
}
