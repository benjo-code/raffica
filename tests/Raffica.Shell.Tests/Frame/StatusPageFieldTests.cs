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
        public Host(int page = 3, int count = 12, bool deferred = false)
        {
            Field = new StatusPageField { Page = page, PageCount = count, IsDeferred = deferred };
            Field.Previous = new CommandDefinition("pages.previous", "Previous page", "Raffica.Icon.ChevronLeft", "1", () => Field.Page--, EnabledWhen: () => Field.Page > 1, DisabledReason: () => "This is the first page.");
            Field.Next = new CommandDefinition("pages.next", "Next page", "Raffica.Icon.ChevronRight", "2", () => Field.Page++, EnabledWhen: () => Field.Page < Field.PageCount, DisabledReason: () => "This is the last page.");
            Field.PageRequested += p =>
            {
                Requested.Add(p);
                Field.Page = p;
            };
            Field.Refused += Refused.Add;
            After = new Button { Content = "After" };
            var bar = Bar = new StatusBar { ZoomText = "100%" };
            bar.Leading.Add(Field);
            bar.CommandInvoked += c => Invoked.Add(c.Id);
            Window = ControlHarness.Show(new StackPanel { Children = { bar, After } }, ThemeMode.Light);
        }

        public Window Window { get; }

        public StatusPageField Field { get; }

        public Button After { get; }

        public StatusBar Bar { get; }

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

        // A click at a share of the width of the field; its edges left and right of the text take none.
        public void ClickBox(double share)
        {
            var at = Box.TranslatePoint(new Point(Box.Bounds.Width * share, Box.Bounds.Height / 2), Window)!.Value;
            Window.MouseMove(at);
            Window.MouseDown(at, MouseButton.Left);
            ControlHarness.Settle(Window);
            Window.MouseUp(at, MouseButton.Left);
            ControlHarness.Settle(Window);
        }

        // F6 navigation with a document, as in an app: a focus that the bar loses goes there.
        public void AttachRing()
        {
            var document = new Pane { PaneName = "Document", IsDocument = true, Content = new Button { Content = "Page" } };
            ((Panel)Window.Content!).Children.Add(document);
            ControlHarness.Settle(Window);
            _ = new PaneFocus(Window, [document, Bar], Bar);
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

    // Deferred (an app's first frame), the field shows the page as text in the room of the live field and makes neither the box nor the buttons; turning live moves nothing beside it.
    [AvaloniaTheory]
    [InlineData("en", 7, 12)]
    [InlineData("de", 7, 12)]
    [InlineData("en", 1234, 99999)]
    public void ADeferredFieldHoldsTheRoomOfTheLiveOneAndMakesNoBox(string lang, int page, int count)
    {
        ShellStrings.Culture = CultureInfo.GetCultureInfo(lang);
        var host = new Host(page, count, deferred: true);
        var neighbour = new StatusItem { Text = "210 × 297 mm" };
        host.Bar.Leading.Add(neighbour);
        ControlHarness.Settle(host.Window);

        var parts = ControlHarness.Descendants(host.Field).ToList();
        Assert.Empty(parts.OfType<TextBox>());
        Assert.Empty(parts.OfType<StatusItem>());
        Assert.Equal(page.ToString(CultureInfo.InvariantCulture), ControlHarness.Part<TextBlock>(host.Field, "PART_Number").Text);
        var width = host.Field.Bounds.Width;
        var next = neighbour.TranslatePoint(default, host.Window)!.Value;

        host.Field.IsDeferred = false;
        ControlHarness.Settle(host.Window);

        Assert.Equal(page.ToString(CultureInfo.InvariantCulture), host.Box.Text);
        Assert.True(host.Previous.IsVisible && host.Next.IsVisible);
        Assert.Equal(width, host.Field.Bounds.Width, 0.01);
        Assert.Equal(next, neighbour.TranslatePoint(default, host.Window)!.Value);
    }

    [AvaloniaFact]
    public void AClickThatBringsTheFocusSelectsTheNumber()
    {
        var host = new Host(page: 345, count: 999);
        host.After.Focus();
        host.ClickBox(0.25);
        Assert.True(host.Box.IsFocused);
        Assert.Equal("345", host.Box.SelectedText);
        host.Window.KeyTextInput("7");
        Assert.Equal("7", host.Box.Text);
        host.Press(PhysicalKey.Escape);

        // In the field that has the focus a click places the caret as usual.
        Assert.Equal("345", host.Box.Text);
        host.ClickBox(0.75);
        Assert.Equal("", host.Box.SelectedText);
        Assert.Equal(3, host.Box.CaretIndex);
        host.Window.KeyTextInput("6");
        Assert.Equal("3456", host.Box.Text);

        // The focus comes back by another way, then a click is an ordinary one again (far from the last one, which would make it a double click).
        host.After.Focus();
        host.Box.Focus(NavigationMethod.Tab);
        host.ClickBox(0.25);
        Assert.Equal("", host.Box.SelectedText);
    }

    // The two commands can only change where the first or the last page is reached or left: a page turned in between asks them nothing.
    [AvaloniaFact]
    public void ATurnedPageAsksTheCommandsOnlyAtTheEnds()
    {
        var host = new Host(page: 5);
        var asked = 0;
        var (previous, next) = (host.Field.Previous!, host.Field.Next!);
        host.Field.Previous = previous with { EnabledWhen = () => Ask(previous) };
        host.Field.Next = next with { EnabledWhen = () => Ask(next) };
        asked = 0;

        foreach (var page in new[] { 6, 7, 2, 11 })
        {
            host.Field.Page = page;
            Assert.Equal($"{page}", host.Box.Text);
        }

        Assert.Equal(0, asked);
        host.Field.Page = 12;
        Assert.NotEqual(0, asked);
        Assert.False(host.Next.IsEnabled);
        host.Field.Page = 1;
        Assert.True(host.Next.IsEnabled);
        Assert.False(host.Previous.IsEnabled);
        host.Field.Page = 2;
        Assert.True(host.Previous.IsEnabled);

        // Another number of pages moves the end.
        host.Field.Page = 12;
        host.Field.PageCount = 20;
        Assert.True(host.Next.IsEnabled);

        bool Ask(CommandDefinition command)
        {
            asked++;
            return command.IsEnabled;
        }
    }

    [AvaloniaTheory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AtTheLastAndTheFirstPageTheFocusGoesToTheNumber(bool next, bool inRing)
    {
        var host = new Host(page: 2, count: 3);
        if (inRing)
        {
            host.AttachRing();
        }

        var button = next ? host.Next : host.Previous;
        button.Focus(NavigationMethod.Tab);
        host.Press(PhysicalKey.Enter);

        Assert.False(button.IsEnabled);
        Assert.True(host.Box.IsFocused);
        Assert.Equal(next ? "3" : "1", host.Box.SelectedText);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AButtonThatIsOffAndOnAgainInOneTurnKeepsTheFocus(bool inRing)
    {
        // Another document: its page arrives before its number of pages.
        var host = new Host(page: 4, count: 5);
        if (inRing)
        {
            host.AttachRing();
        }

        host.Next.Focus(NavigationMethod.Tab);
        host.Field.Page = 8;
        Assert.False(host.Next.IsEnabled);
        host.Field.PageCount = 20;
        ControlHarness.Settle(host.Window);

        Assert.True(host.Next.IsFocused);
        Assert.Contains(":focus-visible", host.Next.Classes);
    }

    [AvaloniaFact]
    public void AFocusThatTheAppPlacesMeanwhileIsLeftAlone()
    {
        var host = new Host(page: 2, count: 3);
        host.Next.Focus(NavigationMethod.Tab);
        host.Field.Page = 3;
        host.After.Focus();
        ControlHarness.Settle(host.Window);
        Assert.True(host.After.IsFocused);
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

    [AvaloniaFact]
    public void ARefusalEndsWithTheNextEntryAPageChangeAndLeaving()
    {
        var host = new Host();
        var ended = 0;
        host.Field.RefusalEnded += () => ended++;
        var reason = ShellStrings.StatusPageRefused(12);

        void Refuse()
        {
            host.Type("99");
            host.Press(PhysicalKey.Enter);
            Assert.Equal(reason, host.Refused[^1]);
            Assert.Equal(reason, AutomationProperties.GetHelpText(host.Box));
        }

        void AssertEnded(int times)
        {
            Assert.Equal(times, ended);
            Assert.Equal(ShellStrings.StatusPageAfter(12), AutomationProperties.GetHelpText(host.Box));
        }

        // Nothing was refused yet, so nothing ends.
        host.Type("5");
        host.Press(PhysicalKey.Enter);
        Assert.Equal(0, ended);

        Refuse();
        Assert.Equal(0, ended);
        host.Window.KeyTextInput("4");
        ControlHarness.Settle(host.Window);
        AssertEnded(1);

        Refuse();
        host.Press(PhysicalKey.Escape);
        AssertEnded(2);

        Refuse();
        host.After.Focus();
        ControlHarness.Settle(host.Window);
        AssertEnded(3);

        Refuse();
        host.Field.Page = 8;
        AssertEnded(4);

        // The same number refused again: the first refusal ends, so the second one is told anew.
        Refuse();
        host.Press(PhysicalKey.Enter);
        Assert.Equal(5, ended);
        Assert.Equal(reason, AutomationProperties.GetHelpText(host.Box));
    }

    [AvaloniaFact]
    public void AClickOnAPageButtonGivesTheKeyboardBackAlsoWhenItTurnsOff()
    {
        var host = new Host(page: 11);
        var released = 0;
        host.Bar.FocusReleased += () => released++;

        void ClickNext()
        {
            ControlHarness.SettleFrame(host.Window);
            var at = host.Next.TranslatePoint(new Point(host.Next.Bounds.Width / 2, host.Next.Bounds.Height / 2), host.Window)!.Value;
            host.Window.MouseDown(at, MouseButton.Left);
            host.Window.MouseUp(at, MouseButton.Left);
            ControlHarness.Settle(host.Window);
        }

        // The click reaches the last page, which turns the button off: its focus goes to the number first, and is the document's all the same.
        ClickNext();
        Assert.Equal(12, host.Field.Page);
        Assert.False(host.Next.IsEnabled);
        Assert.Equal(1, released);

        // The number keeps the keyboard the pointer gave it.
        host.ClickBox(0.5);
        Assert.True(host.Box.IsFocused);
        Assert.Equal(1, released);
    }
}
