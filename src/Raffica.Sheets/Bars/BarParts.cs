using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Raffica.Shell.Controls;

namespace Raffica.Sheets.Bars;

/// <summary>What the bars of a page have in common.</summary>
internal static class BarParts
{
    /// <param name="name">What the button says it does: two bars stand below each other, each with one.</param>
    public static Button CloseButton(string name, Action close)
    {
        var icon = new StrokeIcon { Size = 16 };
        icon.Bind(StrokeIcon.DataProperty, icon.GetResourceObservable("Raffica.Icon.X"));
        var button = new Button { Classes = { "icon" }, Content = icon, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => close();
        return button;
    }
}
