using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Raffica.Shell.Controls;

namespace Raffica.Shell.Frame;

/// <summary>
/// The parts of a pane's footer (<see cref="IPaneSheet.Footer"/>): what the commands act on at the left and flat buttons, 26 px wide with an icon alone, at the right.
/// </summary>
public static class PaneFooter
{
    private const int IconSize = 15;

    /// <summary>The row of the footer: <paramref name="left"/> at the left edge and <paramref name="right"/> at the right one.</summary>
    public static Grid Row(Control left, Control right)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(right, 2);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    /// <summary>The small label that names what the commands act on, for example "Heading".</summary>
    public static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
        label.Classes.Add("index-small");
        return label;
    }

    /// <summary>A group of buttons, 2 px apart.</summary>
    public static StackPanel Group(params Control[] buttons)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        group.Children.AddRange(buttons);
        return group;
    }

    /// <summary>A flat button with an icon alone (<paramref name="icon"/> without <c>Raffica.Icon.</c>); its name is the tooltip and the name for assistive technology.</summary>
    public static Button IconButton(string icon, string name, Action click)
    {
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentNullException.ThrowIfNull(click);
        var button = Quiet(Icon(icon), name, click);
        button.Width = 26;
        button.Padding = new Thickness(0);
        ToolTip.SetTip(button, name);
        return button;
    }

    /// <summary>A flat button with an icon and its name.</summary>
    public static Button TextButton(string icon, string name, Action click)
    {
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentNullException.ThrowIfNull(click);
        var text = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
        return Quiet(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon(icon), text } }, name, click);
    }

    /// <summary>
    /// The button of <paramref name="part"/> (the footer, a list of the pane) that has the keyboard turned off, or the row that has it goes: once the window has settled, <paramref name="place"/> puts the keyboard elsewhere in the pane.
    /// It is not asked when something else took the keyboard meanwhile (a card, the document).
    /// </summary>
    public static void PassKeyboardOn(Control part, Action place)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(place);
        part.Dispatcher.Post(
            () =>
            {
                if (TopLevel.GetTopLevel(part)?.FocusManager is { } manager && manager.GetFocusedElement() is null or Control { IsEffectivelyEnabled: false })
                {
                    place();
                }
            },
            DispatcherPriority.Input);
    }

    private static Button Quiet(Control content, string name, Action click)
    {
        var button = new Button { Content = content };
        button.Classes.Add("quiet");
        AutomationProperties.SetName(button, name);
        ToolTip.SetShowOnDisabled(button, true);
        button.Click += (_, _) => click();
        return button;
    }

    private static StrokeIcon Icon(string name)
    {
        var icon = new StrokeIcon { Size = IconSize, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(StrokeIcon.DataProperty, icon.GetResourceObservable("Raffica.Icon." + name, value => value as Geometry));
        return icon;
    }
}
