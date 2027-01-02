using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Sheets;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Editing;
using Raffica.Sheets.Xlsx;
using Raffica.SheetsApp.Tests.Grid;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Bars;

/// <summary>The box for the name of a sheet on its tab: how it opens, what takes the name, and that nothing that happens meanwhile leaves it behind or renames another sheet.</summary>
public sealed class SheetTabRenameTests
{
    private const string ReadsMissing = "<c r=\"C1\"><f>Missing!A1</f><v>0</v></c>";

    private static CommandDefinition CommandOf(SheetsWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Commands).Single(c => c.Id == id);

    private static async Task UndoAsync(ManagedTabs tabs)
    {
        tabs.Sheet.Press(PhysicalKey.Z, tabs.Sheet.Command);
        await tabs.SettleAsync();
    }

    [AvaloniaTheory]
    [InlineData("f2", "Two")]
    [InlineData("f2", "One")]
    [InlineData("double-click", "Two")]
    [InlineData("double-click", "One")]
    [InlineData("command", "One")]
    public async Task TheBoxOpensWithTheNameSelected(string way, string name)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        Assert.Null(tabs.Box);
        switch (way)
        {
            case "f2":
                tabs.Rename(name);
                break;
            case "double-click":
                tabs.DoubleClick(tabs.TabOf(name));
                break;
            default:
                tabs.Window.RunCommand(SheetsCommandIds.RenameSheet);
                Layout(tabs.Window);
                break;
        }

        Assert.Equal((name, name, true), (tabs.Box?.Text, tabs.Box?.SelectedText, tabs.Box?.IsFocused));

        // It covers its tab.
        var tab = tabs.TabOf(name);
        var (box, place) = (tabs.Box!.TranslatePoint(default, tabs.Window)!.Value, tab.TranslatePoint(default, tabs.Window)!.Value);
        Assert.Equal(place.X, box.X, 1.0);
        Assert.True(tabs.Box!.Bounds.Width >= tab.Bounds.Width - 1);
        Assert.Equal(way == "double-click" ? name : "One", tabs.Sheet.Tab.Outline.Sheet(tabs.Sheet.Tab.ActiveSheet).Name);
    }

    // A finger chooses the tab only when it leaves, which takes the keyboard.
    [AvaloniaFact]
    public async Task ADoubleTapOpensTheBoxForGood()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        var at = tabs.At(tabs.TabOf("Two"));
        for (var i = 0; i < 2; i++)
        {
            tabs.Window.TouchEnd(tabs.Window.TouchBegin(at), at);
        }

        await tabs.SettleAsync();
        Layout(tabs.Window);
        Assert.Equal(("Two", "Two", true), (tabs.Box?.Text, tabs.Box?.SelectedText, tabs.Box?.IsFocused));
        Assert.Equal("One [Two]", tabs.Names);
    }

    // The system took the finger away, for a scroll for one: the next one that is lifted there is no double tap.
    [AvaloniaFact]
    public async Task ADoubleTapThatWasTakenAwayOpensNoBox()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        var at = tabs.At(tabs.TabOf("Two"));
        IPointer? finger = null;
        tabs.Strip.List.AddHandler(InputElement.PointerPressedEvent, (_, e) => finger = e.Pointer, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        tabs.Window.TouchEnd(tabs.Window.TouchBegin(at), at);
        var second = tabs.Window.TouchBegin(at);
        finger!.Capture(null);
        tabs.Window.TouchEnd(second, at);
        await tabs.SettleAsync();
        Layout(tabs.Window);
        Assert.Null(tabs.Box);
    }

    [AvaloniaFact]
    public async Task OneClickOpensNoBox()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        tabs.Click(tabs.TabOf("Two"));
        tabs.Click(tabs.TabOf("Two"));
        Assert.Equal((null, "One [Two]"), (tabs.Box, tabs.Names));
    }

    // The keyboard is in the cells at once, so nothing that is typed behind Enter is lost.
    [AvaloniaFact]
    public async Task EnterTakesTheNameOnce()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One (Secret) Two");
        tabs.Rename("Two", "Costs 2027");
        Assert.Equal(("One", "Two"), (tabs.TabOf("One").Model!.Name, tabs.TabOf("Two").Model!.Name));
        tabs.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal((null, true), (tabs.Box, tabs.Sheet.Cells.IsFocused));
        tabs.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        tabs.Window.KeyTextInput("7");
        tabs.Sheet.Press(PhysicalKey.Enter);
        await tabs.SettleAsync();
        Assert.Equal(("[One] Secret Costs 2027", "7", null), (tabs.Names, tabs.Sheet.Value("A1"), tabs.Window.Status.Message));
        await UndoAsync(tabs);
        await UndoAsync(tabs);
        Assert.Equal(("One Secret [Two]", false), (tabs.Names, tabs.Sheet.Tab.IsDirty));
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Escape, "New")]
    [InlineData(PhysicalKey.Enter, null)]
    [InlineData(PhysicalKey.Enter, "One")]
    public async Task EscAndTheSameNameChangeNothing(PhysicalKey key, string? typed)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        tabs.Rename("One", typed);
        tabs.Sheet.Press(key);
        await tabs.SettleAsync();
        Assert.Equal(("[One] Two", null, true), (tabs.Names, tabs.Box, tabs.Sheet.Cells.IsFocused));
        Assert.Equal((false, null), (tabs.Sheet.Tab.IsDirty, tabs.Window.Status.Message));
    }

    [AvaloniaTheory]
    [InlineData("", "A sheet needs a name.")]
    [InlineData("TWO", "Another sheet already has this name. It may be hidden.")]
    [InlineData("secret", "Another sheet already has this name. It may be hidden.")]
    [InlineData("a/b", "This name has a character that the name of a sheet cannot have, such as : \\ / ? * [ or ].")]
    [InlineData("'a", "The name of a sheet cannot begin or end with an apostrophe.")]
    [InlineData("12345678901234567890123456789012", "The name of a sheet can have 31 characters at most.")]
    public async Task ARefusedNameKeepsTheBoxAndSaysWhy(string name, string reason)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One (Secret) Two");
        tabs.Rename("One", name);
        var box = tabs.Box;
        tabs.Sheet.Press(PhysicalKey.Enter);
        Assert.Same(box, tabs.Box);
        Assert.Equal((name, true, reason), (box!.Text ?? string.Empty, box.IsFocused, tabs.Window.Status.Message));
        await tabs.SettleAsync();
        Assert.Same(box, tabs.Box);

        // It is corrected where it stands, and the reason is gone with that.
        box.SelectAll();
        tabs.Window.KeyTextInput("Good");
        tabs.Sheet.Press(PhysicalKey.Enter);
        await tabs.SettleAsync();
        Assert.Equal(("[Good] Secret Two", null, null), (tabs.Names, tabs.Box, tabs.Window.Status.Message));

        // Esc takes the reason back too.
        tabs.Rename("Good", "a/b");
        tabs.Sheet.Press(PhysicalKey.Enter);
        Assert.NotNull(tabs.Window.Status.Message);
        tabs.Sheet.Press(PhysicalKey.Escape);
        Assert.Equal((null, null, true), (tabs.Box, tabs.Window.Status.Message, tabs.Sheet.Cells.IsFocused));
    }

    // Only the worker knows what the formulas name, so this refusal comes behind Enter. It takes the keyboard from nobody who has gone on.
    [AvaloniaTheory]
    [InlineData("stays")]
    [InlineData("moves")]
    [InlineData("searches")]
    public async Task ARefusalOfTheWorkerBringsTheBoxBack(string user)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, ManagedTabs.Content("One Two", formula: ReadsMissing));
        using var gate = new ManualResetEventSlim();
        tabs.Rename("Two", "Missing");
        _ = tabs.Sheet.HoldWorker(gate);
        tabs.Sheet.Press(PhysicalKey.Enter);
        Assert.Null(tabs.Box);
        if (user == "moves")
        {
            tabs.Sheet.Press(PhysicalKey.ArrowDown);
        }
        else if (user == "searches")
        {
            tabs.Window.Bar.Search.FocusAndSelect();
            Pump();
        }

        gate.Set();
        await tabs.SettleAsync();
        Assert.Equal(("[One] Two", SheetsStrings.SheetNameInFormula), (tabs.Names, tabs.Window.Status.Message));
        Assert.Equal(user == "stays" ? ("Missing", "Missing", true) : (null, null, null), (tabs.Box?.Text, tabs.Box?.SelectedText, tabs.Box?.IsFocused));
        Assert.Equal(user == "moves", tabs.Sheet.Cells.IsFocused);
    }

    // Whatever takes the keyboard from the box takes the name too, as it ends an entry, and it is that of the sheet whose tab it stood on.
    [AvaloniaTheory]
    [InlineData("cells")]
    [InlineData("tab")]
    [InlineData("next sheet")]
    [InlineData("shown sheet")]
    [InlineData("plus")]
    [InlineData("shift+f11")]
    [InlineData("other file")]
    [InlineData("ctrl+tab")]
    [InlineData("new file")]
    [InlineData("start")]
    [InlineData("card")]
    [InlineData("search")]
    [InlineData("name box")]
    [InlineData("tab key")]
    [InlineData("f6")]
    [InlineData("delete")]
    [InlineData("rename")]
    [InlineData("undo")]
    public async Task LeavingTheBoxTakesTheNameForItsSheet(string way)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        var (window, tab) = (tabs.Window, tabs.Sheet.Tab);
        if (way is "other file" or "ctrl+tab")
        {
            await window.Flow.OpenAsync(fixture.NewFile("b.xlsx"));
            window.Workspace.Select(tab);
            Layout(window);
        }

        tabs.Rename("Two", "New");
        var expected = "[One] New Three";
        switch (way)
        {
            case "cells":
                tabs.Sheet.Click("B5");
                break;
            case "tab":
                tabs.Click(tabs.TabOf("Three"));
                expected = "One New [Three]";
                break;
            case "next sheet":
                tabs.Sheet.Press(PhysicalKey.PageDown, RawInputModifiers.Control);
                expected = "One [New] Three";
                break;
            case "shown sheet":
                tab.ShowSheet(tabs.IdOf("Three"));
                expected = "One New [Three]";
                break;
            case "plus":
                tabs.Click(tabs.Strip.Add);
                expected = "One [Sheet1] New Three";
                break;
            case "shift+f11":
                tabs.Sheet.Press(PhysicalKey.F11, RawInputModifiers.Shift);
                expected = "[Sheet1] One New Three";
                break;
            case "other file":
                window.Workspace.Select(window.Workspace.Tabs.Single(each => each != tab));
                break;
            case "ctrl+tab":
                tabs.Sheet.Press(PhysicalKey.Tab, RawInputModifiers.Control);
                break;
            case "new file":
                await window.NewWorkbookAsync();
                break;
            case "start":
                window.ShowStart();
                break;
            case "card":
                window.RunCommand(SheetsCommandIds.Settings);
                break;
            case "search":
                window.Bar.Search.FocusAndSelect();
                break;
            case "name box":
                window.RunCommand(SheetsCommandIds.GoTo);
                break;
            case "tab key":
                tabs.Sheet.Press(PhysicalKey.Tab);
                break;
            case "f6":
                tabs.Sheet.Press(PhysicalKey.F6);
                break;
            case "delete":
                window.RunCommand(SheetsCommandIds.DeleteSheet);
                expected = "[New] Three";
                break;
            case "rename":
                window.RunCommand(SheetsCommandIds.RenameSheet);
                break;
            default:
                // The name is an edit by then, and the one that is undone.
                window.RunCommand(SheetsCommandIds.Undo);
                expected = "One [Two] Three";
                break;
        }

        Layout(window);
        await tabs.SettleAsync();

        if (way == "rename")
        {
            Assert.Equal(("One", expected), (tabs.Box?.Text, tabs.Names));
            return;
        }

        Assert.Equal((null, expected), (tabs.Box, tabs.Names));
        Assert.Empty(tabs.Strip.GetVisualDescendants().OfType<TextBox>());
        Assert.NotNull(tabs.Focused);

        // Nothing of it comes back with the file or the window.
        window.Host.Close();
        window.HideStart();
        window.Workspace.Select(tab);
        await tabs.SettleAsync();
        Assert.Null(tabs.Box);
        if (way == "undo")
        {
            return;
        }

        tab.ShowSheet(tabs.IdOf("New"));
        await UndoUntilAsync(tabs, "Two");
    }

    private static async Task UndoUntilAsync(ManagedTabs tabs, string name)
    {
        tabs.Sheet.Cells.Focus();
        while (tabs.Sheet.Tab.Session.Status.CanUndo)
        {
            await UndoAsync(tabs);
        }

        Assert.Contains(name, tabs.Names, StringComparison.Ordinal);
    }

    // The user is somewhere else by then: he hears why the sheet still has its old name, and nothing opens again.
    [AvaloniaTheory]
    [InlineData("cells")]
    [InlineData("tab")]
    public async Task ARefusedNameIsDroppedWhenTheUserLeaves(string way)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        tabs.Rename("Two", "three");
        if (way == "tab")
        {
            tabs.Click(tabs.TabOf("Three"));
        }
        else
        {
            tabs.Sheet.Click("B5");
        }

        await tabs.SettleAsync();
        Assert.Equal((way == "tab" ? "One Two [Three]" : "[One] Two Three", null, SheetsStrings.SheetNameTaken, false), (tabs.Names, tabs.Box, tabs.Window.Status.Message, tabs.Sheet.Tab.IsDirty));
    }

    // To copy a name from elsewhere, for one. Windows takes the keyboard from the box, other systems only tell the window.
    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task TheBoxWaitsForWhoeverIsInAnotherProgram(bool losesKeyboard, bool isRefused)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        tabs.Rename("Two", isRefused ? "three" : "Ne");
        if (isRefused)
        {
            tabs.Sheet.Press(PhysicalKey.Enter);
        }

        var box = tabs.Box!;
        Leave();
        await tabs.SettleAsync();
        Assert.Equal((box, isRefused ? "three" : "Ne", "[One] Two Three"), (tabs.Box, box.Text, tabs.Names));
        Assert.False(tabs.Sheet.Cells.IsFocused);
        Assert.Equal(isRefused ? SheetsStrings.SheetNameTaken : null, tabs.Window.Status.Message);

        // What was refused is still selected, so the next name takes its place.
        GridWindow.ComeBack(tabs.Window);
        Assert.Same(box, tabs.Focused);
        tabs.Window.KeyTextInput(isRefused ? "New" : "w");
        Assert.Equal("New", box.Text);

        // Whoever comes back with a click somewhere else leaves the box as always.
        Leave();
        GridWindow.ComeBack(tabs.Window);
        tabs.Sheet.Click("B5");
        await tabs.SettleAsync();
        Assert.Equal((null, "[One] New Three"), (tabs.Box, tabs.Names));

        void Leave()
        {
            if (losesKeyboard)
            {
                GridWindow.GoToAnotherProgram(tabs.Window);
            }
            else
            {
                GridWindow.Deactivate(tabs.Window);
            }
        }
    }

    // Nobody has the keyboard then, so the box does not lose it when something else gets it.
    [AvaloniaTheory]
    [InlineData("search")]
    [InlineData("sheet goes")]
    [InlineData("menu")]
    public async Task TheBoxIsNotForgottenWhileTheWindowIsInTheBackground(string way)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        tabs.Rename("Two", "New");
        var box = tabs.Box!;
        if (way == "menu")
        {
            box.ContextFlyout!.ShowAt(box);
            Layout(tabs.Window);
        }

        GridWindow.GoToAnotherProgram(tabs.Window);
        switch (way)
        {
            case "search":
                tabs.Window.Bar.Search.FocusAndSelect();
                break;
            case "sheet goes":
                _ = tabs.Sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(tabs.Sheet.Tab, tabs.IdOf("Two")));
                break;
            default:
                box.ContextFlyout!.Hide();
                break;
        }

        await tabs.SettleAsync();
        Layout(tabs.Window);
        GridWindow.ComeBack(tabs.Window);
        if (way == "menu")
        {
            Assert.Equal((box, "[One] Two Three", box), (tabs.Box, tabs.Names, tabs.Focused));
            return;
        }

        Assert.Equal((null, way == "search" ? "[One] New Three" : "[One] Three"), (tabs.Box, tabs.Names));
        Assert.Equal(way == "sheet goes", tabs.Sheet.Cells.IsFocused);
    }

    // The word about it goes with the user, and names the file when another one is on screen. Start has no place for it, so it waits until Start is left.
    [AvaloniaTheory]
    [InlineData("file", false)]
    [InlineData("new file", false)]
    [InlineData("start", false)]
    [InlineData("start, then file", false)]
    [InlineData("file", true)]
    [InlineData("start", true)]
    public async Task ARefusedNameIsToldInTheFileThatIsOnScreenThen(string way, bool isRefusedByTheWorker)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        var (window, tab) = (tabs.Window, tabs.Sheet.Tab);
        await window.Flow.OpenAsync(fixture.NewFile("b.xlsx"));
        window.Workspace.Select(tab);
        Layout(window);
        using var gate = new ManualResetEventSlim(!isRefusedByTheWorker);
        var held = tabs.Sheet.HoldWorker(gate);
        tabs.Rename("Two", "three");
        if (isRefusedByTheWorker)
        {
            // Nobody knows the names before the edits that are under way are made.
            _ = tab.Entries.ChangeSheetsAsync(SheetCommands.Rename(tab, tabs.IdOf("One"), "Uno"));
        }

        if (way == "file")
        {
            SelectOther();
        }
        else if (way == "new file")
        {
            await window.NewWorkbookAsync();
        }
        else
        {
            window.ShowStart();
        }

        Layout(window);
        gate.Set();
        await WaitAsync(() => held.IsCompleted);
        await tabs.SettleAsync();
        if (way == "start, then file")
        {
            SelectOther();
        }

        window.HideStart();
        await WaitAsync(() => window.Workspace.Active!.View.Cells.Scene is not null);
        Layout(window);
        Assert.Equal((null, "Two"), (tabs.Box, tab.Outline.Sheets[1].Name));
        Assert.Equal(way == "start" ? SheetsStrings.SheetNameTaken : "a.xlsx: " + SheetsStrings.SheetNameTaken, window.Status.Message);

        void SelectOther() => window.Workspace.Select(window.Workspace.Tabs.Single(each => each != tab));
    }

    // As with a formula that cannot be read: the command waits until the name is one.
    [AvaloniaTheory]
    [InlineData(PhysicalKey.F11, RawInputModifiers.Shift)]
    [InlineData(PhysicalKey.PageDown, RawInputModifiers.Control)]
    [InlineData(PhysicalKey.S, RawInputModifiers.Control)]
    public async Task ARefusedNameHoldsTheKeysOfTheWindow(PhysicalKey key, RawInputModifiers modifiers)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        tabs.Rename("One", "two");
        tabs.Sheet.Press(key, modifiers);
        await tabs.SettleAsync();
        Assert.Equal(("[One] Two", "two", true, SheetsStrings.SheetNameTaken), (tabs.Names, tabs.Box?.Text, tabs.Box?.IsFocused, tabs.Window.Status.Message));
    }

    [AvaloniaFact]
    public async Task TheBoxKeepsTheKeysOfItsText()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        tabs.Sheet.Type("5");
        tabs.Sheet.Press(PhysicalKey.Enter);
        await tabs.SettleAsync();
        tabs.Rename("Two", "New");
        tabs.Sheet.Press(PhysicalKey.Home);
        tabs.Sheet.Press(PhysicalKey.ArrowRight);
        tabs.Sheet.Press(PhysicalKey.Delete);
        Assert.Equal(("Nw", "[One] Two"), (tabs.Box?.Text, tabs.Names));
        tabs.Sheet.Press(PhysicalKey.Z, tabs.Sheet.Command);
        await tabs.SettleAsync();
        Assert.Equal(("5", true), (tabs.Sheet.Value("A1"), tabs.Box!.IsFocused));
        Assert.NotEqual("Nw", tabs.Box.Text);
    }

    // The menu of the text takes the keyboard for a moment.
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheMenuOfTheTextIsPartOfTheBox(bool comesBack)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        tabs.Rename("Two", "New");
        var box = tabs.Box!;
        box.ContextFlyout!.ShowAt(box);
        Layout(tabs.Window);
        Assert.Same(box, tabs.Box);
        if (comesBack)
        {
            box.ContextFlyout.Hide();
            Layout(tabs.Window);
            Assert.Equal((box, true), (tabs.Box, box.IsFocused));
            tabs.Sheet.Press(PhysicalKey.Enter);
        }
        else
        {
            tabs.Sheet.Cells.Focus();
            box.ContextFlyout.Hide();
            tabs.Sheet.Cells.Focus();
            Layout(tabs.Window);
        }

        await tabs.SettleAsync();
        Assert.Equal((null, "[One] New"), (tabs.Box, tabs.Names));
    }

    // Undone or deleted by what was under way: there is nothing to rename any more.
    [AvaloniaFact]
    public async Task TheBoxGoesWithItsSheet()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        tabs.Rename("Two", "New");
        _ = tabs.Sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Delete(tabs.Sheet.Tab, tabs.IdOf("Two")));
        await tabs.SettleAsync();
        Assert.Equal(("[One] Three", null, true), (tabs.Names, tabs.Box, tabs.Sheet.Cells.IsFocused));
        await UndoAsync(tabs);
        Assert.Equal(("One [Two] Three", false), (tabs.Names, tabs.Sheet.Tab.IsDirty));
    }

    [AvaloniaFact]
    public async Task TheBoxStaysAtItsTabWhenTheOthersChange()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        tabs.Rename("Three", "New");
        var box = tabs.Box;
        _ = tabs.Sheet.Tab.Entries.ChangeSheetsAsync(SheetCommands.Rename(tabs.Sheet.Tab, tabs.IdOf("Two"), "A much longer name"));
        await tabs.SettleAsync();
        Layout(tabs.Window);
        Assert.Same(box, tabs.Box);
        Assert.Equal(tabs.TabOf("Three").TranslatePoint(default, tabs.Window)!.Value.X, box!.TranslatePoint(default, tabs.Window)!.Value.X, 1.0);
        tabs.Sheet.Press(PhysicalKey.Enter);
        await tabs.SettleAsync();
        Assert.Equal("[One] A much longer name New", tabs.Names);
    }

    // The strip is narrower than the name, or the tab far outside.
    [AvaloniaFact]
    public async Task TheBoxStaysInsideTheStrip()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, string.Join(' ', Enumerable.Range(1, 60).Select(i => $"Sheet{i}")), "Sheet60");
        tabs.Window.RunCommand(SheetsCommandIds.RenameSheet);
        Layout(tabs.Window);
        tabs.Window.KeyTextInput(new string('W', 31));
        Layout(tabs.Window);
        AssertInside();
        tabs.Strip.Width = 120;
        Layout(tabs.Window);
        Layout(tabs.Window);
        AssertInside();

        // The buttons go to other tabs, and the box would stand on one of those.
        tabs.Strip.Width = double.NaN;
        Layout(tabs.Window);
        Click(tabs.Strip.Back);
        await tabs.SettleAsync();
        Assert.Equal((null, new string('W', 31)), (tabs.Box, tabs.Sheet.Tab.Outline.Sheets[59].Name));

        void AssertInside()
        {
            var left = tabs.Box!.TranslatePoint(default, tabs.Strip.List)!.Value.X;
            Assert.InRange(left, -0.5, tabs.Strip.List.Bounds.Width);
            Assert.InRange(left + tabs.Box!.Bounds.Width, 0, tabs.Strip.List.Bounds.Width + 0.5);
        }
    }

    [AvaloniaTheory]
    [InlineData("Sheet60")]
    [InlineData("Sheet57")]
    public async Task ATabThatGetsALongerNameIsWhollyInView(string name)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, string.Join(' ', Enumerable.Range(1, 60).Select(i => $"Sheet{i}")), "Sheet60");
        tabs.Sheet.Tab.ShowSheet(tabs.IdOf(name));
        Layout(tabs.Window);
        tabs.AssertInView(name);
        tabs.Rename(name, "A name that is a good deal long");
        tabs.Sheet.Press(PhysicalKey.Enter);
        await tabs.SettleAsync();
        Layout(tabs.Window);
        tabs.AssertInView("A name that is a good deal long");
    }

    // While the last change takes long no other one is taken. The name is gone with the box then, which is said where the user is.
    [AvaloniaTheory]
    [InlineData("enter")]
    [InlineData("cells")]
    [InlineData("file")]
    public async Task ANameThatComesWhileAChangeTakesLongIsNotDroppedWithoutAWord(string way)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        var (window, tab) = (tabs.Window, tabs.Sheet.Tab);
        await window.Flow.OpenAsync(fixture.NewFile("b.xlsx"));
        window.Workspace.Select(tab);
        Layout(window);
        tabs.Rename("Two", "New");
        using var gate = new ManualResetEventSlim();
        var held = tabs.Sheet.HoldWorker(gate);
        _ = tab.Entries.ChangeSheetsAsync(SheetCommands.Rename(tab, tabs.IdOf("Three"), "Last"));
        await WaitAsync(() => window.Status.Hint == SheetsStrings.StatusWorking);
        Assert.Equal("New", tabs.Box?.Text);
        switch (way)
        {
            case "enter":
                tabs.Sheet.Press(PhysicalKey.Enter);
                break;
            case "cells":
                tabs.Sheet.Click("B5");
                break;
            default:
                window.Workspace.Select(window.Workspace.Tabs.Single(each => each != tab));
                break;
        }

        Layout(window);
        Assert.Equal((null, way == "file" ? "a.xlsx: " + SheetsStrings.ReasonStillWorking : SheetsStrings.ReasonStillWorking), (tabs.Box, window.Status.Message));
        gate.Set();
        await WaitAsync(() => held.IsCompleted);
        await tabs.SettleAsync();
        Assert.Equal("[One] Two Last", tabs.Names);
    }

    [AvaloniaFact]
    public async Task ARefusedNameHoldsThePlus()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        tabs.Rename("Two", "one");
        tabs.Click(tabs.Strip.Add);
        await tabs.SettleAsync();
        Assert.Equal(("[One] Two", "one", true, SheetsStrings.SheetNameTaken), (tabs.Names, tabs.Box?.Text, tabs.Box?.IsFocused, tabs.Window.Status.Message));
    }

    [AvaloniaFact]
    public async Task ASaveHasTheNameThatIsBeingTyped()
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        Assert.False(CommandOf(tabs.Window, SheetsCommandIds.Save).IsEnabled);
        tabs.Rename("Two", "New");
        Assert.True(CommandOf(tabs.Window, SheetsCommandIds.Save).IsEnabled);
        tabs.Sheet.Press(PhysicalKey.S, tabs.Sheet.Command);
        await WaitAsync(() => !tabs.Sheet.Tab.IsSaving && !tabs.Sheet.Tab.IsDirty && tabs.Names == "[One] New");
        Assert.Null(tabs.Box);
        using var file = XlsxFile.Open(tabs.Sheet.Tab.Path!);
        Assert.Equal(["One", "New"], file.Workbook.Sheets.Select(each => each.Name));
    }

    [AvaloniaTheory]
    [InlineData("window")]
    [InlineData("chip")]
    [InlineData("key")]
    public async Task ACloseAsksAboutTheNameThatIsBeingTyped(string way)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two");
        var path = tabs.Sheet.Tab.Path!;
        tabs.Rename("Two", "New");
        switch (way)
        {
            case "window":
                tabs.Window.Close();
                break;
            case "chip":
                Click(Named<Button>(tabs.Window.Bar.Tabs.GetVisualDescendants().OfType<DocumentTabItem>().Single(), "PART_Close"));
                break;
            default:
                tabs.Sheet.Press(PhysicalKey.W, tabs.Sheet.Command);
                break;
        }

        await WaitAsync(() => tabs.Window.Host.IsOpen);
        Assert.Null(tabs.Box);
        Click(Named<Button>(Card(tabs.Window), "PART_Save"));
        await WaitAsync(() => tabs.Sheet.Tab.IsClosed || !tabs.Window.IsVisible);
        using var file = XlsxFile.Open(path);
        Assert.Equal(["One", "New"], file.Workbook.Sheets.Select(each => each.Name));
    }

    // ---- the wait for what was entered before ----

    // The box opens behind the entry. Whoever went on in the meantime keeps the keyboard.
    [AvaloniaTheory]
    [InlineData("stays", true)]
    [InlineData("moves", false)]
    [InlineData("goes to another sheet", false)]
    [InlineData("searches", false)]
    [InlineData("types", false)]
    public async Task TheBoxDoesNotTakeTheKeyboardFromWhoeverWentOn(string user, bool isOpened)
    {
        using var fixture = new WindowFixture();
        var tabs = await ManagedTabs.OpenAsync(fixture, "One Two Three");
        using var gate = new ManualResetEventSlim();
        var held = tabs.Sheet.HoldWorker(gate);
        tabs.Sheet.Type("5");
        tabs.Window.RunCommand(SheetsCommandIds.RenameSheet);
        Layout(tabs.Window);
        Assert.Equal((null, null), (tabs.Box, tabs.Sheet.Entry));
        switch (user)
        {
            case "moves":
                tabs.Sheet.Press(PhysicalKey.ArrowDown);
                break;
            case "goes to another sheet":
                tabs.Sheet.Press(PhysicalKey.PageDown, RawInputModifiers.Control);
                break;
            case "searches":
                tabs.Window.Bar.Search.FocusAndSelect();
                Pump();
                break;
            case "types":
                tabs.Sheet.Type("6");
                break;
        }

        var focused = tabs.Focused;
        gate.Set();
        await WaitAsync(() => held.IsCompleted);
        await tabs.SettleAsync();
        Layout(tabs.Window);
        Assert.Equal(isOpened, tabs.Box is { IsFocused: true });
        if (isOpened)
        {
            Assert.Equal("One", tabs.Box!.Text);
        }
        else
        {
            Assert.Same(focused, tabs.Focused);
        }

        Assert.Equal(user == "types" ? "6" : null, tabs.Sheet.Entry?.Text);
    }
}
