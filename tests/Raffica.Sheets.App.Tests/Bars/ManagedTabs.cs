using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Model;
using Raffica.Sheets.Tests.Support;
using Raffica.SheetsApp.Tests.Editing;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>A workbook in a window whose sheets are managed on their tabs, with real keys and a real pointer.</summary>
internal sealed class ManagedTabs(EditedSheet sheet)
{
    private double _beside = 4;

    public EditedSheet Sheet { get; } = sheet;

    public SheetsWindow Window => Sheet.Window;

    public SheetTabStrip Strip => (SheetTabStrip)Sheet.Tab.View.SheetTabs!;

    public TextBox? Box => Strip.NameBox;

    /// <summary>The names of all sheets in their order, the one on screen in brackets.</summary>
    public string Names => string.Join(' ', Sheet.Tab.Outline.Sheets.Select(each => each.Id == Sheet.Tab.ActiveSheet ? $"[{each.Name}]" : each.Name));

    public IInputElement? Focused => Window.FocusManager!.GetFocusedElement();

    /// <summary>A workbook with these sheets, each with its number in A1; one in round brackets is hidden.</summary>
    public static byte[] Content(string names, string workbook = "", string formula = "") => names.Split(' ').Index().Aggregate(
        new XlsxBuilder(),
        (builder, each) => builder.Sheet(
            string.Create(CultureInfo.InvariantCulture, $"<row r=\"1\"><c r=\"A1\"><v>{each.Index + 1}</v></c>{formula}</row>"),
            name: each.Item.Trim('(', ')'),
            state: each.Item.StartsWith('(') ? "hidden" : null)).Workbook(before: workbook).Build();

    public static Task<ManagedTabs> OpenAsync(WindowFixture fixture, string names, string? shown = null) => OpenAsync(fixture, Content(names), shown);

    public static async Task<ManagedTabs> OpenAsync(WindowFixture fixture, byte[] content, string? shown = null)
    {
        var tabs = new ManagedTabs(await EditedSheet.OpenAsync(fixture, content));
        await WaitAsync(() => !tabs.Sheet.Tab.IsReading && tabs.Sheet.Tab.Session.IsIdle);
        if (shown is not null)
        {
            tabs.Sheet.Tab.ShowSheet(tabs.IdOf(shown));
        }

        Layout(tabs.Window);
        return tabs;
    }

    public SheetId IdOf(string name) => Sheet.Tab.Outline.Sheets.Single(each => each.Name == name).Id;

    public SheetTab TabOf(string name) => Strip.List.GetRealizedContainers().Cast<SheetTab>().Single(each => each.Model!.Name == name);

    /// <summary>The middle of a control, or the place as far from it as is said.</summary>
    public Point At(Control control, double dx = 0) => control.TranslatePoint(new Point((control.Bounds.Width / 2) + dx, control.Bounds.Height / 2), Window)!.Value;

    public void Click(Control control, MouseButton button = MouseButton.Left)
    {
        Layout(Window);

        // Two clicks soon after each other at one place are a double click: those of a test are a few pixels apart.
        _beside = -_beside;
        var at = At(control, _beside);
        Window.MouseDown(at, button);
        Window.MouseUp(at, button);
        Layout(Window);
    }

    public void DoubleClick(Control control)
    {
        Click(control);
        var at = At(control, _beside);
        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
        Layout(Window);
    }

    /// <summary>Opens the box of a sheet with F2 on its tab, and types a name in place of the old one when there is one to type.</summary>
    public void Rename(string sheet, string? name = null)
    {
        TabOf(sheet).Focus(NavigationMethod.Tab);
        Sheet.Press(PhysicalKey.F2);
        Layout(Window);
        if (name is not null)
        {
            Box!.SelectAll();
            if (name.Length == 0)
            {
                Sheet.Press(PhysicalKey.Delete);
            }
            else
            {
                Window.KeyTextInput(name);
                Pump();
            }
        }
    }

    public async Task SettleAsync() => await Sheet.SettleAsync();

    /// <summary>The whole tab stands inside of the strip.</summary>
    public void AssertInView(string name)
    {
        var tab = TabOf(name);
        var left = tab.TranslatePoint(default, Strip.List)!.Value.X;
        Assert.InRange(left, -0.5, Strip.List.Bounds.Width);
        Assert.InRange(left + tab.Bounds.Width, 0, Strip.List.Bounds.Width + 0.5);
    }
}
