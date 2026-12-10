using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Platform.MacOS;
using Xunit;
using static Raffica.WriteApp.Tests.Frame.WriteFrameHelpers;

namespace Raffica.WriteApp.Tests.Frame;

/// <summary>The document chips of the Write window (calls 4, 5, 7 and 8 of milestone 1.3.2): "+" makes a blank document, a drag or the chip's menu moves the workspace, and "tabs only" is a saved setting.</summary>
public sealed class WriteChipTests
{
    private static string[] WorkspaceTitles(WriteWindow window) => [.. window.Workspace.Tabs.Select(t => t.Title)];

    private static string[] ChipTitles(WriteWindow window) => [.. window.Bar.Tabs.Items.Select(t => t.Title)];

    [AvaloniaFact]
    public async Task PlusMakesABlankDocument()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var plus = window.Bar.Tabs.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_New");
        Assert.Equal(ShellStrings.NewDocument, AutomationProperties.GetName(plus));

        Click(plus);

        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        var tab = window.Workspace.Active!;
        Assert.Null(tab.Path);
        Assert.Same(tab.Tab, window.Bar.Tabs.Selected);
        Assert.Same(window.DocumentPane, window.Frame.Document);
    }

    [AvaloniaFact]
    public async Task ADragMovesTheDocumentAndCtrlTabFollows()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx", "c.docx");
        Layout(window);

        // a goes into the gap between b and c.
        var from = CentreOf(window, ChipOf(window, tabs[0]));
        var b = ChipOf(window, tabs[1]);
        var gap = b.TranslatePoint(new Point(b.Bounds.Width + 1, b.Bounds.Height / 2), window)!.Value;
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X + 10, from.Y), RawInputModifiers.LeftMouseButton);
        window.MouseMove(gap, RawInputModifiers.LeftMouseButton);
        window.MouseUp(gap, MouseButton.Left);
        WindowFixture.Pump();

        Assert.Equal(["b.docx", "a.docx", "c.docx"], WorkspaceTitles(window));
        Assert.Equal(["b.docx", "a.docx", "c.docx"], ChipTitles(window));

        // The workspace moved, so Ctrl+Tab follows the new order: from c it wraps to b (in the old order it would have been a).
        window.Workspace.Select(tabs[2]);
        WindowFixture.Pump();
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
        WindowFixture.Pump();
        Assert.Same(tabs[1], window.Workspace.Active);
        Assert.Same(tabs[1].Tab, window.Bar.Tabs.Selected);
    }

    [AvaloniaFact]
    public async Task MoveRightFromTheMenuMovesTheWorkspace()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        Layout(window);

        // The keyboard path of the reorder: the Menu key on the focused chip, then Move right.
        var chip = ChipOf(window, tabs[0]);
        Assert.True(chip.Focus(NavigationMethod.Tab));
        WindowFixture.Pump();
        Assert.Same(chip, window.FocusManager!.GetFocusedElement());
        window.KeyPress(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        window.KeyRelease(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        WindowFixture.Pump();
        var menu = (ContextMenu)typeof(DocumentTabs).GetProperty("ChipMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window.Bar.Tabs)!;
        Assert.True(menu.IsOpen);
        menu.Items.OfType<MenuItem>().Single(i => i.Name == "PART_ChipMoveRight").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        WindowFixture.Pump();

        Assert.Equal(["b.docx", "a.docx"], WorkspaceTitles(window));
        Assert.Equal(["b.docx", "a.docx"], ChipTitles(window));
        Assert.Same(tabs[1], window.Workspace.Active);
    }

    [AvaloniaFact]
    public async Task CtrlWOnAFocusedChipClosesThatDocument()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        Layout(window);
        var command = (RawInputModifiers)(int)Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers;

        // The focused chip is the user's target: Ctrl+W closes a, not the active b.
        Assert.True(ChipOf(window, tabs[0]).Focus(NavigationMethod.Tab));
        WindowFixture.Pump();
        Assert.Same(ChipOf(window, tabs[0]), window.FocusManager!.GetFocusedElement());
        window.KeyPressQwerty(PhysicalKey.W, command);
        window.KeyReleaseQwerty(PhysicalKey.W, command);
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        Assert.Same(tabs[1], Assert.Single(window.Workspace.Tabs));

        // Elsewhere Ctrl+W closes the active document.
        window.ActiveView!.Focus();
        WindowFixture.Pump();
        window.KeyPressQwerty(PhysicalKey.W, command);
        window.KeyReleaseQwerty(PhysicalKey.W, command);
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
    }

    [AvaloniaFact]
    public async Task CmdWOfTheMacMenuOnAFocusedChipClosesThatDocument()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tabs = await OpenCopiesAsync(fixture, window, "a.docx", "b.docx");
        Layout(window);

        // On a Mac, Cmd+W is the key equivalent of the menu's Close tab item and reaches the menu before any control: the item closes the focused chip's
        // document as Ctrl+W does on Windows and Linux, not the active one.
        var menu = new WriteMacMenu(() => window, () => Task.CompletedTask, WriteMenuPart.Window);
        menu.Refresh();
        var file = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuFile).Menu!;
        var close = file.Items.OfType<NativeMenuItem>().Single(i => i.Header == WriteStrings.MenuCloseTab);
        Assert.Equal(KeyGesture.Parse("Meta+W"), close.Gesture);

        Assert.True(ChipOf(window, tabs[0]).Focus(NavigationMethod.Tab));
        WindowFixture.Pump();
        Assert.True(close.Command!.CanExecute(null));
        close.Command.Execute(null);
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        Assert.Same(tabs[1], Assert.Single(window.Workspace.Tabs));

        // Elsewhere the item closes the active document.
        window.ActiveView!.Focus();
        WindowFixture.Pump();
        close.Command.Execute(null);
        await WindowFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
    }

    [AvaloniaFact]
    public async Task TabsOnlyIsSavedAndRestored()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        _ = await OpenCopiesAsync(fixture, window, "a.docx");
        Layout(window);
        Assert.False(window.Ribbon.IsTabsOnly);

        Click(window.Ribbon.TabRow.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_TabsOnly"));
        Assert.True(window.Ribbon.IsTabsOnly);
        Assert.True(window.Settings.Shell.TabsOnly);

        // A second window of the same settings file starts with tabs only; closing the first keeps the setting (its placement is written over the same file).
        window.Close();
        WindowFixture.Pump();
        var second = fixture.Show();
        Assert.True(second.Ribbon.IsTabsOnly);
        Assert.True(new SettingsStore(fixture.SettingsFile).Load().TabsOnly);
    }
}
