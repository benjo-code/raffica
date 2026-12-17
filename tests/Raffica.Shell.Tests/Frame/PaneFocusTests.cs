using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class PaneFocusTests
{
    private sealed record Fixture(
        Window Window, DialogHost Host, Pane Navigation, Pane Document, Pane Comments, Button NavButton, StatusBar Status, PaneFocus Focus);

    private static Fixture Create()
    {
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var navButton = new Button { Content = "Nav" };
        var navigation = new Pane { Title = ShellStrings.PaneNavigation, Content = navButton, Width = 200 };
        var document = new Pane { PaneName = ShellStrings.PaneDocument, IsDocument = true, Content = new Button { Content = "Doc" } };
        var comments = new Pane { Title = ShellStrings.PaneComments, Content = new Button { Content = "Comment" }, Width = 200 };
        var status = new StatusBar();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("*,Auto") };
        Grid.SetColumn(document, 1);
        Grid.SetColumn(comments, 2);
        Grid.SetRow(status, 1);
        Grid.SetColumnSpan(status, 3);
        grid.Children.Add(navigation);
        grid.Children.Add(document);
        grid.Children.Add(comments);
        grid.Children.Add(status);
        var host = new DialogHost { Content = grid };
        var window = new Window { Width = 900, Height = 500, Content = host };
        window.Show();
        ControlHarness.Settle(window);
        var focus = new PaneFocus(window, [navigation, document, comments], status);
        return new Fixture(window, host, navigation, document, comments, navButton, status, focus);
    }

    private sealed record FrameFixture(
        Window Window, AppFrame Frame, SideIndex LeftIndex, Pane Left, Pane Document, Pane Right, SideIndex RightIndex, StatusBar Status, PaneFocus Focus)
    {
        public object? Focused => Window.FocusManager!.GetFocusedElement();

        public bool FocusIsIn(Visual stop) => Focused is Visual focused && (ReferenceEquals(focused, stop) || stop.IsVisualAncestorOf(focused));
    }

    // The whole frame with an index, a pane with a close button, and a tab for it on each side.
    private static FrameFixture CreateFrame()
    {
        ShellTheme.Apply(Application.Current!, ThemeMode.Light, AppInk.Write, forceHighContrast: false);
        var left = new Pane { Title = "Outline", Width = 232, Content = new Button { Content = "Row" } };
        var right = new Pane { Title = "Comments", Width = 300, Content = new Button { Content = "Comment" } };
        var document = new Pane { PaneName = ShellStrings.PaneDocument, IsDocument = true, Content = new Button { Content = "Page" } };
        var leftIndex = new SideIndex { Side = PaneSide.Left, Tabs = [TabOf(left)] };
        var rightIndex = new SideIndex { Side = PaneSide.Right, Tabs = [TabOf(right)] };
        left.CloseCommand = leftIndex.Tabs[0].Command;
        right.CloseCommand = rightIndex.Tabs[0].Command;
        var status = new StatusBar();
        var frame = new AppFrame
        {
            TabRow = new Border(),
            LeftIndex = leftIndex,
            LeftPane = left,
            Document = document,
            RightPane = right,
            RightIndex = rightIndex,
            StatusBar = status,
        };
        var window = new Window { Width = 1200, Height = 600, Content = new DialogHost { Content = frame } };
        window.Show();
        ControlHarness.Settle(window);
        var focus = new PaneFocus(window, [leftIndex, left, document, right, rightIndex, status], status);
        return new FrameFixture(window, frame, leftIndex, left, document, right, rightIndex, status, focus);
    }

    private static SideTabDefinition TabOf(Pane pane) =>
        new(pane.Title!, "Raffica.Icon.Save", new CommandDefinition("pane." + pane.Title, pane.Title!, "Raffica.Icon.Save", "8", () => pane.IsOpen = !pane.IsOpen, CheckedWhen: () => pane.IsOpen));

    // A focus that a command moves shows the ring of the keyboard only when the keyboard asked for it, also with a key or a press that another part took.
    [AvaloniaFact]
    public void TheLastInputIsTheWayTheUserActedLast()
    {
        var f = CreateFrame();
        Assert.Equal(NavigationMethod.Tab, f.Focus.LastInput);

        f.Window.AddHandler(InputElement.KeyDownEvent, (_, e) => e.Handled = true, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var at = f.Document.TranslatePoint(new Point(40, 40), f.Window)!.Value;
        f.Window.MouseDown(at, MouseButton.Left);
        f.Window.MouseUp(at, MouseButton.Left);
        Assert.Equal(NavigationMethod.Pointer, f.Focus.LastInput);

        Press(f.Window, PhysicalKey.A);
        Assert.Equal(NavigationMethod.Tab, f.Focus.LastInput);
        f.Window.MouseDown(at, MouseButton.Left);
        Assert.Equal(NavigationMethod.Pointer, f.Focus.LastInput);

        Assert.True(f.Left.FocusFirst(f.Focus.LastInput));
        Assert.True(f.FocusIsIn(f.Left));
        Assert.DoesNotContain(":focus-visible", ((Control)f.Focused!).Classes);
        Press(f.Window, PhysicalKey.A);
        Assert.True(f.Right.FocusFirst(f.Focus.LastInput));
        Assert.Contains(":focus-visible", ((Control)f.Focused!).Classes);
        f.Window.Close();
    }

    private static void Click(Window window, Visual target, Point at)
    {
        var point = target.TranslatePoint(at, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        ControlHarness.Settle(window);
    }

    private static Button ButtonIn(Pane pane) => (Button)pane.Content!;

    // F6 goes on from the stop that has the keyboard, however it got there, not from the stop it went to last.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void F6GoesOnFromTheStopThatWasClicked(bool navigatedBefore)
    {
        var f = CreateFrame();
        if (navigatedBefore)
        {
            Press(f.Window, PhysicalKey.F6);
            Press(f.Window, PhysicalKey.F6);
        }

        Click(f.Window, ButtonIn(f.Right), new Point(5, 5));
        Assert.True(ButtonIn(f.Right).IsFocused);
        Press(f.Window, PhysicalKey.F6);
        Assert.True(f.FocusIsIn(f.RightIndex), $"{f.Focused}");

        Click(f.Window, ButtonIn(f.Right), new Point(5, 5));
        Press(f.Window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(f.FocusIsIn(f.Document), $"{f.Focused}");
        f.Window.Close();
    }

    // A click on something that takes no focus (the header of a pane) leaves the keyboard where it was; F6 still goes on from the pane that was clicked.
    [AvaloniaFact]
    public void F6GoesOnFromAClickThatTookNoFocus()
    {
        var f = CreateFrame();
        Assert.True(ButtonIn(f.Document).Focus());
        Click(f.Window, f.Right, new Point(60, 15));
        Assert.True(ButtonIn(f.Document).IsFocused);

        Press(f.Window, PhysicalKey.F6);
        Assert.True(f.FocusIsIn(f.RightIndex), $"{f.Focused}");

        // A key typed after the click belongs to the part that has the keyboard, and so does the next F6.
        Assert.True(ButtonIn(f.Document).Focus());
        Click(f.Window, f.Left, new Point(60, 15));
        Press(f.Window, PhysicalKey.A);
        Press(f.Window, PhysicalKey.F6);
        Assert.True(f.FocusIsIn(f.Right), $"{f.Focused}");

        // So does a focus that moved after the click.
        Click(f.Window, f.Left, new Point(60, 15));
        Assert.True(ButtonIn(f.Document).Focus());
        Press(f.Window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(f.FocusIsIn(f.Left), $"{f.Focused}");
        f.Window.Close();
    }

    // Tab may carry the keyboard out of the stop that F6 went to.
    [AvaloniaFact]
    public void F6GoesOnFromWhereTheKeyboardWasTakenMeanwhile()
    {
        var f = CreateFrame();
        Press(f.Window, PhysicalKey.F6);
        Assert.True(f.FocusIsIn(f.LeftIndex));
        Assert.True(ButtonIn(f.Document).Focus(NavigationMethod.Tab));
        Press(f.Window, PhysicalKey.F6);
        Assert.True(f.FocusIsIn(f.Right), $"{f.Focused}");
        f.Window.Close();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        ControlHarness.Settle(window);
    }

    private static bool FocusIsInside(Fixture f, Pane pane)
    {
        var focused = TopLevel.GetTopLevel(f.Window)!.FocusManager!.GetFocusedElement() as Visual;
        return focused is not null && pane.IsVisualAncestorOf(focused);
    }

    [AvaloniaFact]
    public void F6MovesNavigationDocumentComments()
    {
        var f = Create();
        Press(f.Window, PhysicalKey.F6);
        Assert.True(FocusIsInside(f, f.Navigation));
        Press(f.Window, PhysicalKey.F6);
        Assert.True(FocusIsInside(f, f.Document));
        Press(f.Window, PhysicalKey.F6);
        Assert.True(FocusIsInside(f, f.Comments));
        Press(f.Window, PhysicalKey.F6);
        Assert.True(FocusIsInside(f, f.Navigation));
        Assert.True(f.Focus.IsNavigating);
    }

    [AvaloniaFact]
    public void ShiftF6GoesBackwards()
    {
        var f = Create();
        Press(f.Window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(FocusIsInside(f, f.Comments));
        Press(f.Window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(FocusIsInside(f, f.Document));
        Press(f.Window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(FocusIsInside(f, f.Navigation));
    }

    [AvaloniaFact]
    public void F6RunsThroughIndexesPanesAndTheStatusBar()
    {
        var f = CreateFrame();
        List<(Visual Stop, string Name)> ring =
        [
            (f.LeftIndex, "Focus: Panes on the left"),
            (f.Left, "Focus: Outline"),
            (f.Document, "Focus: Document"),
            (f.Right, "Focus: Comments"),
            (f.RightIndex, "Focus: Panes on the right"),
            (f.Status, "Focus: Status bar"),
        ];

        void Walk(IEnumerable<(Visual Stop, string Name)> stops, RawInputModifiers modifiers)
        {
            foreach (var (stop, name) in stops)
            {
                Press(f.Window, PhysicalKey.F6, modifiers);
                Assert.True(f.FocusIsIn(stop), name);
                Assert.Equal(name, f.Status.FocusPane);
                Assert.Same(stop, ring.Select(r => r.Stop).Single(s => ((IPaneStop)s).IsPaneFocused));
            }
        }

        // Forwards once round and on to the first stop again, then backwards from there.
        Walk([.. ring, ring[0]], RawInputModifiers.None);
        Walk([ring[5], ring[4], ring[3], ring[2], ring[1], ring[0]], RawInputModifiers.Shift);

        // Into a pane the focus goes to its content, not to the close button in the header above it.
        Press(f.Window, PhysicalKey.F6);
        Assert.Same(f.Left.Content, f.Focused);

        // Closed panes and an index with no tabs are skipped. The keyboard of the closed pane went to the document, where the walk goes on.
        f.Focus.End();
        f.Left.IsOpen = false;
        f.Right.IsOpen = false;
        f.RightIndex.Tabs = [];
        ControlHarness.Settle(f.Window);
        Assert.True(f.FocusIsIn(f.Document));
        Walk([ring[5], ring[0], ring[2], ring[5], ring[0]], RawInputModifiers.None);
        Walk([ring[5], ring[2], ring[0]], RawInputModifiers.Shift);

        // Start takes the tab row, the panes and the status bar out of the frame: nothing of them can be reached, and the navigation is over.
        f.Document.IsOpen = false;
        f.Frame.TabRow = null;
        f.Frame.StatusBar = null;
        ControlHarness.Settle(f.Window);
        Assert.All(ring, stop => Assert.False(((IPaneStop)stop.Stop).IsAvailable));
        Assert.False(f.Focus.Move(backwards: false));
        Assert.False(f.Focus.IsNavigating);
        Assert.Null(f.Status.FocusPane);
        Assert.All(ring, stop => Assert.False(((IPaneStop)stop.Stop).IsPaneFocused));
    }

    [AvaloniaTheory]
    [InlineData("pointer")]
    [InlineData("keyboard")]
    [InlineData("elsewhere")]
    public void ClosingAPaneFromItsHeaderGivesTheFocusToTheDocument(string how)
    {
        var f = CreateFrame();
        var close = ControlHarness.Part<Button>(f.Right, "PART_Close");
        if (how == "pointer")
        {
            var centre = close.TranslatePoint(new Point(close.Bounds.Width / 2, close.Bounds.Height / 2), f.Window)!.Value;
            f.Window.MouseDown(centre, MouseButton.Left);
            f.Window.MouseUp(centre, MouseButton.Left);
        }
        else if (how == "keyboard")
        {
            Assert.True(f.Focus.Focus(f.Right));
            Assert.True(close.Focus(NavigationMethod.Tab));
            Press(f.Window, PhysicalKey.Enter);
        }
        else
        {
            // No navigation runs, the focus is in the pane, and something else closes it (a command, another document).
            Assert.True(((Button)f.Right.Content!).Focus());
            f.Right.IsOpen = false;
        }

        ControlHarness.Settle(f.Window);

        Assert.False(f.Right.IsOpen);
        Assert.Same(f.Document.Content, f.Focused);

        // Only a navigation that was running goes on at the document; a click does not start one.
        Assert.Equal(how == "keyboard", f.Focus.IsNavigating);
        Assert.Equal(how == "keyboard", f.Document.IsPaneFocused);
        Assert.False(f.Right.IsPaneFocused);
    }

    [AvaloniaFact]
    public void ClosingAPaneWhileItsTabHasTheFocusKeepsTheTab()
    {
        var f = CreateFrame();
        Assert.True(f.Focus.Focus(f.RightIndex));
        var tab = f.Focused;
        Assert.IsType<SideTab>(tab);

        Press(f.Window, PhysicalKey.Enter);

        Assert.False(f.Right.IsOpen);
        Assert.Same(tab, f.Focused);
        Assert.True(f.RightIndex.IsPaneFocused);

        // The index is still where the ring stands: the document is the stop before it now.
        Press(f.Window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(f.FocusIsIn(f.Document));
    }

    [AvaloniaFact]
    public void ClosingAPaneLeavesAFocusThatTheAppMovedAlone()
    {
        var f = CreateFrame();
        Assert.True(((Button)f.Right.Content!).Focus());

        f.Right.IsOpen = false;
        Assert.True(((Button)f.Left.Content!).Focus());
        ControlHarness.Settle(f.Window);

        Assert.Same(f.Left.Content, f.Focused);
    }

    [AvaloniaFact]
    public void AnIndexThatHidesWithTheFocusGivesItToTheDocument()
    {
        var f = CreateFrame();
        Assert.True(f.Focus.Focus(f.LeftIndex));

        f.LeftIndex.IsVisible = false;
        ControlHarness.Settle(f.Window);

        Assert.True(f.FocusIsIn(f.Document));
        Assert.True(f.Document.IsPaneFocused);
        Assert.False(f.LeftIndex.IsPaneFocused);
    }

    [AvaloniaTheory]
    [InlineData("emptied", true)]
    [InlineData("emptied", false)]
    [InlineData("replaced", true)]
    [InlineData("replaced", false)]
    [InlineData("disabled", true)]
    [InlineData("disabled", false)]
    [InlineData("disabled, no other", true)]
    [InlineData("disabled, no other", false)]
    public void AnIndexThatLosesItsFocusedTabKeepsTheFocusOrGivesItToTheDocument(string how, bool navigating)
    {
        var f = CreateFrame();
        var enabled = true;
        var first = new SideTabDefinition("Marks", "Raffica.Icon.Save", new CommandDefinition("pane.marks", "Marks", "Raffica.Icon.Save", "1", () => { }, EnabledWhen: () => enabled, DisabledReason: () => "Not now"));
        var second = new SideTabDefinition("Redact", "Raffica.Icon.Save", new CommandDefinition("pane.redact", "Redact", "Raffica.Icon.Save", "2", () => { }));
        f.RightIndex.Tabs = how == "disabled, no other" ? [first] : [first, second];
        ControlHarness.Settle(f.Window);
        Assert.True(navigating ? f.Focus.Focus(f.RightIndex) : f.RightIndex.FocusFirst());
        Assert.Same(first, Assert.IsType<SideTab>(f.Focused).Definition);

        switch (how)
        {
            case "emptied":
                f.RightIndex.Tabs = [];
                break;
            case "replaced":
                f.RightIndex.Tabs = [second];
                break;
            default:
                enabled = false;
                f.RightIndex.RefreshStates();
                break;
        }

        ControlHarness.Settle(f.Window);

        // Another enabled tab of the index takes the focus, else the document; the mark and the status text stand where the focus is.
        if (how is "replaced" or "disabled")
        {
            Assert.Same(second, Assert.IsType<SideTab>(f.Focused).Definition);
            AssertMark(f, navigating ? f.RightIndex : null);
        }
        else
        {
            Assert.Same(f.Document.Content, f.Focused);
            AssertMark(f, navigating ? f.Document : null);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void APaneWhoseContentIsSwappedGivesTheFocusToTheDocument(bool navigating)
    {
        var f = CreateFrame();
        Assert.True(navigating ? f.Focus.Focus(f.Right) : f.Right.FocusFirst());

        f.Right.Content = new Button { Content = "Other" };
        ControlHarness.Settle(f.Window);

        Assert.Same(f.Document.Content, f.Focused);
        AssertMark(f, navigating ? f.Document : null);
    }

    [AvaloniaFact]
    public void APaneWhoseContentIsSwappedLeavesAFocusThatTheAppPlacedAlone()
    {
        var f = CreateFrame();
        Assert.True(f.Focus.Focus(f.Right));

        // The app puts the focus into the new content itself: the pane keeps the mark.
        var other = new Button { Content = "Other" };
        f.Right.Content = other;
        Assert.True(other.Focus());
        ControlHarness.Settle(f.Window);
        Assert.Same(other, f.Focused);
        AssertMark(f, f.Right);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWindowThatLosesTheKeyboardKeepsThePlaceInThePane(bool navigating)
    {
        var f = CreateFrame();
        Assert.True(navigating ? f.Focus.Focus(f.Right) : f.Right.FocusFirst());

        // What a deactivated window does: nothing has the focus, but the control that had it is still there and gets it back.
        f.Window.FocusManager!.Focus(null);
        ControlHarness.Settle(f.Window);

        Assert.Null(f.Focused);
        AssertMark(f, navigating ? f.Right : null);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AControlThatIsOffAndOnAgainInOneTurnKeepsTheFocus(bool navigating)
    {
        var f = CreateFrame();
        var enabled = true;
        var item = new StatusItem { Text = "English", Command = new CommandDefinition("language", "Language", "Raffica.Icon.Save", "1", () => { }, EnabledWhen: () => enabled) };
        f.Status.Leading.Add(item);
        ControlHarness.Settle(f.Window);
        Assert.True(navigating ? f.Focus.Focus(f.Status) : item.Focus());
        Assert.Same(item, f.Focused);
        Assert.Equal(navigating, item.Classes.Contains(":focus-visible"));

        enabled = false;
        f.Status.RefreshStates();
        enabled = true;
        f.Status.RefreshStates();
        Assert.Null(f.Focused);
        ControlHarness.Settle(f.Window);

        // The same control, with the ring it had.
        Assert.Same(item, f.Focused);
        Assert.Equal(navigating, item.Classes.Contains(":focus-visible"));
        AssertMark(f, navigating ? f.Status : null);
    }

    [AvaloniaTheory]
    [InlineData("the app")]
    [InlineData("a popup")]
    public void AControlThatIsOffAndOnAgainLeavesAFocusThatIsElsewhereAlone(string who)
    {
        var f = CreateFrame();
        var item = (Button)f.Right.Content!;
        Assert.True(item.Focus());
        var entry = new MenuItem { Header = "Entry" };
        if (who == "a popup")
        {
            new MenuFlyout { Items = { entry } }.ShowAt(item);
            ControlHarness.Settle(f.Window);
        }

        item.IsEnabled = false;
        item.IsEnabled = true;
        if (who == "the app")
        {
            Assert.True(((Button)f.Left.Content!).Focus());
        }

        ControlHarness.Settle(f.Window);
        Assert.Same(who == "a popup" ? entry : f.Left.Content, f.Focused);
    }

    [AvaloniaFact]
    public void AWindowInTheBackgroundGivesTheFocusBackWhenItIsActivated()
    {
        var f = CreateFrame();
        var item = (Button)f.Right.Content!;
        Assert.True(item.Focus());
        item.IsEnabled = false;
        item.IsEnabled = true;
        SetActive(f.Window, false);
        ControlHarness.Settle(f.Window);
        Assert.False(f.Window.IsActive);
        Assert.Null(f.Focused);

        SetActive(f.Window, true);
        ControlHarness.Settle(f.Window);
        Assert.True(f.Window.IsActive);
        Assert.Same(item, f.Focused);
    }

    // A headless window is never deactivated by another one, so the callback of its platform window is called as the system would.
    private static void SetActive(Window window, bool active)
    {
        var platform = window.PlatformImpl!;
        ((Action?)platform.GetType().GetProperty(active ? "Activated" : "Deactivated")!.GetValue(platform))!();
    }

    [AvaloniaFact]
    public void ClosingAPaneBehindADialogDuringANavigationLeavesTheFocusInTheDialog()
    {
        var f = CreateFrame();
        var host = (DialogHost)f.Window.Content!;
        Assert.True(f.Focus.Focus(f.Right));
        var ok = new Button { Content = "OK" };
        host.Show(new Dialog { Title = "Dialog", Content = ok });
        ControlHarness.Settle(f.Window);
        Assert.Same(ok, f.Focused);

        f.Right.IsOpen = false;
        ControlHarness.Settle(f.Window);

        Assert.Same(ok, f.Focused);
        AssertMark(f, null);

        host.Close();
        ControlHarness.Settle(f.Window);
        Assert.Same(f.Document.Content, f.Focused);
        AssertMark(f, null);
    }

    [AvaloniaTheory]
    [InlineData("closed")]
    [InlineData("closed, two dialogs")]
    [InlineData("open")]
    public void ClosingAPaneBehindADialogGivesTheFocusToTheDocumentWhenTheDialogCloses(string how)
    {
        var f = CreateFrame();
        var host = (DialogHost)f.Window.Content!;
        Assert.True(f.Right.FocusFirst());
        host.Show(new Dialog { Title = "Dialog", Content = new Button { Content = "OK" } });
        ControlHarness.Settle(f.Window);

        f.Right.IsOpen = how == "open";
        ControlHarness.Settle(f.Window);
        if (how == "closed, two dialogs")
        {
            // The next card of a queue follows at once: the focus waits behind it too.
            var next = new Button { Content = "Next" };
            host.Close();
            host.Show(new Dialog { Title = "Next", Content = next });
            ControlHarness.Settle(f.Window);
            Assert.Same(next, f.Focused);
        }

        host.Close();
        ControlHarness.Settle(f.Window);

        Assert.Same(how == "open" ? f.Right.Content : f.Document.Content, f.Focused);
        AssertMark(f, null);
    }

    [AvaloniaFact]
    public void ATabDisabledBehindADialogGivesTheFocusOnWhenTheDialogCloses()
    {
        var f = CreateFrame();
        var host = (DialogHost)f.Window.Content!;
        var enabled = true;
        f.RightIndex.Tabs = [new SideTabDefinition("Marks", "Raffica.Icon.Save", new CommandDefinition("pane.marks", "Marks", "Raffica.Icon.Save", "1", () => { }, EnabledWhen: () => enabled))];
        ControlHarness.Settle(f.Window);
        Assert.True(f.Focus.Focus(f.RightIndex));
        host.Show(new Dialog { Title = "Dialog", Content = new Button { Content = "OK" } });
        ControlHarness.Settle(f.Window);

        enabled = false;
        f.RightIndex.RefreshStates();
        host.Close();
        ControlHarness.Settle(f.Window);

        Assert.Same(f.Document.Content, f.Focused);
        AssertMark(f, f.Document);
    }

    [AvaloniaFact]
    public void ClosingTheMarkedPaneLeavesAFocusThatIsElsewhereAlone()
    {
        var f = CreateFrame();
        Assert.True(f.Focus.Focus(f.Left));
        Assert.True(((Button)f.Right.Content!).Focus());

        f.Left.IsOpen = false;
        ControlHarness.Settle(f.Window);

        Assert.Same(f.Right.Content, f.Focused);
        AssertMark(f, null);
    }

    [AvaloniaTheory]
    [InlineData("left pane")]
    [InlineData("status bar")]
    public void AStopThatTheFrameDropsWithTheFocusGivesItToTheDocument(string which)
    {
        var f = CreateFrame();
        f.Status.ZoomText = "100%";
        ControlHarness.Settle(f.Window);
        IPaneStop stop = which == "left pane" ? f.Left : f.Status;
        Assert.True(f.Focus.Focus(stop));

        if (which == "left pane")
        {
            f.Frame.LeftPane = null;
        }
        else
        {
            f.Frame.StatusBar = null;
        }

        ControlHarness.Settle(f.Window);

        Assert.Same(f.Document.Content, f.Focused);
        AssertMark(f, null);
    }

    // The one stop that is marked, and the status text that names it; null: no navigation runs.
    private static void AssertMark(FrameFixture f, IPaneStop? marked)
    {
        Assert.Equal(marked is not null, f.Focus.IsNavigating);
        Assert.Equal(marked is null ? null : ShellStrings.FocusPane(marked.Name), f.Status.FocusPane);
        Assert.All(new IPaneStop[] { f.LeftIndex, f.Left, f.Document, f.Right, f.RightIndex, f.Status }, stop => Assert.Equal(ReferenceEquals(stop, marked), stop.IsPaneFocused));
    }

    [AvaloniaFact]
    public void TheFieldCodeFocusesThePaneOrItsIndex()
    {
        var f = CreateFrame();
        var target = PaneFocus.SideTarget("7", f.Right, f.RightIndex);
        Assert.Equal("7", target.Code);

        // The badge stands on the part the code goes to: the open pane, else the index.
        Assert.Equal("7", FieldCodeBadge.GetCode(f.Right));
        Assert.Null(FieldCodeBadge.GetCode(f.RightIndex));
        target.Invoke();
        Assert.Same(f.Right.Content, f.Focused);
        Assert.True(f.Right.IsPaneFocused);
        Assert.Equal("Focus: Comments", f.Status.FocusPane);

        f.Right.IsOpen = false;
        ControlHarness.Settle(f.Window);
        Assert.Equal("7", FieldCodeBadge.GetCode(f.RightIndex));
        target.Invoke();
        Assert.IsType<SideTab>(f.Focused);
        Assert.True(f.FocusIsIn(f.RightIndex));
        Assert.True(f.RightIndex.IsPaneFocused);
        Assert.Equal("Focus: Panes on the right", f.Status.FocusPane);

        f.Right.IsOpen = true;
        ControlHarness.Settle(f.Window);
        Assert.Null(FieldCodeBadge.GetCode(f.RightIndex));
        target.Invoke();
        Assert.Same(f.Right.Content, f.Focused);
    }

    [AvaloniaFact]
    public void FocusedPaneHasTheInkEdge()
    {
        var f = Create();
        Press(f.Window, PhysicalKey.F6);

        var frame = ControlHarness.Part<Border>(f.Navigation, "PART_Frame");
        Assert.True(f.Navigation.IsPaneFocused);
        Assert.Equal(new Thickness(1, 1, 1, 0), frame.BorderThickness);
        ControlHarness.AssertToken("Raffica.Brush.Ink", frame.BorderBrush);

        Assert.False(f.Comments.IsPaneFocused);
        Assert.NotEqual(ControlHarness.Token("Raffica.Brush.Ink"), ControlHarness.ColorOf(ControlHarness.Part<Border>(f.Comments, "PART_Frame").BorderBrush));

        Press(f.Window, PhysicalKey.F6);
        Assert.False(f.Navigation.IsPaneFocused);
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", frame.BorderBrush);
    }

    [AvaloniaFact]
    public void StatusShowsFocusOnlyWhileNavigating()
    {
        var previous = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
            var f = Create();
            Assert.Null(f.Status.FocusPane);

            Press(f.Window, PhysicalKey.F6);
            Press(f.Window, PhysicalKey.F6);
            Press(f.Window, PhysicalKey.F6);
            Assert.Equal("Fokus: Kommentare", f.Status.FocusPane);
            Assert.True(ControlHarness.Part<Control>(f.Status, "PART_FocusText").IsVisible);

            f.Focus.End();
            ControlHarness.Settle(f.Window);
            Assert.Null(f.Status.FocusPane);
            Assert.False(ControlHarness.Part<Control>(f.Status, "PART_FocusText").IsVisible);
        }
        finally
        {
            ShellStrings.Culture = previous;
        }
    }

    [AvaloniaFact]
    public void PointerPressEndsNavigation()
    {
        var f = Create();
        Press(f.Window, PhysicalKey.F6);
        Assert.True(f.Focus.IsNavigating);

        f.Window.MouseDown(new Point(450, 250), MouseButton.Left);
        ControlHarness.Settle(f.Window);

        Assert.False(f.Focus.IsNavigating);
        Assert.False(f.Navigation.IsPaneFocused);
        Assert.Null(f.Status.FocusPane);
    }

    [AvaloniaFact]
    public void EscEndsNavigation()
    {
        var f = Create();
        Press(f.Window, PhysicalKey.F6);
        Press(f.Window, PhysicalKey.F6);
        Assert.True(f.Document.IsPaneFocused);

        Press(f.Window, PhysicalKey.Escape);

        Assert.False(f.Focus.IsNavigating);
        Assert.False(f.Document.IsPaneFocused);
        Assert.Null(f.Status.FocusPane);
    }

    [AvaloniaFact]
    public void ClosingTheCommentsPaneWhileFocusedMovesToTheDocument()
    {
        var f = Create();
        Press(f.Window, PhysicalKey.F6, RawInputModifiers.Shift);
        Assert.True(f.Comments.IsPaneFocused);

        f.Comments.IsOpen = false;
        ControlHarness.Settle(f.Window);

        Assert.False(f.Comments.IsPaneFocused);
        Assert.True(f.Document.IsPaneFocused);
        Assert.True(FocusIsInside(f, f.Document));
        Assert.Equal(ShellStrings.FocusPane(ShellStrings.PaneDocument), f.Status.FocusPane);
        Assert.True(f.Focus.IsNavigating);
    }

    [AvaloniaFact]
    public void ClosingAPaneThatDoesNotHaveTheFocusChangesNothing()
    {
        var f = Create();
        Press(f.Window, PhysicalKey.F6);
        f.Comments.IsOpen = false;
        ControlHarness.Settle(f.Window);
        Assert.True(f.Navigation.IsPaneFocused);
        Assert.True(FocusIsInside(f, f.Navigation));
    }

    [AvaloniaFact]
    public void F6DoesNothingWhileADialogIsOpen()
    {
        var f = Create();
        f.Host.Show(new Dialog { Title = "Dialog", Content = new Button { Content = "OK" } });
        ControlHarness.Settle(f.Window);

        Press(f.Window, PhysicalKey.F6);

        Assert.False(f.Focus.IsNavigating);
        Assert.False(f.Navigation.IsPaneFocused);
        Assert.Null(f.Status.FocusPane);
        Assert.False(f.Focus.Move(false));
        Assert.False(FocusIsInside(f, f.Navigation));
        Assert.False(FocusIsInside(f, f.Document));
    }

    [AvaloniaFact]
    public void MoveFocusesTheFirstFocusableDescendantAndReportsSuccess()
    {
        var f = Create();
        Assert.True(f.Focus.Move(false));
        Assert.Same(f.NavButton, TopLevel.GetTopLevel(f.Window)!.FocusManager!.GetFocusedElement());
    }

    [AvaloniaFact]
    public void FocusMovesIntoThatPaneAndMarksIt()
    {
        var f = Create();

        Assert.True(f.Focus.Focus(f.Comments));

        Assert.True(FocusIsInside(f, f.Comments));
        Assert.True(f.Comments.IsPaneFocused);
        Assert.Equal("Focus: Comments", f.Status.FocusPane);
        Assert.True(f.Focus.Focus(f.Navigation));
        Assert.False(f.Comments.IsPaneFocused);
        Assert.True(f.Navigation.IsPaneFocused);

        f.Host.Show(new Dialog { Title = "Dialog", Content = new Button { Content = "OK" } });
        ControlHarness.Settle(f.Window);
        Assert.False(f.Focus.Focus(f.Comments));
    }

    [AvaloniaFact]
    public void ANavigationFollowsTheFocusThatTheAppPlaces()
    {
        var f = CreateFrame();

        // With no navigation nothing is marked and no focus moves.
        Assert.True(((Control)f.Left.Content!).Focus());
        f.Focus.Follow(f.Document);
        Assert.False(f.Focus.IsNavigating);
        Assert.True(f.FocusIsIn(f.Left));

        Assert.True(f.Focus.Focus(f.LeftIndex));
        f.Focus.Follow(f.Document);
        Assert.True(f.Document.IsPaneFocused);
        Assert.False(f.LeftIndex.IsPaneFocused);
        Assert.Equal(ShellStrings.FocusPane(ShellStrings.PaneDocument), f.Status.FocusPane);
        Assert.True(f.FocusIsIn(f.Document));

        // A part that can take no focus ends the navigation: the old name must not stay.
        f.Document.Content = new TextBlock { Text = "Nothing to focus" };
        ControlHarness.Settle(f.Window);
        Assert.True(f.Focus.Focus(f.LeftIndex));
        f.Focus.Follow(f.Document);
        Assert.False(f.Focus.IsNavigating);
        Assert.Null(f.Status.FocusPane);
    }
}
