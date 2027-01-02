using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Model;
using Raffica.SheetsApp.Tests.Grid;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>Sheets that are added, moved and deleted on their tabs: the button behind them, their menu, and a drag.</summary>
public sealed class SheetTabChangesTests
{
    private const string Locked = "<workbookProtection lockStructure=\"1\"/>";

    private static double LeftOf(ManagedTabs tabs, Control control) => control.TranslatePoint(default, tabs.Window)!.Value.X;

    private static double RightOf(ManagedTabs tabs, Control control) => LeftOf(tabs, control) + control.Bounds.Width;

    // ---- the button behind the tabs ----

    [AvaloniaTheory]
    [InlineData("One Two", "One", "One [Sheet1] Two")]
    [InlineData("One Two", "Two", "One Two [Sheet1]")]
    [InlineData("One (Secret) Two", "One", "One [Sheet1] Secret Two")]
    public async Task ThePlusAddsASheetBehindTheOneOnScreen(string names, string shown, string expected)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, names, shown);
        tabs.Click(tabs.Strip.Add);
        await tabs.SettleAsync();
        Assert.Equal((expected, true), (tabs.Names, tabs.Sheet.Cells.IsFocused));
        tabs.Sheet.Press(PhysicalKey.Z, tabs.Sheet.Command);
        await tabs.SettleAsync();
        Assert.False(tabs.Sheet.Tab.IsDirty);
    }

    [AvaloniaFact]
    public async Task ThePlusEndsTheOpenEntryFirst()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        tabs.Sheet.GoTo("B2");
        tabs.Sheet.Type("42");
        tabs.Click(tabs.Strip.Add);
        await tabs.SettleAsync();
        Assert.Equal("One [Sheet1] Two", tabs.Names);
        tabs.Sheet.Tab.ShowSheet(tabs.IdOf("One"));
        Assert.Equal("42", tabs.Sheet.Value("B2"));
    }

    // Directly behind the last tab, and where the tabs end when they do not fit.
    [AvaloniaFact]
    public async Task ThePlusStandsBehindTheTabsAndStaysInReach()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        var (strip, add) = (tabs.Strip, tabs.Strip.Add);
        Assert.InRange(LeftOf(tabs, add) - RightOf(tabs, tabs.TabOf("Three")), 0, 6);
        for (var i = 0; i < 25; i++)
        {
            tabs.Click(add);
            await tabs.SettleAsync();
            Layout(tabs.Window);
        }

        Assert.True(strip.Back.IsEffectivelyVisible);
        Assert.InRange(LeftOf(tabs, add) - RightOf(tabs, strip.List), -0.5, 6);
        Assert.InRange(RightOf(tabs, add), 0, tabs.Window.Width);
        Assert.Equal(28, tabs.Sheet.Tab.Outline.Sheets.Count);
    }

    [AvaloniaTheory]
    [InlineData("en", "New sheet behind this one")]
    [InlineData("de", "Neues Blatt hinter diesem")]
    public async Task ThePlusHasANameAndSaysWhyItIsOff(string language, string name)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        var add = tabs.Strip.Add;
        Assert.Equal((name, name, true), (ControlAutomationPeer.CreatePeerForElement(add).GetName(), ToolTip.GetTip(add), add.IsEffectivelyEnabled));

        using var other = new WindowFixture();
        var locked = await ManagedTabs.OpenAsync(other, ManagedTabs.Content("One Two", Locked));
        add = locked.Strip.Add;
        Assert.Equal((SheetsStrings.RefusedStructureProtected, false), (AutomationProperties.GetHelpText(add), add.IsEffectivelyEnabled));
        Assert.Equal(SheetsStrings.RefusedStructureProtected, ToolTip.GetTip(add));
    }

    [AvaloniaFact]
    public async Task AWorkbookWithoutATabHasThePlus()
    {
        using var fixture = new WindowFixture();
        var window = await fixture.ShowWithAsync(fixture.NewFile("a.xlsx", ManagedTabs.Content("(One) (Two)")));
        var tab = window.Workspace.Active!;
        await WaitAsync(() => !tab.IsReading && tab.Session.IsIdle);
        Layout(window);
        Click(((SheetTabStrip)tab.View.SheetTabs!).Add);
        await WaitAsync(() => tab.ActiveSheet != SheetId.None && tab.View.Cells.Scene is not null);
        Assert.Equal(["One", "Two", "Sheet1"], tab.Outline.Sheets.Select(each => each.Name));
    }

    // ---- the menu ----

    [AvaloniaTheory]
    [InlineData("pointer", "en")]
    [InlineData("pointer", "de")]
    [InlineData("shift+f10", "en")]
    [InlineData("menu key", "en")]
    public async Task TheMenuHasTheFiveCommands(string way, string language)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three", "Two");
        Assert.Null(tabs.Strip.Menu);
        OpenMenu(tabs, way, "Two");
        string[] expected = language == "de"
            ? ["Neues Blatt", "Blatt umbenennen", "Blatt löschen", "Blatt nach links verschieben", "Blatt nach rechts verschieben"]
            : ["New sheet", "Rename sheet", "Delete sheet", "Move sheet left", "Move sheet right"];
        Assert.Equal(expected, Items(tabs).Select(each => (string)each.Header!));
        Assert.All(Items(tabs), each => Assert.True(each.IsEffectivelyEnabled));

        // The keyboard is in the menu, and Esc gives it back.
        tabs.Sheet.Press(PhysicalKey.ArrowDown);
        Assert.IsType<MenuItem>(tabs.Focused, exactMatch: false);
        tabs.Sheet.Press(PhysicalKey.Escape);
        Layout(tabs.Window);
        Assert.False(tabs.Strip.Menu!.IsOpen);
        Assert.Equal((way == "pointer", way != "pointer"), (tabs.Sheet.Cells.IsFocused, tabs.TabOf("Two").IsFocused));
        Assert.Equal("One [Two] Three", tabs.Names);
    }

    // It is about the sheet of the tab, which the keyboard reaches without showing it.
    [AvaloniaTheory]
    [InlineData(0, "[One] Two Sheet1 Three")]
    [InlineData(2, "[One] Two")]
    [InlineData(3, "[One] Three Two")]
    public async Task TheMenuChangesTheSheetOfItsTab(int line, string expected)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three", "One");
        var three = tabs.IdOf("Three");
        OpenMenu(tabs, "shift+f10", "Three");
        Assert.Equal(SheetsStrings.ReasonLastSheet, AutomationProperties.GetHelpText(Items(tabs)[4]));
        Assert.False(Items(tabs)[4].IsEffectivelyEnabled);
        Choose(tabs, line);
        await tabs.SettleAsync();

        // A sheet that is new or was moved is shown.
        expected = line == 2 ? expected : expected.Replace("[One]", "One", StringComparison.Ordinal).Replace(line == 0 ? "Sheet1" : "Three", line == 0 ? "[Sheet1]" : "[Three]", StringComparison.Ordinal);
        Assert.Equal((expected, true), (tabs.Names, tabs.Sheet.Cells.IsFocused));
        Assert.Equal(line != 2, tabs.Sheet.Tab.Outline.TrySheet(three, out _));
    }

    [AvaloniaFact]
    public async Task TheMenuOpensTheBoxForTheName()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        OpenMenu(tabs, "pointer", "Two");
        Choose(tabs, 1);
        Assert.Equal(("Two", "Two", true), (tabs.Box?.Text, tabs.Box?.SelectedText, tabs.Box?.IsFocused));
        Assert.Equal("One [Two] Three", tabs.Names);
    }

    [AvaloniaFact]
    public async Task TheMenuSaysWhyNothingCanBeChanged()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, ManagedTabs.Content("One Two", Locked));
        OpenMenu(tabs, "menu key", "Two");
        Assert.All(Items(tabs), each => Assert.Equal((false, SheetsStrings.RefusedStructureProtected), (each.IsEffectivelyEnabled, AutomationProperties.GetHelpText(each))));
        tabs.Sheet.Press(PhysicalKey.Escape);
        Assert.False(tabs.Strip.Menu!.IsOpen);

        // F2 and a drag have no button that could be off.
        tabs.Rename("Two");
        Assert.Equal((null, SheetsStrings.RefusedStructureProtected), (tabs.Box, tabs.Window.Status.Message));
        tabs.Window.Status.Message = null;
        Drag(tabs, "Two", "One", -10);
        Assert.Equal(SheetsStrings.RefusedStructureProtected, tabs.Window.Status.Message);
    }

    // The tabs are made again under it, and the one it stands at can be gone.
    [AvaloniaFact]
    public async Task TheMenuClosesWhenTheTabsChange()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        OpenMenu(tabs, "shift+f10", "Two");
        Assert.True(tabs.Strip.Menu!.IsOpen);
        _ = tabs.Sheet.Tab.Entries.ChangeSheetsAsync(Raffica.Sheets.Editing.SheetCommands.Delete(tabs.Sheet.Tab, tabs.IdOf("Two")));
        await tabs.SettleAsync();
        Assert.Equal(("[One] Three", false), (tabs.Names, tabs.Strip.Menu.IsOpen));

        OpenMenu(tabs, "shift+f10", "Three");
        tabs.Window.ShowStart();
        Layout(tabs.Window);
        Assert.False(tabs.Strip.Menu.IsOpen);
    }

    // ---- a drag ----

    [AvaloniaTheory]
    [InlineData("One Two Three Four", "One", "Three", 10, "Two Three [One] Four")]
    [InlineData("One Two Three Four", "One", "Four", 200, "Two Three Four [One]")]
    [InlineData("One Two Three Four", "Four", "One", -10, "[Four] One Two Three")]
    [InlineData("One Two Three Four", "Three", "Two", -10, "One [Three] Two Four")]
    [InlineData("(A) One (B) Two (C) Three (D)", "One", "Two", 10, "A B Two C [One] Three D")]
    [InlineData("(A) One (B) Two (C) Three (D)", "One", "Three", 10, "A B Two C Three [One] D")]
    [InlineData("(A) One (B) Two (C) Three (D)", "Three", "One", -10, "A [Three] One B Two C D")]
    [InlineData("(A) One (B) Two (C) Three (D)", "Three", "Two", -10, "A One B [Three] Two C D")]
    public async Task ADragPutsTheSheetWhereTheLineIs(string names, string dragged, string over, double by, string expected)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, names);
        Drag(tabs, dragged, over, by);
        await tabs.SettleAsync();
        Assert.Equal((expected, true), (tabs.Names, tabs.Sheet.Cells.IsFocused));
        tabs.Sheet.Press(PhysicalKey.Z, tabs.Sheet.Command);
        await tabs.SettleAsync();
        Assert.Equal(names.Replace("(", "", StringComparison.Ordinal).Replace(")", "", StringComparison.Ordinal), tabs.Names.Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal));
        Assert.False(tabs.Sheet.Tab.IsDirty);
    }

    // In front of itself, or behind: both are its own place.
    [AvaloniaTheory]
    [InlineData("Two", -10)]
    [InlineData("Two", 10)]
    [InlineData("One", 10)]
    [InlineData("Three", -10)]
    public async Task ADragBackToItsPlaceChangesNothing(string over, double by)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One (Secret) Two Three");
        Drag(tabs, "Two", over, by);
        await tabs.SettleAsync();
        Assert.Equal(("One Secret [Two] Three", false, null), (tabs.Names, tabs.Sheet.Tab.IsDirty, tabs.Window.Status.Message));
    }

    [AvaloniaFact]
    public async Task ThePointerHasToMoveFourPixelsForADrag()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        Assert.False(tabs.Strip.HasDrag);
        var at = tabs.At(tabs.TabOf("Two"));
        tabs.Window.MouseDown(at, MouseButton.Left);
        Move(tabs, at + new Vector(3, 0));
        Assert.Equal((false, null), (tabs.Strip.IsDragging, tabs.Strip.DropLine));
        Move(tabs, at + new Vector(5, 0));
        Assert.Equal((true, true), (tabs.Strip.IsDragging, tabs.Strip.DropLine?.IsEffectivelyVisible));

        // At the gap that is nearest.
        Assert.Equal(RightOf(tabs, tabs.TabOf("Two")), LeftOf(tabs, tabs.Strip.DropLine!), 2.0);
        Move(tabs, tabs.At(tabs.TabOf("One"), -10));
        Assert.Equal(LeftOf(tabs, tabs.TabOf("One")), LeftOf(tabs, tabs.Strip.DropLine!), 2.0);
        Assert.Equal("One [Two] Three", tabs.Names);
        tabs.Window.MouseUp(tabs.At(tabs.TabOf("One"), -10), MouseButton.Left);
        await tabs.SettleAsync();
        Assert.Equal(("[Two] One Three", false, false), (tabs.Names, tabs.Strip.IsDragging, tabs.Strip.DropLine!.IsVisible));

        // A press that moves less is a click.
        at = tabs.At(tabs.TabOf("Three"));
        tabs.Window.MouseMove(new Point(1, 1));
        tabs.Window.MouseDown(at, MouseButton.Left);
        Move(tabs, at + new Vector(2, 1));
        tabs.Window.MouseUp(at + new Vector(2, 1), MouseButton.Left);
        await tabs.SettleAsync();
        Assert.Equal(("Two One [Three]", true), (tabs.Names, tabs.Sheet.Cells.IsFocused));
    }

    // The second one is dropped while the tabs still stand as they did: it goes to the tab where the line was, wherever that is by then.
    [AvaloniaTheory]
    [InlineData("One", "Four", "Two", "Three", "Three Two Four One")]
    [InlineData("Four", "One", "Three", "Two", "Four One Three Two")]
    public async Task ADropGoesBesideItsTabAlsoBehindAnotherDrop(string first, string over, string second, string overNext, string expected)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three Four");
        using var gate = new ManualResetEventSlim();
        var held = tabs.Sheet.HoldWorker(gate);
        var by = first == "One" ? 10 : -10;
        Drag(tabs, first, over, by);
        Drag(tabs, second, overNext, by);
        gate.Set();
        await WaitAsync(() => held.IsCompleted);
        await tabs.SettleAsync();
        Assert.Equal(expected, string.Join(' ', tabs.Sheet.Tab.Outline.Sheets.Select(each => each.Name)));
    }

    [AvaloniaTheory]
    [InlineData("escape")]
    [InlineData("deactivated")]
    [InlineData("tabs")]
    [InlineData("start")]
    [InlineData("document")]
    public async Task ADragIsGivenUp(string way)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        var at = tabs.At(tabs.TabOf("One"));
        var to = tabs.At(tabs.TabOf("Three"), 10);
        tabs.Window.MouseDown(at, MouseButton.Left);
        Move(tabs, to);
        Assert.True(tabs.Strip.IsDragging);
        var expected = "[One] Two Three";
        switch (way)
        {
            case "escape":
                tabs.Sheet.Press(PhysicalKey.Escape);
                break;
            case "deactivated":
                GridWindow.Deactivate(tabs.Window);
                break;
            case "tabs":
                _ = tabs.Sheet.Tab.Entries.ChangeSheetsAsync(Raffica.Sheets.Editing.SheetCommands.Delete(tabs.Sheet.Tab, tabs.IdOf("Two")));
                await tabs.SettleAsync();
                expected = "[One] Three";
                break;
            case "start":
                tabs.Window.ShowStart();
                Layout(tabs.Window);
                break;
            default:
                await tabs.Window.Flow.OpenAsync(fixture.NewFile("b.xlsx"));
                Layout(tabs.Window);
                break;
        }

        Assert.Equal((false, false), (tabs.Strip.IsDragging, tabs.Strip.DropLine!.IsVisible));
        tabs.Window.MouseUp(to, MouseButton.Left);
        await tabs.SettleAsync();
        Assert.Equal(expected, tabs.Names);
    }

    // The release can be lost, to another program for one: the pointer that comes back without the button drags nothing.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADragEndsWhenTheButtonIsNoLongerDown(bool hasBegun)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        var to = tabs.At(tabs.TabOf("Three"), 10);
        tabs.Window.MouseDown(tabs.At(tabs.TabOf("One")), MouseButton.Left);
        if (hasBegun)
        {
            Move(tabs, to);
            Assert.True(tabs.Strip.IsDragging);
        }

        tabs.Window.MouseMove(to);
        Layout(tabs.Window);
        Assert.Equal((false, false), (tabs.Strip.IsDragging, tabs.Strip.DropLine?.IsVisible == true));
        tabs.Window.MouseUp(to, MouseButton.Left);
        await tabs.SettleAsync();
        Assert.Equal(("[One] Two Three", false), (tabs.Names, tabs.Sheet.Tab.IsDirty));
    }

    // ---- the strip as a whole ----

    // The sheet that was moved is the current one, or becomes it. Its tab can go far outside of what was in view.
    [AvaloniaTheory]
    [InlineData("Sheet60", "Sheet60", "Sheet1", false)]
    [InlineData("Sheet1", "Sheet1", "Sheet60", true)]
    [InlineData("Sheet30", "Sheet30", "Sheet50", true)]
    [InlineData("Sheet1", "Sheet60", "Sheet30", false)]
    public async Task TheCurrentTabStaysInViewWhenItsSheetIsMoved(string shown, string moved, string beside, bool isBehind)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, string.Join(' ', Enumerable.Range(1, 60).Select(i => $"Sheet{i}")), shown);
        Layout(tabs.Window);
        tabs.AssertInView(shown);
        _ = tabs.Sheet.Tab.Entries.ChangeSheetsAsync(Raffica.Sheets.Editing.SheetCommands.Move(tabs.Sheet.Tab, tabs.IdOf(moved), tabs.IdOf(beside), isBehind));
        await tabs.SettleAsync();
        Layout(tabs.Window);
        Assert.Contains($"[{moved}]", tabs.Names, StringComparison.Ordinal);
        tabs.AssertInView(moved);

        // The way back moves it again.
        tabs.Sheet.Press(PhysicalKey.Z, tabs.Sheet.Command);
        await tabs.SettleAsync();
        Layout(tabs.Window);
        tabs.AssertInView(moved);
    }

    [AvaloniaFact]
    public async Task TheStripStaysOneTabStop()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, string.Join(' ', Enumerable.Range(1, 40).Select(i => $"Sheet{i}")));
        Assert.True(tabs.Strip.Back.IsEffectivelyVisible);
        tabs.TabOf("Sheet1").Focus(NavigationMethod.Tab);
        tabs.Sheet.Press(PhysicalKey.Tab);
        Assert.False(tabs.Strip.IsKeyboardFocusWithin);
        tabs.Sheet.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.IsType<SheetTab>(tabs.Focused);
        tabs.Sheet.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.False(tabs.Strip.IsKeyboardFocusWithin);
    }

    [AvaloniaTheory]
    [InlineData("en", "Name of the sheet")]
    [InlineData("de", "Name des Blatts")]
    public async Task EveryControlOfTheStripHasAName(string language, string box)
    {
        TestCulture.Use(language);
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        tabs.Rename("Two");
        Assert.Equal(box, ControlAutomationPeer.CreatePeerForElement(tabs.Box!).GetName());
        List<string> names = [.. tabs.Strip.GetVisualDescendants().OfType<Control>().Where(each => each is Button or TextBox or SheetTab)
            .Select(each => ControlAutomationPeer.CreatePeerForElement(each).GetName() ?? string.Empty)];
        Assert.Equal(7, names.Count);
        Assert.DoesNotContain(string.Empty, names);
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    // ---- helpers ----

    private static List<MenuItem> Items(ManagedTabs tabs) => [.. tabs.Strip.Menu!.Items.OfType<MenuItem>()];

    private static void OpenMenu(ManagedTabs tabs, string way, string name)
    {
        if (way == "pointer")
        {
            tabs.Click(tabs.TabOf(name), MouseButton.Right);
        }
        else
        {
            tabs.TabOf(name).Focus(NavigationMethod.Tab);
            tabs.Sheet.Press(way == "menu key" ? PhysicalKey.ContextMenu : PhysicalKey.F10, way == "menu key" ? RawInputModifiers.None : RawInputModifiers.Shift);
        }

        Layout(tabs.Window);
        Assert.True(tabs.Strip.Menu is { IsOpen: true });
    }

    private static void Choose(ManagedTabs tabs, int line)
    {
        Items(tabs)[line].Focus(NavigationMethod.Directional);
        tabs.Sheet.Press(PhysicalKey.Enter);
        Layout(tabs.Window);
        Assert.False(tabs.Strip.Menu!.IsOpen);
    }

    private static void Move(ManagedTabs tabs, Point to)
    {
        tabs.Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Layout(tabs.Window);
    }

    private static void Drag(ManagedTabs tabs, string name, string over, double by)
    {
        tabs.Window.MouseMove(new Point(1, 1));
        var (from, to) = (tabs.At(tabs.TabOf(name)), tabs.At(tabs.TabOf(over), by));
        tabs.Window.MouseDown(from, MouseButton.Left);
        Move(tabs, from + new Vector(by < 0 ? -5 : 5, 0));
        Move(tabs, to);
        tabs.Window.MouseUp(to, MouseButton.Left);
        Layout(tabs.Window);
    }
}
