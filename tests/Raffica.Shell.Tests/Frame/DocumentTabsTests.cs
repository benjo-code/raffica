using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The document chips of the title bar (B1 spec 5, item 1, author's call 5): the current chip as a small sheet, the unsaved dot, one tab stop per chip and the context menu.</summary>
public sealed class DocumentTabsTests
{
    private static readonly string[] CaptionNames = ["PART_CaptionMinimize", "PART_CaptionMaximize", "PART_CaptionClose"];

    internal static (Window Window, DocumentTabs Tabs) Show(IEnumerable<DocumentTab> items, ThemeMode mode = ThemeMode.Light, double width = 1000)
    {
        var tabs = new DocumentTabs { Height = 36, VerticalAlignment = VerticalAlignment.Top };
        foreach (var item in items)
        {
            tabs.Items.Add(item);
        }

        var window = ControlHarness.Show(tabs, mode);
        window.Width = width;
        ControlHarness.Settle(window);
        return (window, tabs);
    }

    internal static IEnumerable<DocumentTabItem> Views(Control root) => ControlHarness.Descendants(root).OfType<DocumentTabItem>();

    internal static DocumentTabItem ViewOf(DocumentTabs tabs, DocumentTab tab) => Views(tabs).First(v => v.Model == tab);

    internal static Point Centre(Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    internal static void Click(Window window, Control control)
    {
        var centre = Centre(window, control);
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        ControlHarness.Settle(window);
    }

    internal static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        ControlHarness.Settle(window);
    }

    private static Button Close(DocumentTabItem view) => ControlHarness.Part<Button>(view, "PART_Close");

    private static Shape Dot(DocumentTabItem view) => ControlHarness.Part<Shape>(view, "PART_DirtyMark");

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheCurrentChipIsASheetAndTheOthersAreTextOnTheBoard(ThemeMode mode)
    {
        var first = new DocumentTab("Report.docx");
        var second = new DocumentTab("Notes.docx");
        var (window, tabs) = Show([first, second], mode);
        tabs.Selected = first;
        ControlHarness.Settle(window);

        var current = ViewOf(tabs, first);
        var other = ViewOf(tabs, second);
        var currentTitle = ControlHarness.Part<MiddleTrimTextBlock>(current, "PART_Title");
        var otherTitle = ControlHarness.Part<MiddleTrimTextBlock>(other, "PART_Title");

        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", current.Background, "current fill");
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", current.BorderBrush, "current edge");
        Assert.Equal(new Thickness(1), current.BorderThickness);
        Assert.Equal(FontWeight.SemiBold, TextElement.GetFontWeight(currentTitle));
        Assert.Equal(14, TextElement.GetFontSize(currentTitle));
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", TextElement.GetForeground(currentTitle), "current text");

        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(other.Background));
        Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(other.BorderBrush));
        Assert.Equal(FontWeight.Normal, TextElement.GetFontWeight(otherTitle));
        Assert.Equal(14, TextElement.GetFontSize(otherTitle));
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", TextElement.GetForeground(otherTitle), "other text");

        // Under the pointer a chip that is not current takes the board's hover.
        window.MouseMove(Centre(window, other));
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.Surface.DeskHover", other.Background, "hover fill");
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", TextElement.GetForeground(otherTitle), "hover text");
    }

    [AvaloniaFact]
    public void ChipsAre26HighAndBetween120And232Wide()
    {
        const string longTitle = "Quarterly-planning-for-the-regional-offices-FINAL-reviewed-v12.docx";
        var (_, tabs) = Show([new DocumentTab("A.docx"), new DocumentTab(longTitle), new DocumentTab("Minutes.docx")]);

        Assert.All(Views(tabs), v =>
        {
            Assert.Equal(26, v.Bounds.Height, 0.01);
            Assert.InRange(v.Bounds.Width, 120 - 0.01, 232 + 0.01);
        });
        Assert.Equal(120, Views(tabs).First().Bounds.Width, 0.01);
        Assert.Equal(232, Views(tabs).ElementAt(1).Bounds.Width, 0.01);
    }

    [AvaloniaFact]
    public void NoChipIsCurrentWhenNothingIsSelected()
    {
        var first = new DocumentTab("Report.docx");
        var (window, tabs) = Show([first, new DocumentTab("Notes.docx")]);
        tabs.Selected = first;
        ControlHarness.Settle(window);

        tabs.Selected = null;
        ControlHarness.Settle(window);

        Assert.Equal(2, tabs.Items.Count);
        Assert.All(Views(tabs), v =>
        {
            Assert.False(v.IsSelected);
            Assert.True(v.IsVisible);
            Assert.Equal(Colors.Transparent, ControlHarness.ColorOf(v.Background));
        });
    }

    [AvaloniaFact]
    public void ADirtyChipShowsTheDotUntilHoveredOrFocused()
    {
        // A title whose chip is wider than the minimum and narrower than the maximum, so a change of the slot would show in the width.
        var tab = new DocumentTab("Annual report 2026.docx");
        var other = new DocumentTab("Notes.docx");
        var (window, tabs) = Show([tab, other]);
        tabs.Selected = other;
        ControlHarness.Settle(window);
        var view = ViewOf(tabs, tab);
        var plus = ControlHarness.Part<Button>(tabs, "PART_New");
        var widthClean = view.Bounds.Width;
        var plusClean = plus.Bounds.X;
        Assert.InRange(widthClean, 120.5, 231.5);

        void AssertSameWidth(string state)
        {
            Assert.True(Math.Abs(widthClean - view.Bounds.Width) < 0.01, $"{state}: the chip is {view.Bounds.Width} wide, {widthClean} when clean");
            Assert.True(Math.Abs(plusClean - plus.Bounds.X) < 0.01, $"{state}: '+' moved from {plusClean} to {plus.Bounds.X}");
        }

        // A clean chip shows its close button and no dot.
        Assert.True(Close(view).IsEffectivelyVisible);
        Assert.False(Dot(view).IsEffectivelyVisible);

        tab.IsDirty = true;
        ControlHarness.Settle(window);

        // At rest the 7 px dot stands where the close button is, and the chip keeps its width.
        var dot = Dot(view);
        Assert.True(dot.IsEffectivelyVisible);
        Assert.False(Close(view).IsEffectivelyVisible);
        Assert.Equal(7, dot.Bounds.Width, 0.01);
        Assert.Equal(7, dot.Bounds.Height, 0.01);
        AssertSameWidth("dirty at rest");
        ControlHarness.AssertToken("Raffica.Brush.Text.Secondary", dot.Fill, "dot");

        // The hidden close button is not in the automation tree and cannot be clicked.
        var peer = ControlAutomationPeer.CreatePeerForElement(view);
        Assert.DoesNotContain(peer.GetChildren(), p => p.GetName() == ShellStrings.CloseDocument);

        // Under the pointer the close button replaces it.
        window.MouseMove(Centre(window, view));
        ControlHarness.Settle(window);
        Assert.True(Close(view).IsEffectivelyVisible);
        Assert.False(Dot(view).IsEffectivelyVisible);
        AssertSameWidth("dirty under the pointer");

        window.MouseMove(new Point(window.Width - 2, 2));
        ControlHarness.Settle(window);
        Assert.True(Dot(view).IsEffectivelyVisible);
        Assert.False(Close(view).IsEffectivelyVisible);
        AssertSameWidth("dirty after the pointer left");

        // With the keyboard focus on the chip the close button shows too.
        ControlHarness.KeyboardFocus(window, view);
        Assert.True(Close(view).IsEffectivelyVisible);
        Assert.False(Dot(view).IsEffectivelyVisible);
        AssertSameWidth("dirty with the keyboard focus");

        ControlHarness.KeyboardFocus(window, ViewOf(tabs, other));
        Assert.True(Dot(view).IsEffectivelyVisible);

        tab.IsDirty = false;
        ControlHarness.Settle(window);
        Assert.False(Dot(view).IsEffectivelyVisible);
        Assert.True(Close(view).IsEffectivelyVisible);
        AssertSameWidth("clean again");
    }

    [AvaloniaFact]
    public void AChipIsOneTabStop()
    {
        var bar = new TitleBar { VerticalAlignment = VerticalAlignment.Top };
        TitleBarPlaces.Fill(bar, ["Annual report.docx", "Minutes.docx", "Letter.docx"]);
        var window = ControlHarness.Show(bar, ThemeMode.Light);
        window.Width = 1200;
        ControlHarness.Settle(window);
        var chips = Views(bar.Tabs).ToList();
        var redo = bar.QuickAccess.Children.OfType<Button>().Last();
        ControlHarness.KeyboardFocus(window, redo);

        Press(window, PhysicalKey.Tab);
        Assert.Same(chips[0], window.FocusManager!.GetFocusedElement());

        Press(window, PhysicalKey.Tab);
        Assert.Same(chips[1], window.FocusManager!.GetFocusedElement());

        Press(window, PhysicalKey.Tab);
        Assert.Same(chips[2], window.FocusManager!.GetFocusedElement());

        Assert.All(chips, c => Assert.False(Close(c).IsTabStop));
    }

    [AvaloniaFact]
    public void DeleteClosesTheFocusedChip()
    {
        var first = new DocumentTab("One.docx");
        var second = new DocumentTab("Two.docx");
        var (window, tabs) = Show([first, second]);
        tabs.Selected = first;
        var requested = new List<DocumentTab>();
        tabs.CloseRequested += requested.Add;

        ControlHarness.KeyboardFocus(window, ViewOf(tabs, second));
        Press(window, PhysicalKey.Delete);
        Assert.Equal([second], requested);

        // Ctrl+W on a focused chip closes that chip, not the current one.
        Press(window, PhysicalKey.W, RawInputModifiers.Control);
        Assert.Equal([second, second], requested);
        Assert.Equal(2, tabs.Items.Count); // the app decides; the control only asks
    }

    [AvaloniaFact]
    public void TheContextMenuMovesAndCloses()
    {
        var first = new DocumentTab("One.docx");
        var second = new DocumentTab("Two.docx");
        var third = new DocumentTab("Three.docx");
        var (window, tabs) = Show([first, second, third]);
        tabs.Selected = first;
        ControlHarness.Settle(window);
        var moves = new List<(DocumentTab Tab, int Index)>();
        var closes = new List<DocumentTab>();
        tabs.MoveRequested += (tab, index) => moves.Add((tab, index));
        tabs.CloseRequested += closes.Add;

        // Nothing of the menu exists before it is first asked for.
        Assert.Null(tabs.ChipMenu);

        ControlHarness.KeyboardFocus(window, ViewOf(tabs, first));
        Press(window, PhysicalKey.F10, RawInputModifiers.Shift);
        var menu = Assert.IsType<ContextMenu>(tabs.ChipMenu);
        Assert.True(menu.IsOpen);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal([ShellStrings.ChipClose, ShellStrings.ChipMoveLeft, ShellStrings.ChipMoveRight], items.Select(i => (string)i.Header!));
        Assert.True(items[0].IsEnabled);
        Assert.False(items[1].IsEnabled);
        Assert.True(items[2].IsEnabled);

        items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ControlHarness.Settle(window);
        Assert.Equal([(first, 1)], moves);

        // The app moves the document; the chip follows and keeps the keyboard focus.
        menu.Close();
        ControlHarness.KeyboardFocus(window, ViewOf(tabs, first));
        tabs.Items.Move(0, 1);
        ControlHarness.Settle(window);
        Assert.Same(ViewOf(tabs, first), window.FocusManager!.GetFocusedElement());
        Assert.Equal([second, first, third], Views(tabs).Select(v => v.Model));

        // The Menu key opens it on the last chip: Move right is disabled there, Move left moves it one place to the left, Close asks to close it.
        ControlHarness.KeyboardFocus(window, ViewOf(tabs, third));
        window.KeyPress(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        window.KeyRelease(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        ControlHarness.Settle(window);
        Assert.True(menu.IsOpen);
        items = menu.Items.OfType<MenuItem>().ToList();
        Assert.True(items[1].IsEnabled);
        Assert.False(items[2].IsEnabled);
        items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ControlHarness.Settle(window);
        Assert.Equal([(first, 1), (third, 1)], moves);
        Assert.Equal([third], closes);
        menu.Close();
        ControlHarness.Settle(window);
    }

    [AvaloniaFact]
    public void AMenuOpenedFromTheKeyboardStandsBelowTheChipAndARightClickOneAtThePointer()
    {
        var first = new DocumentTab("One.docx");
        var second = new DocumentTab("Two.docx");
        var (window, tabs) = Show([first, second]);
        window.Height = 400;
        tabs.Selected = first;
        ControlHarness.Settle(window);
        var chip = ViewOf(tabs, second);

        // The mouse rests far from the chip: a menu opened by a key must not follow it.
        window.MouseMove(new Point(700, 300));
        ControlHarness.KeyboardFocus(window, chip);
        Press(window, PhysicalKey.F10, RawInputModifiers.Shift);
        var menu = Assert.IsType<ContextMenu>(tabs.ChipMenu);
        Assert.True(menu.IsOpen);
        Assert.Equal(PlacementMode.BottomEdgeAlignedLeft, menu.Placement);
        Assert.Same(chip, menu.PlacementTarget);
        AssertBelow(chip, menu);
        menu.Close();
        ControlHarness.Settle(window);

        // The Menu key the same way.
        window.KeyPress(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        window.KeyRelease(Key.Apps, RawInputModifiers.None, PhysicalKey.ContextMenu, null);
        ControlHarness.Settle(window);
        Assert.True(menu.IsOpen);
        Assert.Equal(PlacementMode.BottomEdgeAlignedLeft, menu.Placement);
        AssertBelow(chip, menu);
        menu.Close();
        ControlHarness.Settle(window);

        // A right click opens it where the pointer is.
        var at = Centre(window, ViewOf(tabs, first));
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        ControlHarness.Settle(window);
        Assert.True(menu.IsOpen);
        Assert.Equal(PlacementMode.Pointer, menu.Placement);
        menu.Close();
        ControlHarness.Settle(window);

        static void AssertBelow(Control chip, ContextMenu menu)
        {
            Assert.NotNull(TopLevel.GetTopLevel(menu));
            var menuTopLeft = menu.PointToScreen(default);
            var chipBottomLeft = chip.PointToScreen(new Point(0, chip.Bounds.Height));
            Assert.InRange(menuTopLeft.X, chipBottomLeft.X - 1, chipBottomLeft.X + 1);
            Assert.InRange(menuTopLeft.Y, chipBottomLeft.Y, chipBottomLeft.Y + 8);
        }
    }

    [AvaloniaTheory]
    [InlineData("en", "Report.docx, unsaved changes")]
    [InlineData("de", "Report.docx, ungespeicherte Änderungen")]
    public void DirtyMarkIsInTheAutomationName(string language, string expected)
    {
        var previous = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = System.Globalization.CultureInfo.GetCultureInfo(language);
            var tab = new DocumentTab("Report.docx");
            var (window, tabs) = Show([tab]);
            var view = Views(tabs).Single();
            Assert.Equal("Report.docx", AutomationProperties.GetName(view));

            tab.IsDirty = true;
            ControlHarness.Settle(window);

            // The mark continues the name in lower case, in both languages (the plan's "<title>, unsaved changes").
            Assert.Equal(expected, AutomationProperties.GetName(view));

            tab.IsDirty = false;
            Assert.Equal("Report.docx", AutomationProperties.GetName(view));
        }
        finally
        {
            ShellStrings.Culture = previous;
        }
    }

    [AvaloniaFact]
    public void ClosedTabItemIsNotKeptAliveByItsModel()
    {
        var kept = new DocumentTab("Kept.docx");
        var closed = new DocumentTab("Closed.docx");
        var (window, tabs) = Show([kept, closed]);
        var view = ViewOf(tabs, closed);

        tabs.Items.Remove(closed);
        ControlHarness.Settle(window);
        closed.IsDirty = true;

        // The detached item no longer listens to its model.
        Assert.Equal("Closed.docx", AutomationProperties.GetName(view));

        // Re-adding the tab shows its current state again.
        tabs.Items.Add(closed);
        ControlHarness.Settle(window);
        var again = ViewOf(tabs, closed);
        Assert.Equal("Closed.docx, unsaved changes", AutomationProperties.GetName(again));
        closed.IsDirty = false;
        Assert.Equal("Closed.docx", AutomationProperties.GetName(again));
    }

    [AvaloniaFact]
    public void SelectedTabIsExposedToAutomation()
    {
        var first = new DocumentTab("Report.docx");
        var second = new DocumentTab("Notes.docx");
        var (window, tabs) = Show([first, second]);
        tabs.Selected = first;
        ControlHarness.Settle(window);

        var firstPeer = ControlAutomationPeer.CreatePeerForElement(ViewOf(tabs, first));
        var secondPeer = ControlAutomationPeer.CreatePeerForElement(ViewOf(tabs, second));
        Assert.Equal(AutomationControlType.TabItem, firstPeer.GetAutomationControlType());
        var firstItem = Assert.IsAssignableFrom<ISelectionItemProvider>(firstPeer);
        var secondItem = Assert.IsAssignableFrom<ISelectionItemProvider>(secondPeer);
        Assert.True(firstItem.IsSelected);
        Assert.False(secondItem.IsSelected);

        secondItem.Select();
        ControlHarness.Settle(window);

        Assert.Same(second, tabs.Selected);
        Assert.False(firstItem.IsSelected);
        Assert.True(secondItem.IsSelected);
    }

    [AvaloniaFact]
    public void TabsKeepReferenceEqualityEvenWhenDirty()
    {
        var a = new DocumentTab("Same.docx") { IsDirty = true };
        var b = new DocumentTab("Same.docx") { IsDirty = true };
        Assert.NotEqual(a, b);
        Assert.Equal(a, a);
        Assert.NotEqual(a.GetHashCode(), b.GetHashCode());
        var raised = new List<string?>();
        a.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        a.IsDirty = false;
        a.IsDirty = false;
        Assert.Equal([nameof(DocumentTab.IsDirty)], raised);
    }

    [AvaloniaFact]
    public void TitleAndPathChangesRaisePropertyChangedAndTheTabItemFollows()
    {
        var tab = new DocumentTab("Old.docx", "/docs/Old.docx");
        var raised = new List<string?>();
        tab.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var (window, tabs) = Show([tab]);
        var view = Views(tabs).Single();
        Assert.Equal("Old.docx", ControlHarness.Part<MiddleTrimTextBlock>(view, "PART_Title").Text);
        Assert.Equal("/docs/Old.docx", ToolTip.GetTip(view));

        tab.Title = "New.docx";
        tab.Path = "/docs/New.docx";
        tab.Title = "New.docx";
        tab.Path = "/docs/New.docx";
        ControlHarness.Settle(window);

        // Setting the same value again raises nothing.
        Assert.Equal([nameof(DocumentTab.Title), nameof(DocumentTab.Path)], raised);
        Assert.Equal("New.docx", ControlHarness.Part<MiddleTrimTextBlock>(view, "PART_Title").Text);
        Assert.Equal("/docs/New.docx", ToolTip.GetTip(view));

        // Without a path the tooltip is the title.
        tab.Path = null;
        ControlHarness.Settle(window);
        Assert.Equal("New.docx", ToolTip.GetTip(view));
    }

    [AvaloniaFact]
    public void CloseButtonIs24By24NamedAndNoTabStop()
    {
        var (_, tabs) = Show([new DocumentTab("Report.docx")]);
        var close = Close(Views(tabs).Single());

        Assert.Equal(24, close.Bounds.Width, 0.01);
        Assert.Equal(24, close.Bounds.Height, 0.01);
        Assert.Equal(ShellStrings.CloseDocument, AutomationProperties.GetName(close));
        Assert.False(close.IsTabStop);
        Assert.NotEmpty(ControlHarness.Descendants(close).OfType<StrokeIcon>());
    }

    [AvaloniaFact]
    public void LongTitleIsTrimmedInTheMiddleAndAChipIsAtMost232()
    {
        const string title = "Quarterly-planning-for-the-regional-offices-FINAL-reviewed-v12.docx";
        var (_, tabs) = Show([new DocumentTab(title), new DocumentTab("A.docx")]);
        var view = Views(tabs).First();
        var text = ControlHarness.Part<MiddleTrimTextBlock>(view, "PART_Title");

        Assert.Equal(232, view.Bounds.Width, 0.01);
        Assert.NotEqual(title, text.DisplayText);
        Assert.Contains('…', text.DisplayText);
        Assert.StartsWith("Quar", text.DisplayText);
        Assert.EndsWith("12.docx", text.DisplayText);
        Assert.True(text.Bounds.Width <= 232 - 24 - 10, "the title must leave room for the close button");

        var shortView = Views(tabs).Last();
        Assert.Equal(120, shortView.Bounds.Width, 0.01);
        Assert.Equal("A.docx", ControlHarness.Part<MiddleTrimTextBlock>(shortView, "PART_Title").DisplayText);
    }

    [AvaloniaFact]
    public void PlusIsAlwaysVisible()
    {
        var (_, empty) = Show([]);
        var plus = ControlHarness.Part<Button>(empty, "PART_New");
        Assert.True(plus.IsVisible);
        Assert.Equal(ShellStrings.NewDocument, AutomationProperties.GetName(plus));
        Assert.Equal(28, plus.Bounds.Width, 0.01);
        Assert.Equal(28, plus.Bounds.Height, 0.01);

        // With no document there is nothing to list.
        Assert.False(ControlHarness.Part<Button>(empty, "PART_AllTabs").IsVisible);

        var (window, many) = Show(Enumerable.Range(0, 40).Select(i => new DocumentTab($"Document number {i}.docx")), width: 600);
        var plus2 = ControlHarness.Part<Button>(many, "PART_New");
        var right = plus2.TranslatePoint(new Point(plus2.Bounds.Width, 0), window)!.Value.X;
        Assert.True(plus2.IsEffectivelyVisible);
        Assert.True(right <= 600.01, $"the plus button ends at {right}");
    }

    [AvaloniaFact]
    public void ThirtyTabsKeepPlusSearchAndCaptionButtonsInPlace()
    {
        var bar = new TitleBar { ShowCaptionButtons = true };
        bar.Search.Source = SampleRibbon.Create();
        for (var i = 0; i < 30; i++)
        {
            bar.Tabs.Items.Add(new DocumentTab($"Very long document name number {i} for the annual report.docx"));
        }

        var window = ControlHarness.Show(bar, ThemeMode.Light);
        window.Width = 1440;
        ControlHarness.Settle(window);

        var plus = ControlHarness.Part<Button>(bar.Tabs, "PART_New");
        var all = ControlHarness.Part<Button>(bar.Tabs, "PART_AllTabs");
        var buttons = CaptionNames.Select(n => ControlHarness.Part<Button>(bar, n)).ToList();

        double Left(Control c) => c.TranslatePoint(default, window)!.Value.X;
        double Right(Control c) => Left(c) + c.Bounds.Width;

        Assert.True(Right(all) <= Left(bar.Search) + 0.01, "the list button ends before the search field");
        Assert.True(Right(plus) <= Left(all) + 0.01, "plus stands before the list button");
        Assert.InRange(bar.Search.Bounds.Width, TitleBarMetrics.SearchMin - 0.01, TitleBarMetrics.SearchMax + 0.01);
        Assert.Equal(26, bar.Search.Bounds.Height, 0.01);
        Assert.True(Right(bar.Search) <= Left(buttons[0]) + 0.01, "search ends before the caption buttons");
        foreach (var button in buttons)
        {
            Assert.Equal(46, button.Bounds.Width, 0.01);
            Assert.Equal(36, button.Bounds.Height, 0.01);
        }

        Assert.Equal(1440, Right(buttons[2]), 0.01);

        // The chips shrink to the minimum of 120 and the rest go into the list instead of pushing anything out.
        var shown = Views(bar.Tabs).Where(v => v.IsVisible).ToList();
        Assert.InRange(shown.Count, 1, 29);
        Assert.All(shown, v => Assert.True(v.Bounds.Width >= 120 - 0.01));
        Assert.True(all.IsEffectivelyVisible);
        Assert.True(Right(shown[^1]) <= Left(plus) + 0.01);
    }

    [AvaloniaFact]
    public void TheListButtonComesLastAfterPlusOnScreenAndInTheTabOrder()
    {
        // B1 spec 5.1, item 2: '"+" opens a new document; a list at the end holds what does not fit.'
        var bar = new TitleBar { VerticalAlignment = VerticalAlignment.Top };
        bar.Search.Source = SampleRibbon.Create();
        TitleBarPlaces.Fill(bar, ["Annual report.docx", "Minutes.docx"]);
        var window = ControlHarness.Show(bar, ThemeMode.Light);
        window.Width = 1200;
        ControlHarness.Settle(window);
        var chips = Views(bar.Tabs).ToList();
        var plus = ControlHarness.Part<Button>(bar.Tabs, "PART_New");
        var all = ControlHarness.Part<Button>(bar.Tabs, "PART_AllTabs");

        double Left(Control c) => c.TranslatePoint(default, window)!.Value.X;
        double Right(Control c) => Left(c) + c.Bounds.Width;

        Assert.True(all.IsEffectivelyVisible);
        Assert.Equal(Right(chips[^1]), Left(plus), 0.01);
        Assert.Equal(Right(plus), Left(all), 0.01);
        Assert.True(Right(all) <= Left(bar.Search) + 0.01, "the list button ends before the search field");

        // The keyboard meets them in the same order: chip, chip, "+", the list, then the search field.
        ControlHarness.KeyboardFocus(window, chips[0]);
        Press(window, PhysicalKey.Tab);
        Assert.Same(chips[1], window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.Tab);
        Assert.Same(plus, window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.Tab);
        Assert.Same(all, window.FocusManager!.GetFocusedElement());
        Press(window, PhysicalKey.Tab);
        Assert.True(window.FocusManager!.GetFocusedElement() is Visual focused && (ReferenceEquals(focused, bar.Search) || bar.Search.IsVisualAncestorOf(focused)), "the search field follows the list button");
    }

    [AvaloniaFact]
    public void CloseRaisesCloseRequested()
    {
        var first = new DocumentTab("One.docx");
        var second = new DocumentTab("Two.docx");
        var (window, tabs) = Show([first, second]);
        var requested = new List<DocumentTab>();
        tabs.CloseRequested += requested.Add;

        Click(window, Close(ViewOf(tabs, second)));

        Assert.Equal([second], requested);
        Assert.Equal(2, tabs.Items.Count); // the app decides; the control only asks
    }

    [AvaloniaFact]
    public void ADirtyChipCanBeClosedWithTheButtonThatReplacesTheDot()
    {
        var tab = new DocumentTab("One.docx") { IsDirty = true };
        var (window, tabs) = Show([tab, new DocumentTab("Two.docx")]);
        var requested = new List<DocumentTab>();
        tabs.CloseRequested += requested.Add;
        var view = ViewOf(tabs, tab);
        Assert.True(Dot(view).IsEffectivelyVisible);

        // The pointer reaches the place of the dot, the close button appears there and takes the click.
        var place = Centre(window, Dot(view));
        window.MouseMove(place);
        ControlHarness.Settle(window);
        window.MouseDown(place, MouseButton.Left);
        window.MouseUp(place, MouseButton.Left);
        ControlHarness.Settle(window);

        Assert.Equal([tab], requested);
    }

    [AvaloniaFact]
    public void ClickingATabSelectsItAndPlusRaisesNewRequested()
    {
        var first = new DocumentTab("One.docx");
        var second = new DocumentTab("Two.docx");
        var (window, tabs) = Show([first, second]);
        var created = 0;
        tabs.NewRequested += () => created++;

        Click(window, ViewOf(tabs, second));
        Assert.Same(second, tabs.Selected);

        Click(window, ControlHarness.Part<Button>(tabs, "PART_New"));
        Assert.Equal(1, created);
    }

    [AvaloniaFact]
    public void AddingATabKeepsTheKeyboardFocus()
    {
        var first = new DocumentTab("One.docx");
        var (window, tabs) = Show([first, new DocumentTab("Two.docx")]);
        var chip = ViewOf(tabs, first);
        ControlHarness.KeyboardFocus(window, chip);
        Assert.True(chip.IsFocused);

        tabs.Items.Add(new DocumentTab("Three.docx"));
        ControlHarness.Settle(window);

        Assert.True(chip.IsFocused);
        Assert.Same(chip, window.FocusManager!.GetFocusedElement());
    }

    [AvaloniaFact]
    public void RemovingTheSelectedTabSelectsANeighbour()
    {
        var a = new DocumentTab("A");
        var b = new DocumentTab("B");
        var c = new DocumentTab("C");
        var (_, tabs) = Show([a, b, c]);
        tabs.Selected = b;

        tabs.Items.Remove(b);

        Assert.Same(c, tabs.Selected);
        Assert.Equal(2, Views(tabs).Count());
    }

    [AvaloniaFact]
    public void ChipsHaveTheControlRadiusAndNoShadow()
    {
        var (window, tabs) = Show([new DocumentTab("One.docx"), new DocumentTab("Two.docx")]);
        tabs.Selected = tabs.Items[0];
        ControlHarness.Settle(window);

        Assert.All(Views(tabs), v => Assert.Equal(new CornerRadius(3), v.CornerRadius));
        Assert.All(Views(tabs), v => Assert.False(ControlHarness.HasShadow(v)));
    }

    [AvaloniaFact]
    public void TheNewButtonLabelDefaultsToNewDocumentAndCanBeChanged()
    {
        var tabs = new DocumentTabs();
        var window = ControlHarness.Show(tabs, ThemeMode.Light);
        ControlHarness.Settle(window);
        var plus = ControlHarness.Part<Button>(tabs, "PART_New");
        Assert.Equal(ShellStrings.NewDocument, AutomationProperties.GetName(plus));
        Assert.Equal(ShellStrings.NewDocument, Assert.IsType<TooltipContent>(ToolTip.GetTip(plus)).Title);

        tabs.NewButtonLabel = "Open file";
        Assert.Equal("Open file", AutomationProperties.GetName(plus));
        Assert.Equal("Open file", Assert.IsType<TooltipContent>(ToolTip.GetTip(plus)).Title);
    }
}
