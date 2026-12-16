using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

public sealed class PaneTests
{
    [AvaloniaFact]
    public void HeaderIs38HighAndPaddingIs12()
    {
        var content = new Border { Width = 50, Height = 20, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var pane = new Pane { Title = "Comments", Content = content };
        var window = ControlHarness.Show(pane, ThemeMode.Light);
        ControlHarness.Settle(window);

        var header = ControlHarness.Part<Control>(pane, "PART_Header");
        Assert.Equal(38, header.Bounds.Height, 0.01);
        var title = ControlHarness.Part<TextBlock>(pane, "PART_Title");
        Assert.Equal(14, title.FontSize);
        var body = ControlHarness.Part<Border>(pane, "PART_Body");
        Assert.Equal(new Thickness(12), body.Padding);
        var origin = content.TranslatePoint(default, body)!.Value;
        Assert.Equal(12, origin.X, 0.01);
        Assert.Equal(12, origin.Y, 0.01);
    }

    [AvaloniaFact]
    public void ClosedPaneTakesNoSpace()
    {
        var pane = new Pane { Title = "Comments", Content = new Button { Content = "Inside" } };
        var other = new Button { Content = "Other" };
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { pane, other } };
        var window = ControlHarness.Show(row, ThemeMode.Light);
        ControlHarness.Settle(window);
        var openWidth = pane.Bounds.Width;
        var otherX = other.Bounds.X;
        Assert.True(openWidth > 0);

        pane.IsOpen = false;
        ControlHarness.Settle(window);

        Assert.False(pane.IsVisible);
        Assert.Equal(otherX - openWidth, other.Bounds.X, 0.01);
        Assert.False(((IPaneItem)pane).IsAvailable);
    }

    [AvaloniaFact]
    public void ThePaneIsTheBandSurfaceUnlessItIsTheDocument()
    {
        var pane = new Pane { Title = "Format" };
        var doc = new Pane { IsDocument = true };
        var panel = new StackPanel { Children = { pane, doc } };
        var window = ControlHarness.Show(panel, ThemeMode.Light);
        ControlHarness.Settle(window);

        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", ControlHarness.Part<Border>(pane, "PART_Frame").Background);
        Assert.Null(ControlHarness.Part<Border>(doc, "PART_Frame").Background);
        Assert.False(ControlHarness.Part<Control>(doc, "PART_Header").IsVisible);
    }

    private sealed class Sheet : Border, IPaneSheet
    {
        private int? _count;
        private Control? _footer;

        public int? Count { get => _count; set { _count = value; SheetChanged?.Invoke(); } }

        public Control? Footer { get => _footer; set { _footer = value; SheetChanged?.Invoke(); } }

        public event Action? SheetChanged;
    }

    private sealed class CloseState
    {
        public bool Enabled { get; set; } = true;

        public int Ran { get; set; }

        public CommandDefinition Command => new("view.outline", "Outline", "Raffica.Icon.X", "8", () => Ran++, EnabledWhen: () => Enabled, DisabledReason: () => "Nothing to close.");
    }

    private static (Window Window, Pane Pane) ShowPane(Pane pane, ThemeMode mode = ThemeMode.Light)
    {
        pane.Width = 232;
        pane.HorizontalAlignment = HorizontalAlignment.Left;
        var window = ControlHarness.Show(pane, mode);
        ControlHarness.Settle(window);
        return (window, pane);
    }

    private static Button? CloseOf(Pane pane) => ControlHarness.Descendants(pane).OfType<Button>().FirstOrDefault(b => b.Name == "PART_Close");

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TheHeaderHasNameCountAndClose(ThemeMode mode)
    {
        var state = new CloseState();
        var (_, pane) = ShowPane(new Pane { Title = "Outline", Content = new Sheet { Count = 3 }, CloseCommand = state.Command }, mode);

        var header = ControlHarness.Part<Border>(pane, "PART_Header");
        Assert.Equal(38, header.Bounds.Height, 0.01);

        var title = ControlHarness.Part<TextBlock>(pane, "PART_Title");
        Assert.Equal(14, title.FontSize);
        Assert.Equal(FontWeight.SemiBold, title.FontWeight);
        ControlHarness.AssertToken("Raffica.Brush.Text.Primary", title.Foreground);
        Assert.Equal(12, title.TranslatePoint(default, header)!.Value.X, 0.01);

        var count = ControlHarness.Part<Border>(pane, "PART_Count");
        var number = ControlHarness.Part<TextBlock>(pane, "PART_CountText");
        Assert.True(count.IsVisible);
        Assert.Equal("3", number.Text);
        Assert.Contains("index-small", number.Classes);
        ControlHarness.AssertToken("Raffica.Brush.Surface.Fill", count.Background);
        Assert.Equal(new CornerRadius(2), count.CornerRadius);
        Assert.True(count.TranslatePoint(default, header)!.Value.X >= title.TranslatePoint(default, header)!.Value.X + title.Bounds.Width);

        var close = CloseOf(pane)!;
        Assert.NotNull(close);
        Assert.Equal(28, close.Bounds.Width, 0.01);
        Assert.Equal(28, close.Bounds.Height, 0.01);
        Assert.Equal(header.Bounds.Width - 5, close.TranslatePoint(new Point(28, 0), header)!.Value.X, 0.01);
        Assert.Equal("Close Outline", AutomationProperties.GetName(close));
    }

    [AvaloniaFact]
    public void TheCloseButtonIsNamedInGerman()
    {
        var previous = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo("de");
            var (_, pane) = ShowPane(new Pane { Title = "Gliederung", CloseCommand = new CloseState().Command });
            Assert.Equal("Gliederung schlie\u00dfen", AutomationProperties.GetName(CloseOf(pane)!));
        }
        finally
        {
            ShellStrings.Culture = previous;
        }
    }

    [AvaloniaFact]
    public void TheCountIsPartOfTheNameOfThePane()
    {
        var sheet = new Sheet { Count = 3 };
        var (window, pane) = ShowPane(new Pane { Title = "Outline", Content = sheet });
        var peer = ControlAutomationPeer.CreatePeerForElement(pane);
        Assert.Equal("Outline, 3", peer.GetName());

        sheet.Count = 12;
        ControlHarness.Settle(window);
        Assert.Equal("Outline, 12", peer.GetName());

        sheet.Count = null;
        Assert.Equal("Outline", peer.GetName());
    }

    [AvaloniaFact]
    public void TheCountFollowsTheContent()
    {
        var sheet = new Sheet { Count = 3 };
        var (window, pane) = ShowPane(new Pane { Title = "Outline", Content = sheet });
        var count = ControlHarness.Part<Border>(pane, "PART_Count");
        var number = ControlHarness.Part<TextBlock>(pane, "PART_CountText");
        Assert.Equal(3, pane.Count);
        Assert.Equal("3", number.Text);

        sheet.Count = 14;
        ControlHarness.Settle(window);
        Assert.Equal(14, pane.Count);
        Assert.Equal("14", number.Text);
        Assert.True(count.IsVisible);

        sheet.Count = null;
        ControlHarness.Settle(window);
        Assert.Null(pane.Count);
        Assert.False(count.IsVisible);

        // Content that is not a sheet shows no badge and no footer.
        pane.Content = new Border();
        ControlHarness.Settle(window);
        Assert.Null(pane.Count);
        Assert.Null(pane.Footer);
        Assert.False(count.IsVisible);
        Assert.False(ControlHarness.Part<Border>(pane, "PART_Footer").IsVisible);

        // A sheet that was replaced no longer reaches the pane.
        var next = new Sheet { Count = 1 };
        pane.Content = next;
        ControlHarness.Settle(window);
        Assert.Equal(1, pane.Count);
        sheet.Count = 99;
        ControlHarness.Settle(window);
        Assert.Equal(1, pane.Count);
        Assert.Equal("1", number.Text);
    }

    [AvaloniaFact]
    public void TheFooterFollowsTheContent()
    {
        var sheet = new Sheet();
        var (window, pane) = ShowPane(new Pane { Title = "Outline", Content = sheet });
        var footer = ControlHarness.Part<Border>(pane, "PART_Footer");
        Assert.False(footer.IsVisible);

        var button = new Button { Content = "Up" };
        sheet.Footer = button;
        ControlHarness.Settle(window);
        Assert.True(footer.IsVisible);
        Assert.Same(button, pane.Footer);
        Assert.Equal(38, footer.Bounds.Height, 0.01);
        Assert.Equal(new Thickness(0, 1, 0, 0), footer.BorderThickness);
        ControlHarness.AssertToken("Raffica.Brush.Rule", footer.BorderBrush);
        Assert.Equal(new Thickness(6), footer.Padding);
        Assert.True(button.IsVisible && button.Bounds.Width > 0);

        sheet.Footer = null;
        ControlHarness.Settle(window);
        Assert.False(footer.IsVisible);
        Assert.Null(pane.Footer);
    }

    [AvaloniaFact]
    public void TheCloseButtonRunsTheCommand()
    {
        var state = new CloseState();
        var (window, pane) = ShowPane(new Pane { Title = "Outline", CloseCommand = state.Command });
        var invoked = new List<CommandDefinition>();
        pane.CommandInvoked += invoked.Add;
        var close = CloseOf(pane)!;

        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(1, state.Ran);
        Assert.Equal("view.outline", Assert.Single(invoked).Id);
        Assert.Null(ToolTip.GetTip(close));

        state.Enabled = false;
        pane.RefreshStates();
        ControlHarness.Settle(window);
        Assert.False(close.IsEnabled);
        Assert.Equal("Nothing to close.", Assert.IsType<TooltipContent>(ToolTip.GetTip(close)).Description);
        Assert.True(ToolTip.GetShowOnDisabled(close));
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(1, state.Ran);

        state.Enabled = true;
        pane.RefreshStates();
        Assert.True(close.IsEnabled);
        Assert.Null(ToolTip.GetTip(close));
    }

    [AvaloniaFact]
    public void ThereIsNoCloseButtonWithoutACommand()
    {
        var (_, pane) = ShowPane(new Pane { Title = "Outline" });
        Assert.Null(CloseOf(pane));

        pane.CloseCommand = new CloseState().Command;
        Assert.NotNull(CloseOf(pane));

        pane.CloseCommand = null;
        Assert.Null(CloseOf(pane));
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void ThePaneIsASheet(ThemeMode mode)
    {
        var (_, pane) = ShowPane(new Pane { Title = "Outline" }, mode);
        var frame = ControlHarness.Part<Border>(pane, "PART_Frame");

        ControlHarness.AssertToken("Raffica.Brush.Surface.Band", frame.Background);
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", frame.BorderBrush);
        Assert.Equal(new Thickness(1, 1, 1, 0), frame.BorderThickness);
        Assert.Equal(new CornerRadius(3, 3, 0, 0), frame.CornerRadius);
        var header = ControlHarness.Part<Border>(pane, "PART_Header");
        Assert.Equal(new Thickness(0, 0, 0, 1), header.BorderThickness);
        ControlHarness.AssertToken("Raffica.Brush.Rule", header.BorderBrush);
    }

    [AvaloniaFact]
    public void TheF6MarkDrawsTheEdgeInInk()
    {
        var (window, pane) = ShowPane(new Pane { Title = "Outline" });
        var frame = ControlHarness.Part<Border>(pane, "PART_Frame");

        pane.IsPaneFocused = true;
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.Ink", frame.BorderBrush);
        Assert.Equal(new Thickness(1, 1, 1, 0), frame.BorderThickness);

        pane.IsPaneFocused = false;
        ControlHarness.Settle(window);
        ControlHarness.AssertToken("Raffica.Brush.Edge.Sheet", frame.BorderBrush);
    }

    [AvaloniaFact]
    public void TheDocumentPaneHasNoHeader()
    {
        var (_, pane) = ShowPane(new Pane { IsDocument = true, Content = new Sheet { Count = 4, Footer = new Button() }, CloseCommand = new CloseState().Command });

        Assert.False(ControlHarness.Part<Border>(pane, "PART_Header").IsVisible);
        Assert.False(ControlHarness.Part<Border>(pane, "PART_Count").IsEffectivelyVisible);
        Assert.False(ControlHarness.Part<Border>(pane, "PART_Footer").IsVisible);
        Assert.False(ControlHarness.Part<Border>(pane, "PART_Frame").BorderBrush is ISolidColorBrush { Color.A: > 0 });
        Assert.Equal(new CornerRadius(0), ControlHarness.Part<Border>(pane, "PART_Frame").CornerRadius);
    }

    [AvaloniaFact]
    public void ASheetHasNoPaddingAroundItsRows()
    {
        var sheet = new Sheet { Width = 50, Height = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var (_, pane) = ShowPane(new Pane { Title = "Outline", Content = sheet });
        var body = ControlHarness.Part<Border>(pane, "PART_Body");
        Assert.Equal(new Thickness(0), body.Padding);
        Assert.Equal(0, sheet.TranslatePoint(default, body)!.Value.X, 0.01);
    }
}
