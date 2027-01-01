using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using Raffica.Gallery;
using Raffica.Gallery.FrameDemo;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Raffica.Shell.Tests.Frame;
using Xunit;

namespace Raffica.Shell.Tests;

/// <summary>M4.3b Task 10: the picker item of the ribbon (font family, size, styles of Write).</summary>
public sealed class RibbonPickerTests
{
    private sealed class State
    {
        public string? Selected = "b";
        public bool Mixed;
        public bool Enabled = true;
        public int ListReads;
        public readonly List<string> Chosen = [];
        public readonly List<string> Invoked = [];
    }

    private static readonly PickerItem[] Items = [new("a", "Alpha"), new("b", "Beta"), new("c", "Gamma")];

    private static readonly PickerItem[] Sizes = [new("10", "10"), new("11", "11"), new("12", "12"), new("14", "14")];

    private static RibbonDefinition Build(State state, bool editable, CompactPlacement placement, PickerItem[]? items = null, int maxLength = 0)
    {
        var list = items ?? Items;
        var picker = new CommandDefinition("font.family", "Font family", "Raffica.Icon.Check", "31",
            Compact: placement,
            EnabledWhen: () => state.Enabled,
            DisabledReason: () => "Open a document first.",
            Picker: new PickerDefinition(
                () =>
                {
                    state.ListReads++;
                    return list;
                },
                id => state.Chosen.Add(id),
                SelectedId: () => state.Selected,
                IsMixed: () => state.Mixed,
                Editable: editable,
                Width: 120,
                MaxLength: maxLength));
        var tab = new RibbonTabDefinition("Home", "H",
        [
            new RibbonGroupDefinition("Font", "1",
            [
                picker,
                new CommandDefinition("bold", "Bold", "Raffica.Icon.Bold", "32", IconOnly: true),
                new CommandDefinition("italic", "Italic", "Raffica.Icon.Italic", "33", Compact: CompactPlacement.Overflow),
                new CommandDefinition("strike", "Strikethrough", "Raffica.Icon.Minus", "34"),
            ]),
        ]);
        var definition = new RibbonDefinition([tab]);
        definition.Validate();
        return definition;
    }

    private static (Window Window, RibbonView Ribbon, State State) Show(bool compact = false, bool editable = false, CompactPlacement placement = CompactPlacement.Inline, bool fieldCodes = false, PickerItem[]? items = null, int maxLength = 0)
    {
        var state = new State();
        var ribbon = new RibbonView { Definition = Build(state, editable, placement, items, maxLength), IsCompact = compact };
        ribbon.CommandInvoked += c => state.Invoked.Add(c.Id);
        var frame = new AppFrame { TabRow = ribbon.TabRow, Band = ribbon.Band, IsCompact = compact };
        var window = ControlHarness.Show(frame, ThemeMode.Light);
        window.Width = 1400;
        ControlHarness.Settle(window);
        if (fieldCodes)
        {
            ribbon.ShowFieldCodes = true;
            ribbon.FieldCodeTabLetter = "H";
            ControlHarness.Settle(window);
        }

        return (window, ribbon, state);
    }

    private static RibbonPicker PickerOf(RibbonView ribbon) =>
        ControlHarness.Descendants(ribbon.Band).OfType<RibbonPicker>().First();

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        ControlHarness.Settle(window);
    }

    [AvaloniaFact]
    public void ThePickerListsItemsAndReportsTheChosenId()
    {
        var (window, ribbon, state) = Show();
        var picker = PickerOf(ribbon);

        Assert.Equal(0, state.ListReads);
        Assert.Equal("Font family", AutomationProperties.GetName(picker));

        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        Assert.Equal(1, state.ListReads);
        Assert.Equal(["Alpha", "Beta", "Gamma"], picker.Items.Cast<object>().Select(i => i.ToString()));
        Assert.Equal(1, picker.SelectedIndex);

        picker.SelectedIndex = 2;
        ControlHarness.Settle(window);
        Assert.Equal(["c"], state.Chosen);
        Assert.Equal(["font.family"], state.Invoked);

        // The list is asked again on every open, so a changed list is current.
        picker.IsDropDownOpen = false;
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        Assert.Equal(2, state.ListReads);
    }

    // The picker puts the selection back to the state after a choice, which must not count as a second choice: one choice is reported once, by key and by click.
    [AvaloniaTheory]
    [InlineData("b")]
    [InlineData(null)]
    public void EnterOnAnEntryOfTheOpenListChoosesItOnce(string? shown)
    {
        var (window, ribbon, state) = Show();
        state.Selected = shown;
        var picker = PickerOf(ribbon);
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        var entry = Assert.IsType<ComboBoxItem>(picker.ContainerFromIndex(2));
        entry.Focus(NavigationMethod.Directional);
        ControlHarness.Settle(window);
        Assert.Empty(state.Chosen);

        Press(window, PhysicalKey.Enter);

        Assert.Equal(["c"], state.Chosen);
        Assert.Equal(["font.family"], state.Invoked);
        Assert.False(picker.IsDropDownOpen);
    }

    [AvaloniaTheory]
    [InlineData("b")]
    [InlineData(null)]
    public void AClickOnAnEntryOfTheOpenListChoosesItOnce(string? shown)
    {
        var (window, ribbon, state) = Show();
        state.Selected = shown;
        var picker = PickerOf(ribbon);
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        var entry = Assert.IsType<ComboBoxItem>(picker.ContainerFromIndex(2));
        var root = TopLevel.GetTopLevel(entry)!;
        var at = entry.TranslatePoint(new Point(entry.Bounds.Width / 2, entry.Bounds.Height / 2), root)!.Value;

        root.MouseDown(at, MouseButton.Left);
        root.MouseUp(at, MouseButton.Left);
        ControlHarness.Settle(window);

        Assert.Equal(["c"], state.Chosen);
        Assert.False(picker.IsDropDownOpen);
    }

    [AvaloniaFact]
    public void MixedShowsNoSelection()
    {
        var (window, ribbon, state) = Show();
        var picker = PickerOf(ribbon);
        state.Mixed = true;
        ribbon.RefreshCommandStates();
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);

        Assert.Equal(-1, picker.SelectedIndex);
        Assert.Equal(ShellStrings.PickerMixed, picker.PlaceholderText);
        Assert.Empty(state.Chosen);
        var value = Assert.IsAssignableFrom<IValueProvider>(ControlAutomationPeer.CreatePeerForElement(picker));
        Assert.Equal(ShellStrings.PickerMixed, value.Value);

        state.Mixed = false;
        state.Selected = "c";
        ribbon.RefreshCommandStates();
        ControlHarness.Settle(window);
        Assert.Equal(2, picker.SelectedIndex);
        Assert.Empty(state.Chosen);
        Assert.Equal("Gamma", Assert.IsAssignableFrom<IValueProvider>(ControlAutomationPeer.CreatePeerForElement(picker)).Value);
    }

    [AvaloniaFact]
    public void TheSizeBoxCommitsOnEnterAndRevertsOnEscape()
    {
        var (window, ribbon, state) = Show(editable: true);
        state.Selected = "11";
        ribbon.RefreshCommandStates();
        var picker = PickerOf(ribbon);
        var box = picker.GetVisualDescendants().OfType<TextBox>().First();
        Assert.Equal("11", picker.Text);
        ControlHarness.KeyboardFocus(window, box);

        picker.Text = "13";
        Press(window, PhysicalKey.Enter);
        Assert.Equal(["13"], state.Chosen);

        picker.Text = "99";
        Press(window, PhysicalKey.Escape);
        Assert.Equal("11", picker.Text);
        Assert.Equal(["13"], state.Chosen);

        // Numbers only: a letter never reaches the box, a digit and one decimal mark do.
        box.CaretIndex = box.Text!.Length;
        window.KeyTextInput("x");
        ControlHarness.Settle(window);
        Assert.Equal("11", picker.Text);
        window.KeyTextInput("5");
        ControlHarness.Settle(window);
        Assert.Equal("115", picker.Text);
    }

    [AvaloniaFact]
    public void ADisabledPickerShowsItsReason()
    {
        var (window, ribbon, state) = Show();
        var picker = PickerOf(ribbon);
        Assert.True(picker.IsEnabled);

        state.Enabled = false;
        ribbon.RefreshCommandStates();
        ControlHarness.Settle(window);

        Assert.False(picker.IsEnabled);
        var tip = Assert.IsType<TooltipContent>(ToolTip.GetTip(picker));
        Assert.Equal("Open a document first.", tip.Description);
        Assert.True(ToolTip.GetShowOnDisabled(picker));

        state.Enabled = true;
        ribbon.RefreshCommandStates();
        Assert.True(picker.IsEnabled);
        Assert.NotEqual("Open a document first.", ((TooltipContent)ToolTip.GetTip(picker)!).Description);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheKeyTipFitsTheBadge(bool editable)
    {
        var (window, ribbon, _) = Show(editable: editable, fieldCodes: true);

        Assert.Contains(window.GetVisualDescendants().OfType<FieldCodeBadge>(), b => b.Text == "31");
        var offenders = BadgeFit.Find(window, ribbon.Band);
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders.Distinct()));
    }

    [AvaloniaFact]
    public void TheCompactBarKeepsThePickerReachable()
    {
        // Inline: the picker stays a picker in the compact band.
        var (window, ribbon, state) = Show(compact: true);
        Assert.True(ribbon.IsEffectivelyCompact);
        Assert.NotNull(PickerOf(ribbon));
        Assert.Equal(0, state.ListReads);

        // Overflow: it becomes a menu item with its name in the group's more menu, and its list is read only when the submenu opens.
        var (window2, ribbon2, state2) = Show(compact: true, placement: CompactPlacement.Overflow);
        Assert.Empty(ControlHarness.Descendants(ribbon2.Band).OfType<RibbonPicker>());
        var more = ControlHarness.Descendants(ribbon2.Band).OfType<Button>().First(b => b.Classes.Contains("ribbon-more"));
        var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
        var item = flyout.Items.OfType<MenuItem>().First(i => Equals(i.Header, "Font family"));
        Assert.Equal(0, state2.ListReads);

        item.Open();
        ControlHarness.Settle(window2);
        Assert.Equal(1, state2.ListReads);
        var choices = item.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Alpha", "Beta", "Gamma"], choices.Select(c => c.Header?.ToString()));
        Assert.True(choices[1].IsChecked);

        choices[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        ControlHarness.Settle(window2);
        Assert.Equal(["c"], state2.Chosen);
        Assert.Equal(["font.family"], state2.Invoked);
        Assert.NotNull(window);
    }

    [AvaloniaFact]
    public void APickerCannotBeLargeOrHaveAMenu()
    {
        var picker = new PickerDefinition(() => Items, _ => { });
        var large = new RibbonDefinition([new RibbonTabDefinition("T", "T", [new RibbonGroupDefinition("G", "1", [new CommandDefinition("p", "P", "Raffica.Icon.Check", "11", Size: CommandSize.Large, Picker: picker)])])]);
        Assert.Throws<InvalidOperationException>(large.Validate);

        var both = new RibbonDefinition([new RibbonTabDefinition("T", "T", [new RibbonGroupDefinition("G", "1", [new CommandDefinition("p", "P", "Raffica.Icon.Check", "11", Items: [new CommandDefinition("q", "Q", "Raffica.Icon.Check", "A")], Picker: picker)])])]);
        Assert.Throws<InvalidOperationException>(both.Validate);
    }

    [AvaloniaFact]
    public void TheGalleryShowsThePicker()
    {
        var settings = Path.Combine(Path.GetTempPath(), "raffica-picker-" + Guid.NewGuid().ToString("N") + ".json");
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var window = new FrameDemoWindow(GalleryOptions.Parse(["--view", "frame", "--settings-file", settings])) { Width = 1400, Height = 700 };
        try
        {
            window.Show();
            ControlHarness.Settle(window);

            var picker = ControlHarness.Descendants(window.Ribbon.Band).OfType<RibbonPicker>().Single();
            Assert.Equal(GalleryStrings.CmdFontFamily, AutomationProperties.GetName(picker));
            Assert.True(picker.Bounds.Width > 0);
        }
        finally
        {
            window.Close();
            File.Delete(settings);
        }
    }

    private static TextBox BoxOf(RibbonPicker picker) => picker.GetVisualDescendants().OfType<TextBox>().First();

    [AvaloniaFact]
    public void TypingTheFieldCodeOpensTheInlinePicker()
    {
        var state = new State();
        var f = FieldCodeFixture.Create(definition: Build(state, editable: false, CompactPlacement.Inline));
        var picker = PickerOf(f.Ribbon);
        Assert.Equal(0, state.ListReads);

        f.Alt();
        f.TypeCode("H");
        f.TypeCode("31");

        Assert.True(picker.IsDropDownOpen);
        Assert.Equal(1, state.ListReads);
        Assert.Empty(state.Chosen);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
    }

    // In tabs only a key tip that ends at a picker opens it in the band the key tips peeked: the band stays until the list is used or closed,
    // and a plain command reached the same way still ends the peek after it runs.
    [AvaloniaFact]
    public void TypingTheFieldCodeOfAPickerInTabsOnlyOpensItInThePeekedBand()
    {
        var state = new State();
        var f = FieldCodeFixture.Create(definition: Build(state, editable: false, CompactPlacement.Inline));
        f.Ribbon.IsTabsOnly = true;
        ControlHarness.Settle(f.Window);
        var bandRow = ControlHarness.Part<Border>(f.Frame, "PART_BandRow");

        f.Alt();
        f.TypeCode("H");
        Assert.True(f.Ribbon.IsPeeking);
        f.TypeCode("31");

        var picker = PickerOf(f.Ribbon);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.True(f.Ribbon.IsPeeking);
        Assert.True(bandRow.IsEffectivelyVisible);
        Assert.True(picker.IsEffectivelyVisible);
        Assert.True(picker.IsDropDownOpen);
        Assert.Equal(1, state.ListReads);
        Assert.Empty(state.Chosen);

        picker.IsDropDownOpen = false;
        ControlHarness.Settle(f.Window);
        f.Ribbon.EndPeek();
        ControlHarness.Settle(f.Window);

        f.Alt();
        f.TypeCode("H");
        Assert.True(f.Ribbon.IsPeeking);
        f.TypeCode("32");

        Assert.Equal(["bold"], f.Invoked);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.IsPeeking);
        Assert.False(bandRow.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TypingTheFieldCodeFocusesTheSizeBoxWithTheTextSelected()
    {
        var state = new State { Selected = "11" };
        var f = FieldCodeFixture.Create(definition: Build(state, editable: true, CompactPlacement.Inline));
        var picker = PickerOf(f.Ribbon);
        picker.RefreshState();

        f.Alt();
        f.TypeCode("H");
        f.TypeCode("31");

        var box = BoxOf(picker);
        Assert.True(box.IsFocused);
        Assert.Equal("11", box.SelectedText);
        Assert.Equal("11", picker.Text);
        Assert.False(picker.IsDropDownOpen);

        // The code's characters were not typed into the box; the next digits overtype the selection.
        f.Window.KeyTextInput("8");
        ControlHarness.Settle(f.Window);
        Assert.Equal("8", picker.Text);
    }

    [AvaloniaFact]
    public void TypingTheFieldCodeOfAnOverflowedPickerOpensItsSubmenu()
    {
        var state = new State();
        var f = FieldCodeFixture.Create(definition: Build(state, editable: false, CompactPlacement.Overflow));
        f.Ribbon.IsCompact = true;
        ControlHarness.Settle(f.Window);
        Assert.Empty(ControlHarness.Descendants(f.Ribbon.Band).OfType<RibbonPicker>());

        f.Alt();
        f.TypeCode("H");
        f.TypeCode("31");
        ControlHarness.Settle(f.Window);

        var more = ControlHarness.Descendants(f.Ribbon.Band).OfType<Button>().First(b => b.Classes.Contains("ribbon-more"));
        var flyout = Assert.IsType<MenuFlyout>(more.Flyout);
        Assert.True(flyout.IsOpen);
        var item = flyout.Items.OfType<MenuItem>().First(i => Equals(i.Header, "Font family"));
        Assert.True(item.IsSubMenuOpen);
        Assert.Equal(1, state.ListReads);
        Assert.Equal(["Alpha", "Beta", "Gamma"], item.Items.OfType<MenuItem>().Select(c => c.Header?.ToString()));
        Assert.Empty(state.Chosen);
    }

    [AvaloniaFact]
    public void ATypedMatchWithTheListLoadedDoesNotCommitBeforeEnter()
    {
        var (window, ribbon, state) = Show(editable: true, items: Sizes);
        state.Selected = "11";
        ribbon.RefreshCommandStates();
        var picker = PickerOf(ribbon);
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        picker.IsDropDownOpen = false;
        ControlHarness.Settle(window);
        Assert.True(picker.ItemsLoaded);
        ControlHarness.KeyboardFocus(window, BoxOf(picker));

        picker.Text = "";
        window.KeyTextInput("1");
        window.KeyTextInput("2");
        ControlHarness.Settle(window);

        Assert.Equal("12", picker.Text);
        Assert.Empty(state.Chosen);
        Assert.Empty(state.Invoked);

        Press(window, PhysicalKey.Enter);
        Assert.Equal(["12"], state.Chosen);
    }

    [AvaloniaFact]
    public void ChoosingFromTheListOfTheSizeBoxCommits()
    {
        var (window, ribbon, state) = Show(editable: true, items: Sizes);
        var picker = PickerOf(ribbon);
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);

        picker.SelectedIndex = 3;
        ControlHarness.Settle(window);

        Assert.Equal(["14"], state.Chosen);
        Assert.NotNull(ribbon);
    }

    [AvaloniaFact]
    public async Task APastedNonNumberNeverStaysInTheBox()
    {
        var (window, ribbon, state) = Show(editable: true, maxLength: 4);
        state.Selected = "11";
        ribbon.RefreshCommandStates();
        var picker = PickerOf(ribbon);
        var box = BoxOf(picker);
        ControlHarness.KeyboardFocus(window, box);

        await window.Clipboard!.SetTextAsync("abc");
        box.SelectAll();
        box.Paste();
        ControlHarness.Settle(window);
        Assert.Equal("11", picker.Text);
        Assert.Equal("11", box.Text);

        await window.Clipboard!.SetTextAsync("99999999999");
        box.SelectAll();
        box.Paste();
        ControlHarness.Settle(window);
        Assert.Equal("11", picker.Text);

        await window.Clipboard!.SetTextAsync("1638");
        box.SelectAll();
        box.Paste();
        ControlHarness.Settle(window);
        Assert.Equal("1638", picker.Text);
        Press(window, PhysicalKey.Enter);
        Assert.Equal(["1638"], state.Chosen);
    }

    [AvaloniaFact]
    public void TheSizeBoxStopsAtTheDigitCap()
    {
        var (window, ribbon, state) = Show(editable: true, maxLength: 4);
        state.Selected = "";
        ribbon.RefreshCommandStates();
        var picker = PickerOf(ribbon);
        ControlHarness.KeyboardFocus(window, BoxOf(picker));

        foreach (var c in "123456789")
        {
            window.KeyTextInput(c.ToString());
        }

        ControlHarness.Settle(window);
        Assert.Equal("1234", picker.Text);
        Press(window, PhysicalKey.Enter);
        Assert.Equal(["1234"], state.Chosen);
    }

    [AvaloniaFact]
    public void EmptyTextAndEnterRevertsWithoutCommitting()
    {
        var (window, ribbon, state) = Show(editable: true);
        state.Selected = "11";
        ribbon.RefreshCommandStates();
        var picker = PickerOf(ribbon);
        ControlHarness.KeyboardFocus(window, BoxOf(picker));

        picker.Text = "";
        Press(window, PhysicalKey.Enter);

        Assert.Equal("11", picker.Text);
        Assert.Empty(state.Chosen);
    }

    [AvaloniaFact]
    public void APendingEditSurvivesARefreshAndLeavingTheBoxPutsTheStateBack()
    {
        var (window, ribbon, state) = Show(editable: true);
        state.Selected = "11";
        ribbon.RefreshCommandStates();
        var picker = PickerOf(ribbon);
        ControlHarness.KeyboardFocus(window, BoxOf(picker));

        picker.Text = "7";
        ribbon.RefreshCommandStates();
        Assert.Equal("7", picker.Text);

        // The state moved on meanwhile; leaving the box shows it.
        state.Selected = "13";
        var other = ControlHarness.Descendants(ribbon.Band).OfType<RibbonButton>().First();
        ControlHarness.KeyboardFocus(window, other);
        Assert.Equal("13", picker.Text);
        Assert.Empty(state.Chosen);
    }

    [AvaloniaFact]
    public void TheAutomationValueSetsTheSizeOnlyWhileEnabled()
    {
        var (window, ribbon, state) = Show(editable: true);
        var picker = PickerOf(ribbon);
        var peer = Assert.IsAssignableFrom<IValueProvider>(ControlAutomationPeer.CreatePeerForElement(picker));

        state.Enabled = false;
        ribbon.RefreshCommandStates();
        peer.SetValue("14");
        Assert.Empty(state.Chosen);

        state.Enabled = true;
        ribbon.RefreshCommandStates();
        peer.SetValue("14");
        Assert.Equal(["14"], state.Chosen);
        Assert.NotNull(window);
    }

    private static readonly PickerItem[] OneOff = [new("a", "Alpha"), new("b", "Beta"), new("c", "Gamma", "Gamma is taken.")];

    [AvaloniaFact]
    public void AChoiceThatIsOffSaysWhyAndIsNotTaken()
    {
        var (window, ribbon, state) = Show(items: OneOff);
        var picker = PickerOf(ribbon);
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        var items = Enumerable.Range(0, 3).Select(i => picker.ContainerFromIndex(i)!).ToList();
        Assert.Equal([true, true, false], items.Select(i => i.IsEnabled));
        Assert.Equal("Gamma is taken.", ToolTip.GetTip(items[2]));
        Assert.True(ToolTip.GetShowOnDisabled(items[2]));
        Assert.Equal("Gamma is taken.", AutomationProperties.GetHelpText(items[2]));
        Assert.Null(ToolTip.GetTip(items[1]));

        // Typing its first letter can select it all the same.
        picker.SelectedIndex = 2;
        ControlHarness.Settle(window);
        Assert.Empty(state.Chosen);
        Assert.Equal(1, picker.SelectedIndex);

        picker.SelectedIndex = 0;
        ControlHarness.Settle(window);
        Assert.Equal(["a"], state.Chosen);
    }

    // The containers of a list are used again for the next one.
    [AvaloniaFact]
    public void AChoiceThatIsBackHasNoReasonLeft()
    {
        PickerItem[] items = [.. OneOff];
        var (window, ribbon, _) = Show(items: items);
        var picker = PickerOf(ribbon);
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        picker.IsDropDownOpen = false;
        ControlHarness.Settle(window);
        items[2] = new PickerItem("c", "Gamma");
        items[0] = new PickerItem("a", "Alpha", "Alpha is taken.");
        picker.IsDropDownOpen = true;
        ControlHarness.Settle(window);
        Assert.Equal([false, true, true], Enumerable.Range(0, 3).Select(i => picker.ContainerFromIndex(i)!.IsEnabled));
        Assert.Null(ToolTip.GetTip(picker.ContainerFromIndex(2)!));
    }

    [AvaloniaFact]
    public void AChoiceThatIsOffIsOffInTheOverflowMenuToo()
    {
        var state = new State();
        var command = Build(state, editable: false, CompactPlacement.Overflow, OneOff).Tabs[0].Groups[0].Commands[0];
        var choices = RibbonPicker.CreateChoiceItems(command, static _ => { }).ToList();
        Assert.Equal([true, true, false], choices.Select(c => c.IsEnabled));
        Assert.Equal("Gamma is taken.", ToolTip.GetTip(choices[2]));
        Assert.Equal("Gamma is taken.", AutomationProperties.GetHelpText(choices[2]));
        Assert.Null(ToolTip.GetTip(choices[0]));
    }

    // Things to do, such as rows or columns to insert: none of them holds, and none is done on the way through the closed box.
    [AvaloniaFact]
    public void AnActionIsDoneOnlyFromTheOpenList()
    {
        var state = new State();
        var command = new CommandDefinition("insert", "Insert", "Raffica.Icon.Check", "11", Picker: new PickerDefinition(() => Items, state.Chosen.Add, IsAction: true));
        var definition = new RibbonDefinition([new RibbonTabDefinition("Home", "H", [new RibbonGroupDefinition("Cells", "1", [command])])]);
        var ribbon = new RibbonView { Definition = definition };
        var window = ControlHarness.Show(new AppFrame { TabRow = ribbon.TabRow, Band = ribbon.Band }, ThemeMode.Light);
        ControlHarness.Settle(window);
        var picker = PickerOf(ribbon);
        Assert.Equal(("Insert", -1), (picker.PlaceholderText, picker.SelectedIndex));

        // The same one twice, with the keyboard.
        for (var i = 0; i < 2; i++)
        {
            picker.Open();
            ControlHarness.Settle(window);
            Press(window, PhysicalKey.ArrowDown);
            Press(window, PhysicalKey.Enter);
            Assert.Equal((false, -1, i + 1), (picker.IsDropDownOpen, picker.SelectedIndex, state.Chosen.Count));
        }

        Assert.Single(state.Chosen.Distinct());
        Action[] ways =
        [
            () => window.MouseWheel(picker.TranslatePoint(new Point(5, 5), window)!.Value, new Vector(0, -1)),
            () => window.KeyTextInput("g"),
            () => Press(window, PhysicalKey.End),
            () => Press(window, PhysicalKey.ArrowDown),

            // The first letter in the open list, and Esc.
            () =>
            {
                picker.Open();
                ControlHarness.Settle(window);
                window.KeyTextInput("g");
                ControlHarness.Settle(window);
                Press(window, PhysicalKey.Escape);
            },
        ];
        foreach (var way in ways)
        {
            picker.IsDropDownOpen = false;
            picker.Focus();
            way();
            ControlHarness.Settle(window);
            Assert.Equal((2, -1, "Insert"), (state.Chosen.Count, picker.SelectedIndex, picker.PlaceholderText));
        }

        // Whatever else selects one in the closed box.
        picker.IsDropDownOpen = false;
        picker.SelectedIndex = 1;
        Assert.Equal((2, -1), (state.Chosen.Count, picker.SelectedIndex));

        Assert.All(RibbonPicker.CreateChoiceItems(command, static _ => { }), choice => Assert.Equal(MenuItemToggleType.None, choice.ToggleType));
    }
}
