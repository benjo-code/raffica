using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class SearchFieldTests
{
    private static (Window Window, SearchField Search, List<CommandDefinition> Chosen) Show()
    {
        var search = new SearchField { Source = SampleRibbon.Create(), Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var chosen = new List<CommandDefinition>();
        search.CommandChosen += chosen.Add;
        var window = ControlHarness.Show(search, ThemeMode.Light);
        return (window, search, chosen);
    }

    private static void Type(Window window, SearchField search, string text)
    {
        search.FocusAndSelect();
        window.KeyTextInput(text);
        ControlHarness.Settle(window);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        ControlHarness.Settle(window);
    }

    private static Popup PopupOf(SearchField search) => ControlHarness.Part<Popup>(search, "PART_Popup");

    private static List<SearchResultRow> Rows(SearchField search) => ControlHarness.Descendants(search).OfType<SearchResultRow>().ToList();

    private static (Window Window, SearchField Search, List<string> Queries) ShowWithEntries(Func<string, IReadOnlyList<SearchEntry>> entries)
    {
        var (window, search, _) = Show();
        var queries = new List<string>();
        search.ExtraResults = query =>
        {
            queries.Add(query);
            return entries(query);
        };
        return (window, search, queries);
    }

    private static List<TextBlock> Headings(SearchField search) =>
        ControlHarness.Descendants(search).OfType<TextBlock>().Where(t => t.Classes.Contains("search-group")).ToList();

    [AvaloniaFact]
    public void ExtraResultsAppearAfterCommandsUnderTheirGroup()
    {
        var (window, search, _) = ShowWithEntries(_ =>
        [
            new SearchEntry("Pages", "Page 3", () => { }, "Introduction"),
            new SearchEntry("Pages", "Page 7", () => { }),
            new SearchEntry("Bookmarks", "Bookmark one", () => { }),
        ]);

        Type(window, search, "bo");

        var rows = Rows(search);
        Assert.Equal(["Bold", "Bookmark", "Page 3", "Page 7", "Bookmark one"], rows.Select(r => r.Label));
        var headings = Headings(search);
        Assert.Equal(["Pages", "Bookmarks"], headings.Select(h => h.Text));
        var order = ControlHarness.Descendants(search).Where(c => c is SearchResultRow || c.Classes.Contains("search-group")).ToList();
        Assert.Same(headings[0], order[2]);
        Assert.Same(rows[2], order[3]);
        Assert.Contains(ControlHarness.Descendants(rows[2]).OfType<TextBlock>(), t => t.Text == "Introduction");
        Assert.True(rows[0].IsActive);
    }

    [AvaloniaFact]
    public void ExtraResultsAreCappedAtEightPerGroup()
    {
        var (window, search, _) = ShowWithEntries(_ => Enumerable.Range(1, 12).Select(i => new SearchEntry("Pages", $"Page {i}", () => { })).ToList());

        Type(window, search, "bo");

        Assert.Equal(8, Rows(search).Count(r => r.Label.StartsWith("Page ", StringComparison.Ordinal)));
        Assert.DoesNotContain(Rows(search), r => r.Label == "Page 9");
    }

    [AvaloniaFact]
    public void EnterRunsTheChosenEntry()
    {
        var ran = new List<string>();
        var (window, search, _) = ShowWithEntries(_ => [new SearchEntry("Pages", "Page 3", () => ran.Add("p3")), new SearchEntry("Pages", "Page 7", () => ran.Add("p7"))]);
        Type(window, search, "bo");

        Press(window, PhysicalKey.ArrowDown); // Bookmark
        Press(window, PhysicalKey.ArrowDown); // Page 3
        Press(window, PhysicalKey.ArrowDown); // Page 7
        Assert.Equal("Page 7", Rows(search).Single(r => r.IsActive).Label);
        Press(window, PhysicalKey.Enter);

        Assert.Equal(["p7"], ran);
        Assert.False(PopupOf(search).IsOpen);
    }

    [AvaloniaFact]
    public void ClickRunsTheEntry()
    {
        var ran = new List<string>();
        var (window, search, _) = ShowWithEntries(_ => [new SearchEntry("Pages", "Page 3", () => ran.Add("p3"))]);
        Type(window, search, "bo");

        DocumentTabsTests.Click(window, Rows(search).Single(r => r.Label == "Page 3"));

        Assert.Equal(["p3"], ran);
    }

    [AvaloniaFact]
    public void NoProviderChangesNothing()
    {
        var (window, search, chosen) = Show();
        Assert.Null(search.ExtraResults);

        Type(window, search, "bo");

        Assert.Equal(["Bold", "Bookmark"], Rows(search).Select(r => r.Label));
        Assert.Empty(Headings(search));
        Assert.Empty(chosen);
    }

    [AvaloniaFact]
    public void ProviderIsNotCalledForAnEmptyQuery()
    {
        var (window, search, queries) = ShowWithEntries(_ => []);

        Type(window, search, "bo");
        Assert.Contains("bo", queries);
        queries.Clear();
        ControlHarness.Part<TextBox>(search, "PART_Input").Text = "  ";
        ControlHarness.Settle(window);
        ControlHarness.Part<TextBox>(search, "PART_Input").Text = string.Empty;
        ControlHarness.Settle(window);

        Assert.Empty(queries);
    }

    [AvaloniaFact]
    public void Is26HighWithPlaceholder()
    {
        var (_, search, _) = Show();
        var input = ControlHarness.Part<TextBox>(search, "PART_Input");

        Assert.Equal(26, search.Bounds.Height, 0.01);
        Assert.Equal(ShellStrings.SearchCommands, input.PlaceholderText);
        Assert.Equal(ShellStrings.SearchCommands, Avalonia.Automation.AutomationProperties.GetName(input));
        Assert.NotEmpty(ControlHarness.Descendants(search).OfType<StrokeIcon>()); // the magnifier
        Assert.Equal(new Avalonia.CornerRadius(3), input.CornerRadius);
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void TheKeycapShowsItsWholeTextCentredInTheField(string culture)
    {
        // "Strg+K" has a descender: the line box of the keycap's text must hold the face's whole height (no line height below it),
        // the keycap must hold the text, and the field must hold the keycap, centred in its 26 px.
        var original = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo(culture);
            var (_, search, _) = Show();
            var keycap = ControlHarness.Part<Border>(search, "PART_Keycap");
            var text = Assert.IsType<TextBlock>(keycap.Child);
            Assert.Equal(KeyNames.Format(FrameKeys.TextOf(SearchShortcut.CtrlK, OperatingSystem.IsMacOS()), ShellStrings.Culture), text.Text);

            // The height the face needs for this text at its size and weight, without a line height of its own.
            var probe = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
            probe.Measure(Size.Infinity);
            Assert.True(text.Bounds.Height >= probe.DesiredSize.Height - 0.01, $"the text's line box ({text.Bounds.Height}) is lower than its face needs ({probe.DesiredSize.Height})");

            var inText = text.TranslatePoint(default, keycap)!.Value;
            Assert.True(inText.Y >= -0.01 && inText.Y + text.Bounds.Height <= keycap.Bounds.Height + 0.01, $"the text ({inText.Y} to {inText.Y + text.Bounds.Height}) leaves the keycap (0 to {keycap.Bounds.Height})");
            Assert.True(text.Bounds.Width >= probe.DesiredSize.Width - 0.01);

            var inField = keycap.TranslatePoint(default, search)!.Value;
            Assert.True(inField.Y >= 1 - 0.01 && inField.Y + keycap.Bounds.Height <= search.Bounds.Height - 1 + 0.01, $"the keycap ({inField.Y} to {inField.Y + keycap.Bounds.Height}) leaves the field inside its edge");
            Assert.Equal(search.Bounds.Height / 2, inField.Y + keycap.Bounds.Height / 2, 0.51);
            Assert.Equal(keycap.Bounds.Height / 2, inText.Y + text.Bounds.Height / 2, 0.51);
        }
        finally
        {
            ShellStrings.Culture = original;
        }
    }

    [AvaloniaFact]
    public void TheKeycapShowsWhileEmptyAndUnfocused()
    {
        var search = new SearchField { Source = SampleRibbon.Create(), Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var elsewhere = new Button { Content = "Elsewhere" };
        var window = ControlHarness.Show(new StackPanel { VerticalAlignment = VerticalAlignment.Top, Children = { search, elsewhere } }, ThemeMode.Light);
        var input = ControlHarness.Part<TextBox>(search, "PART_Input");
        var keycap = ControlHarness.Part<Border>(search, "PART_Keycap");
        var text = Assert.IsType<TextBlock>(keycap.Child);
        string Expected(SearchShortcut shortcut) => KeyNames.Format(FrameKeys.TextOf(shortcut, OperatingSystem.IsMacOS()), ShellStrings.Culture);

        // Empty and not focused: the shortcut at the right end of the field, the tooltip still names it.
        Assert.True(keycap.IsEffectivelyVisible);
        Assert.Equal(Expected(SearchShortcut.CtrlK), text.Text);
        var right = keycap.TranslatePoint(new Point(keycap.Bounds.Width, 0), search)!.Value.X;
        Assert.InRange(search.Bounds.Width - right, 0, 8);
        Assert.IsType<TooltipContent>(ToolTip.GetTip(search));

        // The app's shortcut is the one shown.
        search.Shortcut = SearchShortcut.AltQ;
        ControlHarness.Settle(window);
        Assert.Equal(Expected(SearchShortcut.AltQ), text.Text);

        // Focus hides it, and so does text; empty and unfocused again shows it.
        search.FocusAndSelect();
        ControlHarness.Settle(window);
        Assert.False(keycap.IsVisible);

        window.KeyTextInput("bo");
        ControlHarness.Settle(window);
        Assert.False(keycap.IsVisible);

        ControlHarness.KeyboardFocus(window, elsewhere);
        ControlHarness.Settle(window);
        Assert.False(input.IsFocused);
        Assert.False(keycap.IsVisible);

        input.Text = string.Empty;
        ControlHarness.Settle(window);
        Assert.True(keycap.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(SearchShortcut.AltQ)]
    [InlineData(SearchShortcut.CtrlK)]
    public void TheKeycapGivesWayToTheFieldCodeOfTheSearchField(SearchShortcut shortcut)
    {
        var f = FieldCodeFixture.Create();
        f.Search.Shortcut = shortcut;
        ControlHarness.Settle(f.Window);
        var keycap = ControlHarness.Part<Border>(f.Search, "PART_Keycap");
        Assert.True(keycap.IsEffectivelyVisible);

        // The key tips show: the badge of the field says its key, and it covers no text of the field (the keycap is gone meanwhile).
        f.Alt();
        Assert.Contains("Q", f.BadgeTexts());
        Assert.False(keycap.IsEffectivelyVisible);
        Assert.Empty(BadgeFit.FindOn(f.Window, f.Search));

        // The mode ends: the keycap is back.
        f.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.DoesNotContain("Q", f.BadgeTexts());
        Assert.True(keycap.IsEffectivelyVisible);

        // On to a tab's command codes the field's badge goes, and the keycap comes back with it.
        f.Alt();
        Assert.False(keycap.IsEffectivelyVisible);
        f.TypeCode("H");
        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
        Assert.DoesNotContain("Q", f.BadgeTexts());
        Assert.True(keycap.IsEffectivelyVisible);
        Assert.Empty(BadgeFit.FindOn(f.Window, f.Search));
    }

    [AvaloniaFact]
    public void TypingShowsMatchingCommandsAndEnterChoosesTheFirst()
    {
        var (window, search, chosen) = Show();

        Type(window, search, "bo");

        Assert.True(PopupOf(search).IsOpen);
        var rows = Rows(search);
        Assert.Equal(["Bold", "Bookmark"], rows.Select(r => r.Label));
        Assert.All(rows, r => Assert.Equal(28, r.Bounds.Height, 0.01));
        Assert.Equal("Ctrl+B", rows[0].ShortcutText);
        Assert.True(rows[0].IsActive);

        Press(window, PhysicalKey.Enter);

        Assert.Equal(["bold"], chosen.Select(c => c.Id));
        Assert.False(PopupOf(search).IsOpen);
    }

    [AvaloniaFact]
    public void DownMovesTheChoiceAndRowClickChooses()
    {
        var (window, search, chosen) = Show();
        Type(window, search, "bo");

        Press(window, PhysicalKey.ArrowDown);
        Assert.False(Rows(search)[0].IsActive);
        Assert.True(Rows(search)[1].IsActive);
        Press(window, PhysicalKey.ArrowDown); // stays on the last row
        Assert.True(Rows(search)[1].IsActive);
        Press(window, PhysicalKey.ArrowUp);
        Assert.True(Rows(search)[0].IsActive);
        Press(window, PhysicalKey.ArrowDown);
        Press(window, PhysicalKey.Enter);
        Assert.Equal(["bookmark"], chosen.Select(c => c.Id));

        chosen.Clear();
        Type(window, search, "bo");
        DocumentTabsTests.Click(window, Rows(search)[0]);
        Assert.Equal(["bold"], chosen.Select(c => c.Id));
    }

    [AvaloniaFact]
    public void EscClosesTheResultsAndKeepsTheText()
    {
        var (window, search, chosen) = Show();
        Type(window, search, "bo");
        Assert.True(PopupOf(search).IsOpen);

        Press(window, PhysicalKey.Escape);

        Assert.False(PopupOf(search).IsOpen);
        Assert.Equal("bo", ControlHarness.Part<TextBox>(search, "PART_Input").Text);
        Assert.Empty(chosen);
        // Typing again opens the results again.
        window.KeyTextInput("o");
        ControlHarness.Settle(window);
        Assert.True(PopupOf(search).IsOpen);
    }

    [AvaloniaFact]
    public void CtrlKFocusesTheField()
    {
        var button = new Button { Content = "Other" };
        var search = new SearchField { Source = SampleRibbon.Create(), Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var window = ControlHarness.Show(new StackPanel { Children = { button, search } }, ThemeMode.Light);
        FrameKeys.Attach(window, search);
        var input = ControlHarness.Part<TextBox>(search, "PART_Input");
        input.Text = "abc";
        button.Focus();
        ControlHarness.Settle(window);
        Assert.False(input.IsFocused);

        Press(window, PhysicalKey.K, RawInputModifiers.Control);

        Assert.True(input.IsFocused);
        Assert.Equal(0, input.SelectionStart);
        Assert.Equal(3, input.SelectionEnd);
    }

    private static (Window Window, TextBox Input, Button Other) ShowWithAltQ()
    {
        var button = new Button { Content = "Other" };
        var search = new SearchField { Source = SampleRibbon.Create(), Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var window = ControlHarness.Show(new StackPanel { Children = { button, search } }, ThemeMode.Light);
        FrameKeys.Attach(window, search, SearchShortcut.AltQ);
        var input = ControlHarness.Part<TextBox>(search, "PART_Input");
        button.Focus();
        ControlHarness.Settle(window);
        Assert.False(input.IsFocused);
        return (window, input, button);
    }

    // The key that stands for Cmd/Ctrl in a window: the hotkey configuration of the platform, as FrameKeys reads it. A real macOS app binds Meta there, but the
    // headless platform binds the default configuration (Control) on every OS, so a headless window takes Control even on macOS.
    private static RawInputModifiers CommandKey => (RawInputModifiers)(int)Application.Current!.PlatformSettings!.HotkeyConfiguration.CommandModifiers;

    [AvaloniaFact]
    public void AltQFocusesTheFieldWhenTheAppAsksForIt()
    {
        var (window, input, _) = ShowWithAltQ();

        if (OperatingSystem.IsMacOS())
        {
            // On macOS the option is ⇧⌘K (the command key of the platform with Shift): ⌘K alone is left to the app, and Alt+Q does nothing.
            Press(window, PhysicalKey.Q, RawInputModifiers.Alt);
            Assert.False(input.IsFocused);
            Press(window, PhysicalKey.K, CommandKey);
            Assert.False(input.IsFocused);
            Press(window, PhysicalKey.K, CommandKey | RawInputModifiers.Shift);
        }
        else
        {
            // Ctrl+K is not the key of this frame.
            Press(window, PhysicalKey.K, RawInputModifiers.Control);
            Assert.False(input.IsFocused);
            Press(window, PhysicalKey.Q, RawInputModifiers.Alt);
        }

        Assert.True(input.IsFocused);
    }

    [Fact]
    public void TheAltQGestureIsAltQOnWindowsAndLinuxAndShiftCommandKOnMacOs()
    {
        var other = FrameKeys.GestureOf(SearchShortcut.AltQ, KeyModifiers.Control, macOs: false);
        Assert.Equal(Key.Q, other.Key);
        Assert.Equal(KeyModifiers.Alt, other.KeyModifiers);
        Assert.Equal("Alt+Q", FrameKeys.TextOf(SearchShortcut.AltQ, macOs: false));

        var mac = FrameKeys.GestureOf(SearchShortcut.AltQ, KeyModifiers.Meta, macOs: true);
        Assert.Equal(Key.K, mac.Key);
        Assert.Equal(KeyModifiers.Meta | KeyModifiers.Shift, mac.KeyModifiers);
        Assert.Equal("Meta+Shift+K", FrameKeys.TextOf(SearchShortcut.AltQ, macOs: true));
        foreach (var language in new[] { "en", "de" })
        {
            var ui = CultureInfo.GetCultureInfo(language);
            Assert.Equal("⇧⌘K", KeyNames.Format(FrameKeys.TextOf(SearchShortcut.AltQ, macOs: true), ui, macOs: true));
            Assert.Equal("⌘K", KeyNames.Format(FrameKeys.TextOf(SearchShortcut.CtrlK, macOs: true), ui, macOs: true));
        }
        Assert.Equal("Meta+K", FrameKeys.TextOf(SearchShortcut.CtrlK, macOs: true));
        Assert.Equal("Ctrl+K", FrameKeys.TextOf(SearchShortcut.CtrlK, macOs: false));

        Assert.Equal(new KeyGesture(Key.K, KeyModifiers.Control), FrameKeys.GestureOf(SearchShortcut.CtrlK, KeyModifiers.Control, macOs: false));
        Assert.Equal(new KeyGesture(Key.K, KeyModifiers.Meta), FrameKeys.GestureOf(SearchShortcut.CtrlK, KeyModifiers.Meta, macOs: true));
    }

    [AvaloniaFact]
    public void CtrlAltQIsAltGrAndNeverFocusesTheField()
    {
        // AltGr+Q types "@" on some layouts and Windows reports it as Ctrl+Alt.
        var (window, input, _) = ShowWithAltQ();
        Press(window, PhysicalKey.Q, RawInputModifiers.Control | RawInputModifiers.Alt);
        Assert.False(input.IsFocused);
    }

    [AvaloniaFact]
    public void TheTooltipNamesAltQ()
    {
        var original = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo("en");
            Assert.Equal(OperatingSystem.IsMacOS() ? "Search (⇧⌘K)" : "Search (Alt+Q)", SearchField.CreateTooltip(SearchShortcut.AltQ).Title);
            ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
            Assert.Equal(OperatingSystem.IsMacOS() ? "Suchen (⇧⌘K)" : "Suchen (Alt+Q)", SearchField.CreateTooltip(SearchShortcut.AltQ).Title);
        }
        finally
        {
            ShellStrings.Culture = original;
        }
    }

    [AvaloniaFact]
    public void TooltipNamesTheShortcut()
    {
        var (_, search, _) = Show();
        var original = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo("en");
            Assert.Equal(OperatingSystem.IsMacOS() ? "Search (⌘K)" : "Search (Ctrl+K)", SearchField.CreateTooltip().Title);
            ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
            Assert.Equal(OperatingSystem.IsMacOS() ? "Suchen (⌘K)" : "Suchen (Strg+K)", SearchField.CreateTooltip().Title);
        }
        finally
        {
            ShellStrings.Culture = original;
        }

        Assert.IsType<TooltipContent>(ToolTip.GetTip(search));
    }

    [AvaloniaFact]
    public void NoResultsShowsTheNoResultsLine()
    {
        var (window, search, chosen) = Show();

        Type(window, search, "zzzz");

        Assert.True(PopupOf(search).IsOpen);
        Assert.Empty(Rows(search));
        var line = ControlHarness.Descendants(search).OfType<TextBlock>().Single(t => t.Text == ShellStrings.SearchNoResults);
        Assert.True(line.IsVisible);

        Press(window, PhysicalKey.Enter);
        Assert.Empty(chosen);
    }

    [AvaloniaFact]
    public void ActiveRowIsScrolledIntoViewWhenNavigatingWithTheArrowKeys()
    {
        var commands = Enumerable.Range(1, 15)
            .Select(i => new CommandDefinition($"item{i}", $"Item {i:00}", "Raffica.Icon.Plus", $"I{i:00}"))
            .ToList();
        var ribbon = new RibbonDefinition([new RibbonTabDefinition("Home", "H", [new RibbonGroupDefinition("All", "1", commands)])]);
        var search = new SearchField { Source = ribbon, Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = ControlHarness.Show(search, ThemeMode.Light);
        Type(window, search, "item");
        var scroll = ControlHarness.Part<ScrollViewer>(search, "PART_ResultsScroll");
        Assert.Equal(15, Rows(search).Count);

        void AssertActiveVisible()
        {
            var row = Rows(search).Single(r => r.IsActive);
            var top = row.TranslatePoint(default, scroll)!.Value.Y;
            Assert.True(top >= -0.5 && top + row.Bounds.Height <= scroll.Viewport.Height + 0.5,
                $"active row {row.Name} at {top} is outside the viewport of {scroll.Viewport.Height}");
        }

        for (var i = 0; i < 12; i++)
        {
            Press(window, PhysicalKey.ArrowDown);
            AssertActiveVisible();
        }

        Assert.True(scroll.Offset.Y > 0);
        for (var i = 0; i < 12; i++)
        {
            Press(window, PhysicalKey.ArrowUp);
            AssertActiveVisible();
        }

        Assert.Equal(0, scroll.Offset.Y, 0.5);
    }

    [AvaloniaFact]
    public void ClearingTheTextClosesTheResults()
    {
        var (window, search, _) = Show();
        Type(window, search, "bo");
        Assert.True(PopupOf(search).IsOpen);

        Press(window, PhysicalKey.Backspace);
        Press(window, PhysicalKey.Backspace);

        Assert.False(PopupOf(search).IsOpen);
    }

    [AvaloniaFact]
    public void AnExtraResultWithTheNameOfACommandIsNotListedTwice()
    {
        // The command row is the one to choose; an extra entry of the same name would only repeat it (and its heading with it).
        var (window, search, _) = ShowWithEntries(_ =>
        [
            new SearchEntry("App", "bookmark", () => { }),
            new SearchEntry("Pages", "Page 3", () => { }),
        ]);

        Type(window, search, "bo");

        Assert.Equal(1, Rows(search).Count(r => string.Equals(r.Label, "Bookmark", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(["Pages"], Headings(search).Select(h => h.Text));
        Assert.Contains(Rows(search), r => r.Label == "Page 3");
    }

    [AvaloniaFact]
    public void ACommandWithoutAShortcutShowsItsDescriptionOnTheRight()
    {
        var tab = new RibbonTabDefinition("T", "T",
        [
            new RibbonGroupDefinition("G", "1",
            [
                new CommandDefinition("a.undo", "Undo", "Raffica.Icon.Undo", "11", Shortcut: "Ctrl+Z", Description: "Undo the last change"),
                new CommandDefinition("b.undo", "Undo", "Raffica.Icon.Undo", "12", Description: "Undo the last page change"),
            ]),
        ]);
        var search = new SearchField { Source = new RibbonDefinition([tab]), Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = ControlHarness.Show(search, ThemeMode.Light);
        Type(window, search, "undo");

        var rows = Rows(search);
        Assert.Equal(2, rows.Count);
        var texts = rows.Select(r => ControlHarness.Descendants(r).OfType<TextBlock>().Select(t => t.Text).ToList()).ToList();
        Assert.Contains(OperatingSystem.IsMacOS() ? "⌃Z" : "Ctrl+Z", texts[0]);
        Assert.DoesNotContain("Undo the last change", texts[0]);
        Assert.Contains("Undo the last page change", texts[1]);
    }

    [AvaloniaFact]
    public void AVeryLongDescriptionNeverMakesTheListWiderThanTheWindowAndNeverCutsTheName()
    {
        // Found by the live pass: the list is a popup of its own and its width followed the longest description, so in a 1024 px window it was 1400 px wide and stuck out of the window.
        var description = string.Join(' ', Enumerable.Repeat("Sets the paper size of this section, or of the whole document when it has one section.", 6));
        var tab = new RibbonTabDefinition("T", "T",
        [
            new RibbonGroupDefinition("G", "1",
            [
                new CommandDefinition("a.page", "Page size", "Raffica.Icon.Undo", "11", Description: description),
            ]),
        ]);
        var search = new SearchField { Source = new RibbonDefinition([tab]), Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = ControlHarness.Show(search, ThemeMode.Light);
        Type(window, search, "page");

        var results = ControlHarness.Descendants(search).OfType<Border>().Single(b => b.Name == "PART_Results");
        Assert.True(results.Bounds.Width <= window.ClientSize.Width + 0.5, $"the list is {results.Bounds.Width} px wide in a window of {window.ClientSize.Width} px");

        // The name has the room it needs; the description is the part that is trimmed.
        var row = Assert.Single(Rows(search));
        var name = ControlHarness.Descendants(row).OfType<TextBlock>().First(t => t.Text == "Page size");
        var probe = new TextBlock { Text = name.Text, FontFamily = name.FontFamily, FontSize = name.FontSize, FontWeight = name.FontWeight };
        probe.Measure(Size.Infinity);
        Assert.True(name.Bounds.Width + 0.5 >= probe.DesiredSize.Width, $"the name is cut: {name.Bounds.Width} px for {probe.DesiredSize.Width} px of text");
    }

    private static (SearchField Search, Window Window, IReadOnlyList<SearchResultRow> Rows, Point Centre) ListOverARestingPointer(TimeSpan settle)
    {
        var tab = new RibbonTabDefinition("T", "T",
        [
            new RibbonGroupDefinition("G", "1",
            [
                new CommandDefinition("a.size", "Page size", "Raffica.Icon.Undo", "11"),
                new CommandDefinition("a.setup", "Page setup", "Raffica.Icon.Undo", "12"),
            ]),
        ]);
        var search = new SearchField { Source = new RibbonDefinition([tab]), Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, PointerSettleTime = settle };
        var window = ControlHarness.Show(search, ThemeMode.Light);
        Type(window, search, "page");
        var rows = Rows(search);
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].IsActive);
        var centre = rows[1].TranslatePoint(new Point(rows[1].Bounds.Width / 2, rows[1].Bounds.Height / 2), window)!.Value;
        return (search, window, rows, centre);
    }

    [AvaloniaFact]
    public void APointerThatRestsOverTheListDoesNotTakeTheActiveRowButOneThatTravelsDoes()
    {
        // Found by the hosted live pass on macOS: the list opened under a pointer that rested, the row under it became active, and Enter ran "Remove table of contents" instead of the first row,
        // "Table of contents". A pointer that rests is reported as entered and moved; only a distance from the rest place counts, a rounding of one or two DIPs between those events does not.
        var (_, window, rows, centre) = ListOverARestingPointer(TimeSpan.Zero);

        window.MouseMove(centre);
        ControlHarness.Settle(window);
        Assert.True(rows[0].IsActive, "the pointer came to lie over the second row without moving there, and the second row took the place");

        window.MouseMove(new Point(centre.X + 1, centre.Y));
        window.MouseMove(new Point(centre.X + 2, centre.Y - 1));
        window.MouseMove(new Point(centre.X + 1, centre.Y + 2));
        ControlHarness.Settle(window);
        Assert.True(rows[0].IsActive, "a jitter of one or two DIPs took the place of the first row");
        Assert.False(rows[1].IsActive);

        window.MouseMove(new Point(centre.X + SearchField.PointerTravel + 1, centre.Y));
        ControlHarness.Settle(window);
        Assert.True(rows[1].IsActive, "the pointer travelled over the second row and it did not take the place");
    }

    [AvaloniaFact]
    public void NoPointerMoveInTheSettleTimeAfterTheListWasBuiltTakesTheActiveRow()
    {
        var (_, window, rows, centre) = ListOverARestingPointer(TimeSpan.FromMinutes(5));

        window.MouseMove(centre);
        window.MouseMove(new Point(centre.X + 40, centre.Y));
        ControlHarness.Settle(window);
        Assert.True(rows[0].IsActive, "a move inside the settle time took the place of the first row");
        Assert.False(rows[1].IsActive);
    }

    [AvaloniaFact]
    public void TheFirstRowIsActiveAgainWhenTheListIsBuiltAgainAndTheArrowKeysStillMoveIt()
    {
        var (search, window, rows, centre) = ListOverARestingPointer(TimeSpan.Zero);
        window.MouseMove(centre);
        window.MouseMove(new Point(centre.X + 10, centre.Y));
        ControlHarness.Settle(window);
        Assert.True(rows[1].IsActive);

        Type(window, search, "page s");
        rows = Rows(search);
        Assert.True(rows[0].IsActive, "a list built again does not start on its first row");

        Press(window, PhysicalKey.ArrowDown);
        Assert.True(Rows(search)[1].IsActive, "an arrow key does not move the active row");
    }

    [AvaloniaFact]
    public void TheListIsNeverWiderThanTheDistanceFromTheWindowsLeftEdgeToTheFieldsRightEdge()
    {
        // Found by the hosted live pass on Linux: at 1024 px the list was as wide as the window and right-aligned to a field that lies far from the window's left edge, so it would have started
        // left of the window; the platform flipped it to the field's left edge and it stuck out of the window by 500 px.
        var description = string.Join(' ', Enumerable.Repeat("Sets the paper size of this section, or of the whole document when it has one section.", 6));
        var tab = new RibbonTabDefinition("T", "T",
        [
            new RibbonGroupDefinition("G", "1",
            [
                new CommandDefinition("a.page", "Page size", "Raffica.Icon.Undo", "11", Description: description),
            ]),
        ]);
        var search = new SearchField { Source = new RibbonDefinition([tab]), Width = 300, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = ControlHarness.Show(search, ThemeMode.Light);
        Type(window, search, "page");

        var results = ControlHarness.Descendants(search).OfType<Border>().Single(b => b.Name == "PART_Results");
        var fieldRight = search.TranslatePoint(new Point(search.Bounds.Width, 0), window)!.Value.X;
        Assert.True(results.MaxWidth <= fieldRight + 0.5, $"the list may be {results.MaxWidth} px wide, the field's right edge is {fieldRight} px from the window's left edge");
    }
}
