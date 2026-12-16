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

        // Closed panes and an index with no tabs are skipped.
        f.Focus.End();
        f.Left.IsOpen = false;
        f.Right.IsOpen = false;
        f.RightIndex.Tabs = [];
        ControlHarness.Settle(f.Window);
        Walk([ring[0], ring[2], ring[5], ring[0]], RawInputModifiers.None);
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
}
