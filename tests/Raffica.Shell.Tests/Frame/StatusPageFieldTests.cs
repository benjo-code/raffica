using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>The page field of the status bar: the previous and next page buttons around a number field.</summary>
public sealed class StatusPageFieldTests
{
    private sealed class Host
    {
        public Host(int page = 3, int count = 12)
        {
            Field = new StatusPageField { Page = page, PageCount = count };
            Field.Previous = new CommandDefinition("pages.previous", "Previous page", "Raffica.Icon.ChevronLeft", "1", () => Field.Page--, EnabledWhen: () => Field.Page > 1, DisabledReason: () => "This is the first page.");
            Field.Next = new CommandDefinition("pages.next", "Next page", "Raffica.Icon.ChevronRight", "2", () => Field.Page++, EnabledWhen: () => Field.Page < Field.PageCount, DisabledReason: () => "This is the last page.");
            Field.PageRequested += p =>
            {
                Requested.Add(p);
                Field.Page = p;
            };
            Field.Refused += Refused.Add;
            After = new Button { Content = "After" };
            var bar = new StatusBar { ZoomText = "100%" };
            bar.Leading.Add(Field);
            bar.CommandInvoked += c => Invoked.Add(c.Id);
            Window = ControlHarness.Show(new StackPanel { Children = { bar, After } }, ThemeMode.Light);
        }

        public Window Window { get; }

        public StatusPageField Field { get; }

        public Button After { get; }

        public TextBox Box => ControlHarness.Part<TextBox>(Field, "PART_Field");

        public StatusItem Previous => ControlHarness.Part<StatusItem>(Field, "PART_Previous");

        public StatusItem Next => ControlHarness.Part<StatusItem>(Field, "PART_Next");

        public List<int> Requested { get; } = [];

        public List<string> Refused { get; } = [];

        public List<string> Invoked { get; } = [];

        // Types over the field as a user does: Tab into it selects the number.
        public void Type(string text)
        {
            After.Focus();
            Box.Focus(NavigationMethod.Tab);
            Window.KeyTextInput(text);
            ControlHarness.Settle(Window);
        }

        public void Press(PhysicalKey key)
        {
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            ControlHarness.Settle(Window);
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void EnterGoesToTheTypedPage()
    {
        var host = new Host();
        Assert.Equal("3", host.Box.Text);

        host.Type("7");
        Assert.Equal("7", host.Box.Text);
        Assert.Empty(host.Requested);
        host.Press(PhysicalKey.Enter);

        Assert.Equal([7], host.Requested);
        Assert.Equal("7", host.Box.Text);
        Assert.Empty(host.Refused);

        // Blanks around the number do not matter.
        host.Type(" 12 ");
        host.Press(PhysicalKey.Enter);
        Assert.Equal([7, 12], host.Requested);
        Assert.Equal("12", host.Box.Text);
    }

    [AvaloniaFact]
    public void ThePageFollowsTheViewButNotIntoATypedNumber()
    {
        var host = new Host();
        host.Field.Page = 4;
        Assert.Equal("4", host.Box.Text);

        host.Type("1");
        host.Field.Page = 5;
        Assert.Equal("1", host.Box.Text);
        host.Press(PhysicalKey.Escape);
        Assert.Equal("5", host.Box.Text);
    }

    [AvaloniaFact]
    public void EscAndLosingFocusRestore()
    {
        var host = new Host();

        host.Type("9");
        host.Press(PhysicalKey.Escape);
        Assert.Equal("3", host.Box.Text);

        host.Type("9");
        host.After.Focus();
        ControlHarness.Settle(host.Window);
        Assert.Equal("3", host.Box.Text);
        Assert.Empty(host.Requested);
        Assert.Empty(host.Refused);
    }

    [AvaloniaTheory]
    [InlineData("0")]
    [InlineData("13")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("99999999999")]
    public void AnUnknownPageRaisesRefused(string typed)
    {
        var host = new Host();

        host.Type(typed);
        host.Press(PhysicalKey.Enter);

        Assert.Equal(["Enter a page number from 1 to 12."], host.Refused);
        Assert.Empty(host.Requested);
        Assert.Equal(3, host.Field.Page);

        // What was typed stays, selected, so the next number replaces it; Esc brings the page back.
        Assert.Equal(typed, host.Box.Text);
        Assert.Equal(typed, host.Box.SelectedText);
        host.Press(PhysicalKey.Escape);
        Assert.Equal("3", host.Box.Text);
    }

    [AvaloniaFact]
    public void TheButtonsRunPreviousAndNext()
    {
        var host = new Host(page: 2, count: 3);
        Assert.Equal(new Size(26, 20), host.Previous.Bounds.Size);
        Assert.True(host.Previous.IsEnabled && host.Next.IsEnabled);

        Click(host.Next);
        Assert.Equal(3, host.Field.Page);
        Assert.Equal("3", host.Box.Text);
        Assert.False(host.Next.IsEnabled);
        Assert.True(ToolTip.GetShowOnDisabled(host.Next));
        Assert.Equal("This is the last page.", Assert.IsType<TooltipContent>(ToolTip.GetTip(host.Next)).Description);

        Click(host.Previous);
        Click(host.Previous);
        Assert.Equal(1, host.Field.Page);
        Assert.True(host.Next.IsEnabled);
        Assert.False(host.Previous.IsEnabled);
        Assert.Equal("This is the first page.", Assert.IsType<TooltipContent>(ToolTip.GetTip(host.Previous)).Description);
        Assert.Equal(["pages.next", "pages.previous", "pages.previous"], host.Invoked);
    }

    [AvaloniaTheory]
    [InlineData("en", "Page number", "Page", "of 12", "Enter a page number from 1 to 12.")]
    [InlineData("de", "Seitenzahl", "Seite", "von 12", "Geben Sie eine Seitenzahl von 1 bis 12 ein.")]
    public void ThePartsAreNamedInTheUiLanguage(string lang, string name, string before, string after, string reason)
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo(lang);
        var host = new Host();

        Assert.Equal(name, ControlAutomationPeer.CreatePeerForElement(host.Box).GetName());
        Assert.Equal("Previous page", AutomationProperties.GetName(host.Previous));
        Assert.Equal("Next page", AutomationProperties.GetName(host.Next));
        Assert.Equal(before, ControlHarness.Part<TextBlock>(host.Field, "PART_Before").Text);
        Assert.Equal(after, ControlHarness.Part<TextBlock>(host.Field, "PART_After").Text);

        host.Type("0");
        host.Press(PhysicalKey.Enter);
        Assert.Equal([reason], host.Refused);
    }

    [AvaloniaFact]
    public void TheFieldIsAsWideAsItsLargestNumber()
    {
        var host = new Host(page: 1, count: 12);
        Assert.Equal(20, host.Box.Bounds.Height, 0.01);
        var width = host.Box.Bounds.Width;
        Assert.InRange(width, 28, 40);

        // Three digits fit, so nothing moves from page 1 to 999, whatever is typed.
        host.Field.PageCount = 999;
        host.Field.Page = 888;
        ControlHarness.Settle(host.Window);
        Assert.Equal(width, host.Box.Bounds.Width, 0.01);
        host.Type("1234567");
        Assert.Equal(width, host.Box.Bounds.Width, 0.01);
        host.Press(PhysicalKey.Escape);

        host.Field.PageCount = 10000;
        ControlHarness.Settle(host.Window);
        Assert.True(host.Box.Bounds.Width > width, "five digits need more room");
    }

    [AvaloniaFact]
    public void TheArrowKeysBelongToTheField()
    {
        var host = new Host();
        host.Type("12");
        for (var i = 0; i < 3; i++)
        {
            host.Press(PhysicalKey.ArrowLeft);
        }

        Assert.True(host.Box.IsFocused);
        Assert.Equal("12", host.Box.Text);
    }
}
