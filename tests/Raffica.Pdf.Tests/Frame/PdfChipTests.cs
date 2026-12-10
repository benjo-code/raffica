using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Pdf.Platform.MacOS;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.Pdf.Tests.Frame.PdfFrameHelpers;

namespace Raffica.Pdf.Tests.Frame;

/// <summary>The document chips of the PDF window (calls 4, 5, 7 and 8 of milestone 1.3.2): "+" opens a file, a drag or the chip's menu moves the workspace, Ctrl+W and Cmd+W close a focused chip, and "tabs only" is a saved setting.</summary>
public sealed class PdfChipTests
{
    private static string[] WorkspaceTitles(PdfWindow window) => [.. window.Workspace.Tabs.Select(t => t.Title)];

    private static string[] ChipTitles(PdfWindow window) => [.. window.Bar.Tabs.Items.Select(t => t.Title)];

    [AvaloniaFact]
    public async Task PlusOpensAFile()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var file = Copy(fixture, "a.pdf");
        var plus = Plus(window);

        // The PDF app has no new document: "+" opens a file and says so (call 4).
        Assert.Equal(PdfStrings.OpenFileButton, AutomationProperties.GetName(plus));
        var picked = 0;
        window.FilePicker = () =>
        {
            picked++;
            return Task.FromResult<IReadOnlyList<string>>([file]);
        };

        Click(plus);

        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        Assert.Equal(1, picked);
        var tab = window.Workspace.Active!;
        Assert.Equal("a.pdf", tab.Title);
        Assert.Same(tab.Tab, window.Bar.Tabs.Selected);
        Assert.Same(window.DocumentPane, window.Frame.Document);
    }

    [AvaloniaFact]
    public async Task ADragMovesTheDocumentAndCtrlTabFollows()
    {
        using var fixture = WindowFixture.Create(width: 1280);
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf", "c.pdf");
        PdfRibbonLayoutTests.Layout(window);

        // a goes into the gap between b and c.
        var from = CentreOf(window, ChipOf(window, tabs[0]));
        var b = ChipOf(window, tabs[1]);
        var gap = b.TranslatePoint(new Point(b.Bounds.Width + 1, b.Bounds.Height / 2), window)!.Value;
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point(from.X + 10, from.Y), RawInputModifiers.LeftMouseButton);
        window.MouseMove(gap, RawInputModifiers.LeftMouseButton);
        window.MouseUp(gap, MouseButton.Left);
        ViewFixture.Pump();

        Assert.Equal(["b.pdf", "a.pdf", "c.pdf"], WorkspaceTitles(window));
        Assert.Equal(["b.pdf", "a.pdf", "c.pdf"], ChipTitles(window));

        // The workspace moved, so Ctrl+Tab follows the new order: from c it wraps to b (in the old order it would have been a).
        window.Workspace.Select(tabs[2]);
        ViewFixture.Pump();
        PressKey(window, PhysicalKey.Tab, RawInputModifiers.Control);
        Assert.Same(tabs[1], window.Workspace.Active);
        Assert.Same(tabs[1].Tab, window.Bar.Tabs.Selected);
    }

    [AvaloniaFact]
    public async Task MoveRightFromTheMenuMovesTheWorkspace()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        PdfRibbonLayoutTests.Layout(window);

        // The keyboard path of the reorder: the Menu key on the focused chip, then Move right.
        var chip = ChipOf(window, tabs[0]);
        Assert.True(chip.Focus(NavigationMethod.Tab));
        ViewFixture.Pump();
        Assert.Same(chip, window.FocusManager!.GetFocusedElement());
        window.KeyPress(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        window.KeyRelease(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        ViewFixture.Pump();
        var menu = (ContextMenu)typeof(DocumentTabs).GetProperty("ChipMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window.Bar.Tabs)!;
        Assert.True(menu.IsOpen);
        menu.Items.OfType<MenuItem>().Single(i => i.Name == "PART_ChipMoveRight").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ViewFixture.Pump();

        Assert.Equal(["b.pdf", "a.pdf"], WorkspaceTitles(window));
        Assert.Equal(["b.pdf", "a.pdf"], ChipTitles(window));
        Assert.Same(tabs[1], window.Workspace.Active);
    }

    [AvaloniaFact]
    public async Task CtrlWOnAFocusedChipClosesThatDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        PdfRibbonLayoutTests.Layout(window);
        var command = (RawInputModifiers)(int)Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers;

        // The focused chip is the user's target: Ctrl+W closes a, not the active b.
        Assert.True(ChipOf(window, tabs[0]).Focus(NavigationMethod.Tab));
        ViewFixture.Pump();
        Assert.Same(ChipOf(window, tabs[0]), window.FocusManager!.GetFocusedElement());
        PressKey(window, PhysicalKey.W, command);
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        Assert.Same(tabs[1], Assert.Single(window.Workspace.Tabs));

        // Elsewhere Ctrl+W closes the active document.
        window.ActiveView!.Focus();
        ViewFixture.Pump();
        PressKey(window, PhysicalKey.W, command);
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
    }

    [AvaloniaFact]
    public async Task CmdWOfTheMacMenuOnAFocusedChipClosesThatDocument()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        var tabs = await OpenCopiesAsync(fixture, "a.pdf", "b.pdf");
        PdfRibbonLayoutTests.Layout(window);

        // On a Mac, Cmd+W is the key equivalent of the menu's Close tab item and reaches the menu before any control: the item closes the focused chip's
        // document as Ctrl+W does on Windows and Linux, not the active one. The model is the window's menu bar (MenuPart.Window) over the real window.
        var menu = new MacMenuBinder(() => window, () => Task.CompletedTask, MenuPart.Window);
        menu.Refresh();
        var file = menu.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == PdfStrings.Get("MenuFile")).Menu!;
        var close = file.Items.OfType<NativeMenuItem>().Single(i => i.Header == PdfStrings.Get("CmdCloseTab"));
        Assert.Equal(KeyGesture.Parse("Meta+W"), close.Gesture);

        Assert.True(ChipOf(window, tabs[0]).Focus(NavigationMethod.Tab));
        ViewFixture.Pump();
        Assert.True(close.Command!.CanExecute(null));
        close.Command.Execute(null);
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 1);
        Assert.Same(tabs[1], Assert.Single(window.Workspace.Tabs));

        // Elsewhere the item closes the active document.
        window.ActiveView!.Focus();
        ViewFixture.Pump();
        close.Command.Execute(null);
        await ViewFixture.WaitAsync(() => window.Workspace.Tabs.Count == 0);
    }

    [AvaloniaFact]
    public async Task TabsOnlyIsSavedAndRestored()
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        _ = await OpenCopiesAsync(fixture, "a.pdf");
        PdfRibbonLayoutTests.Layout(window);
        Assert.False(window.Ribbon.IsTabsOnly);

        Click(window.Ribbon.TabRow.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_TabsOnly"));
        Assert.True(window.Ribbon.IsTabsOnly);
        Assert.True(window.Settings.Shell.TabsOnly);

        // The press writes the shell file at once (not only when the window closes).
        var shellFile = Path.Combine(fixture.Folder, "settings.json");
        Assert.True(new SettingsStore(shellFile).Load().TabsOnly);

        // A second window of that file starts with tabs only.
        using var second = WindowFixture.Create(prepare: folder => File.Copy(shellFile, Path.Combine(folder, "settings.json")), readShellSettings: true);
        Assert.True(second.Window.Ribbon.IsTabsOnly);
    }
}
