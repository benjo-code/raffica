using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;

namespace Raffica.Gallery.FrameDemo;

/// <summary>Makes the small controls the demo panes and the status bar are built of.</summary>
internal static class DemoIcon
{
    /// <summary>A stroke icon of <paramref name="size"/> (14, 15 or 16) from the resource <c>Raffica.Icon.&lt;name&gt;</c>, in the colour it is placed in or in the token <paramref name="stroke"/>.</summary>
    public static StrokeIcon Create(string name, int size, string? stroke = null)
    {
        var icon = new StrokeIcon { Size = size, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(StrokeIcon.DataProperty, icon.GetResourceObservable("Raffica.Icon." + name, value => value as Geometry));
        if (stroke is not null)
        {
            icon.Bind(StrokeIcon.StrokeProperty, icon.GetResourceObservable(stroke));
        }

        return icon;
    }

    /// <summary>A quiet icon button (26 x 26) of a pane's footer or a comment, named for assistive technology and for its tooltip.</summary>
    public static Button Quiet(string icon, string name, Action run)
    {
        var button = new Button { Width = 26, Padding = new Thickness(0), Content = Create(icon, 15, "Raffica.Brush.Text.Secondary") };
        button.Classes.Add("quiet");
        Name(button, name);
        button.Click += (_, _) => run();
        return button;
    }

    /// <summary>A quiet button with an icon and a text (Reply, Resolve).</summary>
    public static Button Quiet(string icon, string text, string name, Action run)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Create(icon, 15, "Raffica.Brush.Text.Secondary"), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
        var button = new Button { Content = row };
        button.Classes.Add("quiet");
        Name(button, name);
        button.Click += (_, _) => run();
        return button;
    }

    private static void Name(Button button, string name)
    {
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
    }
}
