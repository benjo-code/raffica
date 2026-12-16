using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

public sealed class FieldCodeInputTests
{
    [AvaloniaFact]
    public void BareAltShowsTabLettersAndTheHint()
    {
        var f = FieldCodeFixture.Create();
        Assert.Null(f.Status.Hint);

        f.Alt();

        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
        Assert.True(f.Ribbon.ShowFieldCodes);
        Assert.Equal(ShellStrings.FieldCodeHint, f.Status.Hint);
        Assert.Equal(["H", "N", "R", "W"], f.BadgeTexts().Where(t => t.Length == 1 && char.IsLetter(t[0]) && t != "Q").Order().ToList());
        Assert.Contains("Q", f.BadgeTexts());
    }

    [AvaloniaFact]
    public void TabLetterThenCodeRunsTheCommand()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        f.TypeCode("H");

        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
        Assert.Contains("B", f.BadgeTexts());
        Assert.Contains("AL", f.BadgeTexts());
        Assert.Contains("1", f.BadgeTexts());

        f.TypeCode("B");

        Assert.Equal(["bold"], f.Invoked);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.Null(f.Status.Hint);
        Assert.Empty(f.Badges);
    }

    [AvaloniaFact]
    public void ATabLetterShowsThatTabAndItsCodes()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        f.TypeCode("N");

        Assert.Equal("Insert", f.Ribbon.ActiveTab!.Name);
        Assert.Contains("BP", f.BadgeTexts());
        Assert.DoesNotContain("AL", f.BadgeTexts());

        f.TypeCode("PI");
        Assert.Equal(["picture"], f.Invoked);
    }

    [AvaloniaFact]
    public void ACompletedCodeIsNotTypedIntoTheTextBox()
    {
        var f = FieldCodeFixture.Create();
        ControlHarness.KeyboardFocus(f.Window, f.Box);
        f.Alt();
        f.TypeCode("H");
        f.TypeCode("B");

        Assert.Equal(["bold"], f.Invoked);
        Assert.True(string.IsNullOrEmpty(f.Box.Text));

        // The mode is over: ordinary typing reaches the box again.
        f.Type(Key.X, PhysicalKey.X, "x");
        Assert.Equal("x", f.Box.Text);
    }

    [AvaloniaFact]
    public void AltPlusAnotherKeyIsAnOrdinaryShortcut()
    {
        var f = FieldCodeFixture.Create();
        var log = f.WatchKeys();
        var shortcuts = new List<Key>();
        f.Window.KeyDown += (_, e) => shortcuts.Add(e.Key);

        f.AltDown();
        f.Press(Key.F, PhysicalKey.F, RawInputModifiers.Alt);
        f.AltUp();

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.Contains(Key.F, shortcuts);
        Assert.All(log, entry => Assert.False(entry.Handled, $"{entry.Kind} {entry.Key} must stay unhandled"));
    }

    [AvaloniaFact]
    public void AltGrOnWindowsTypesTheCharacter()
    {
        // German layout: AltGr arrives as LeftCtrl down + RightAlt down, then the character as text input.
        var f = FieldCodeFixture.Create();
        ControlHarness.KeyboardFocus(f.Window, f.Box);
        var log = f.WatchKeys();

        f.Window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, null);
        f.Window.KeyPress(Key.RightAlt, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.AltRight, null);
        f.Window.KeyPress(Key.Q, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.Q, "@");
        f.Window.KeyTextInput("@");
        f.Window.KeyRelease(Key.Q, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.Q, "@");
        f.Window.KeyRelease(Key.RightAlt, RawInputModifiers.Control, PhysicalKey.AltRight, null);
        f.Window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        ControlHarness.Settle(f.Window);

        Assert.Equal("@", f.Box.Text);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.Null(f.Status.Hint);
        Assert.All(log, entry => Assert.False(entry.Handled, $"{entry.Kind} {entry.Key} must stay unhandled"));
    }

    [AvaloniaFact]
    public void AltGrPressedAndReleasedAloneDoesNotEnterTheMode()
    {
        var f = FieldCodeFixture.Create();
        var log = f.WatchKeys();

        f.Window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.ControlLeft, null);
        f.Window.KeyPress(Key.RightAlt, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.AltRight, null);
        f.Window.KeyRelease(Key.RightAlt, RawInputModifiers.Control, PhysicalKey.AltRight, null);
        f.Window.KeyRelease(Key.LeftCtrl, RawInputModifiers.None, PhysicalKey.ControlLeft, null);
        ControlHarness.Settle(f.Window);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);
        Assert.All(log, entry => Assert.False(entry.Handled));
    }

    [AvaloniaFact]
    public void AltGrOnLinuxSendsNoCtrlButTheCharacterStillCountsAsAnotherKey()
    {
        var f = FieldCodeFixture.Create();
        ControlHarness.KeyboardFocus(f.Window, f.Box);

        f.Window.KeyPress(Key.RightAlt, RawInputModifiers.Alt, PhysicalKey.AltRight, null);
        f.Window.KeyTextInput("€");
        f.Window.KeyRelease(Key.RightAlt, RawInputModifiers.None, PhysicalKey.AltRight, null);
        ControlHarness.Settle(f.Window);

        Assert.Equal("€", f.Box.Text);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
    }

    [AvaloniaFact]
    public void ARepeatedAltDownAfterTheCharacterDoesNotRearmTheMode()
    {
        var f = FieldCodeFixture.Create();
        ControlHarness.KeyboardFocus(f.Window, f.Box);

        f.Window.KeyPress(Key.RightAlt, RawInputModifiers.Alt, PhysicalKey.AltRight, null);
        f.Window.KeyTextInput("@");
        f.Window.KeyPress(Key.RightAlt, RawInputModifiers.Alt, PhysicalKey.AltRight, null);
        f.Window.KeyRelease(Key.RightAlt, RawInputModifiers.None, PhysicalKey.AltRight, null);
        ControlHarness.Settle(f.Window);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
    }

    [AvaloniaFact]
    public void EscStepsBackAndLeavesTheMode()
    {
        var f = FieldCodeFixture.Create();
        var log = f.WatchKeys();
        f.Alt();
        f.TypeCode("H");
        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);

        f.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
        Assert.Null(f.Ribbon.FieldCodeTabLetter);
        Assert.True(f.Ribbon.ShowFieldCodes);

        f.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.Null(f.Status.Hint);
        Assert.Empty(f.Badges);
        Assert.Contains(log, e => e is { Kind: FieldCodeFixture.RoutedEventKind.Down, Key: Key.Escape, Handled: true });
    }

    [AvaloniaFact]
    public void FieldCodesPeekTheBandWhenTabsOnly()
    {
        var f = FieldCodeFixture.Create();
        f.Ribbon.IsTabsOnly = true;
        ControlHarness.Settle(f.Window);
        var bandRow = ControlHarness.Part<Border>(f.Frame, "PART_BandRow");
        Assert.False(bandRow.IsEffectivelyVisible);

        // Alt and the letter of the tab that is already active: the band peeks all the same, and the command badges stand on it.
        f.Alt();
        Assert.False(f.Ribbon.IsPeeking);
        f.TypeCode("H");

        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
        Assert.True(f.Ribbon.IsPeeking);
        Assert.True(bandRow.IsEffectivelyVisible);
        Assert.Contains("B", f.BadgeTexts());
        Assert.Contains("AL", f.BadgeTexts());
        var bold = ControlHarness.Descendants(f.Ribbon.Band).OfType<RibbonButton>().Single(b => b.Definition.Id == "bold");
        Assert.True(bold.IsEffectivelyVisible);
        Assert.Equal("B", FieldCodeFixture.BadgeFor(bold).Text);

        // Esc twice ends both: back to the tab letters (the band goes with the chosen tab), then out of the mode.
        f.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
        Assert.False(f.Ribbon.IsPeeking);
        f.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.IsPeeking);
        Assert.False(bandRow.IsEffectivelyVisible);

        // Another tab peeks too, and a command run ends the peek.
        f.Alt();
        f.TypeCode("N");
        Assert.Equal("Insert", f.Ribbon.ActiveTab!.Name);
        Assert.True(f.Ribbon.IsPeeking);
        f.TypeCode("PI");
        Assert.Equal(["picture"], f.Invoked);
        Assert.False(f.Ribbon.IsPeeking);
        Assert.False(bandRow.IsEffectivelyVisible);
    }

    public enum PeekEnding
    {
        AltAgain,
        F10Again,
        Tab,
        Deactivation,
    }

    // The band that the key tips let peek goes when the key tips end, however they end (as in Office), not only through Esc.
    [AvaloniaTheory]
    [InlineData(PeekEnding.AltAgain)]
    [InlineData(PeekEnding.F10Again)]
    [InlineData(PeekEnding.Tab)]
    [InlineData(PeekEnding.Deactivation)]
    public void ThePeekOfTheKeyTipsEndsWithThem(PeekEnding ending)
    {
        var f = FieldCodeFixture.Create();
        f.Ribbon.IsTabsOnly = true;
        ControlHarness.Settle(f.Window);
        f.Alt();
        f.TypeCode("N");
        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
        Assert.True(f.Ribbon.IsPeeking);

        switch (ending)
        {
            case PeekEnding.AltAgain:
                f.Alt();
                break;
            case PeekEnding.F10Again:
                f.Press(Key.F10, PhysicalKey.F10);
                break;
            case PeekEnding.Tab:
                f.Press(Key.Tab, PhysicalKey.Tab);
                break;
            default:
                f.Deactivate();
                break;
        }

        ControlHarness.Settle(f.Window);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.IsPeeking);
        Assert.False(ControlHarness.Part<Border>(f.Frame, "PART_BandRow").IsEffectivelyVisible);

        // A peek the user starts afterwards with a click is the ribbon's: the next key-tip session's Esc does not end it.
        var insert = Avalonia.VisualExtensions.TranslatePoint(f.TabButton("N"), new Avalonia.Point(10, 10), f.Window)!.Value;
        f.Window.MouseDown(insert, MouseButton.Left);
        f.Window.MouseUp(insert, MouseButton.Left);
        ControlHarness.Settle(f.Window);
        Assert.True(f.Ribbon.IsPeeking);
        f.Alt();
        f.Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.True(f.Ribbon.IsPeeking);
    }

    [AvaloniaFact]
    public void F10Works()
    {
        var f = FieldCodeFixture.Create();

        f.Press(Key.F10, PhysicalKey.F10);
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
        Assert.NotEmpty(f.Badges);

        f.Press(Key.F10, PhysicalKey.F10);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);

        // Shift+F10 is the context-menu key, not a field-code key.
        f.Press(Key.F10, PhysicalKey.F10, RawInputModifiers.Shift);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
    }

    public enum Ending
    {
        PointerPress,
        Deactivation,
        DialogOpens,
        TabChange,
    }

    [AvaloniaTheory]
    [InlineData(Ending.PointerPress)]
    [InlineData(Ending.Deactivation)]
    [InlineData(Ending.DialogOpens)]
    [InlineData(Ending.TabChange)]
    public void ClickDeactivationAndDialogEndTheMode(Ending ending)
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        f.TypeCode("H");
        Assert.NotEmpty(f.Badges);

        switch (ending)
        {
            case Ending.PointerPress:
                f.Window.MouseDown(new Avalonia.Point(700, 500), MouseButton.Left);
                break;
            case Ending.Deactivation:
                f.Deactivate();
                break;
            case Ending.DialogOpens:
                f.Host.Show(new Dialog { Title = "Dialog", Content = new Button { Content = "OK" } });
                break;
            case Ending.TabChange:
                f.Ribbon.ActiveTab = f.Definition.Tabs[2];
                break;
        }

        ControlHarness.Settle(f.Window);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.Null(f.Status.Hint);
        Assert.Empty(f.Badges);
    }

    [AvaloniaFact]
    public void AltDoesNotEnterTheModeWhileADialogIsOpen()
    {
        var f = FieldCodeFixture.Create();
        f.Host.Show(new Dialog { Title = "Dialog", Content = new Button { Content = "OK" } });
        ControlHarness.Settle(f.Window);

        f.Alt();
        f.Press(Key.F10, PhysicalKey.F10);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);
    }

    [AvaloniaFact]
    public void AltKeyEventsAreHandled()
    {
        var f = FieldCodeFixture.Create();
        var log = f.WatchKeys();

        // A bare Alt: the press is still undecided and passes; the release enters the mode and is consumed (no system menu).
        f.Alt();
        Assert.Equal([(FieldCodeFixture.RoutedEventKind.Down, Key.LeftAlt, false), (FieldCodeFixture.RoutedEventKind.Up, Key.LeftAlt, true)], log);

        // Alt again ends the mode: now both the press and its release are consumed.
        log.Clear();
        f.Alt();
        Assert.Equal([(FieldCodeFixture.RoutedEventKind.Down, Key.LeftAlt, true), (FieldCodeFixture.RoutedEventKind.Up, Key.LeftAlt, true)], log);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
    }

    [AvaloniaFact]
    public void ARepeatedAltDownWhileHeldIsTreatedLikeTheFirstOne()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        var log = f.WatchKeys();

        f.AltDown();
        f.AltDown();
        f.AltDown();
        f.AltUp();

        Assert.All(log.Where(e => e.Kind == FieldCodeFixture.RoutedEventKind.Down), e => Assert.True(e.Handled));
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        f.Alt();
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
    }

    [AvaloniaFact]
    public void TheNextBareAltEntersAgainAfterTheWindowLostTheFocusMidPress()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);

        // Alt ends the mode and its release is swallowed. The user Alt+Tabs away, so that release never arrives.
        f.AltDown();
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        f.DeactivateAndReactivate();

        f.Alt();

        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
        Assert.True(f.Ribbon.ShowFieldCodes);
    }

    [AvaloniaFact]
    public void TheNextBareAltEntersAgainAfterTheWindowLostTheFocusWhileAltWasHeld()
    {
        var f = FieldCodeFixture.Create();

        // Alt down, then Alt+Tab: the release goes to the other window.
        f.AltDown();
        f.DeactivateAndReactivate();

        f.Alt();

        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
    }

    [AvaloniaFact]
    public void DetachRestoresNormalKeys()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        Assert.NotEmpty(f.Badges);
        var log = f.WatchKeys();

        f.Attachment.Dispose();

        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.Null(f.Status.Hint);
        Assert.Empty(f.Badges);

        f.Alt();
        f.Press(Key.F10, PhysicalKey.F10);
        f.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.NotEmpty(log);
        Assert.All(log, e => Assert.False(e.Handled));
    }

    private static void TakeF6AndCtrlK(Window window) =>
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F6 || (e.Key == Key.K && e.KeyModifiers == KeyModifiers.Control))
            {
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

    // Tunnel handlers of one element run in reverse order of registration; the shell must not depend on that, so both orders are tried.
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void F6AndCtrlKEndTheMode(bool ctrlK, bool takenBeforeAttach)
    {
        var f = FieldCodeFixture.Create();
        ControlHarness.KeyboardFocus(f.Window, f.Box);

        // A handler of the window takes F6 / Ctrl+K on the way down (as the pane ring and the search shortcut do).
        if (takenBeforeAttach)
        {
            f.ReattachAfter(TakeF6AndCtrlK);
        }
        else
        {
            TakeF6AndCtrlK(f.Window);
        }

        f.Alt();
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);

        if (ctrlK)
        {
            f.Press(Key.K, PhysicalKey.K, RawInputModifiers.Control);
        }
        else
        {
            f.Press(Key.F6, PhysicalKey.F6);
        }

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(f.Ribbon.ShowFieldCodes);
        Assert.Null(f.Status.Hint);
        Assert.Empty(f.Badges);

        // The typed letter is an ordinary character now: it reaches the box and does not switch the ribbon tab.
        f.Type(Key.N, PhysicalKey.N, "n");
        Assert.Equal("n", f.Box.Text);
        Assert.Equal(f.Definition.Tabs[0], f.Ribbon.ActiveTab);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AltPlusAKeyThatAnotherHandlerTookIsStillAShortcut(bool takenBeforeAttach)
    {
        var f = FieldCodeFixture.Create();
        void Take(Window window) => window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F)
            {
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        if (takenBeforeAttach)
        {
            f.ReattachAfter(Take);
        }
        else
        {
            Take(f.Window);
        }

        f.AltDown();
        f.Press(Key.F, PhysicalKey.F, RawInputModifiers.Alt);
        f.AltUp();

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);
    }

    private static FieldCodeFixture InPasteMenu()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        f.TypeCode("H");
        f.TypeCode("V");
        return f;
    }

    [AvaloniaFact]
    public void AMenuCommandOpensItsMenuWithTheItemCodes()
    {
        var f = InPasteMenu();
        var flyout = f.PasteFlyout();

        Assert.Equal(FieldCodeStage.MenuItems, f.Session.Stage);
        Assert.True(flyout.IsOpen);
        Assert.Equal(["K", "T"], FieldCodeFixture.MenuBadgeTexts(flyout));

        // The command badges are gone while the menu items show their codes; the hint stays.
        Assert.DoesNotContain("AL", f.BadgeTexts());
        Assert.DoesNotContain("B", f.BadgeTexts());
        Assert.DoesNotContain("V", f.BadgeTexts());
        Assert.Equal(ShellStrings.FieldCodeHint, f.Status.Hint);
    }

    [AvaloniaFact]
    public void EscClosesTheMenuAndGoesBackToTheCommandCodes()
    {
        var f = InPasteMenu();
        var flyout = f.PasteFlyout();

        f.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
        Assert.False(flyout.IsOpen);
        Assert.Contains("AL", f.BadgeTexts());
        Assert.Contains("V", f.BadgeTexts());
        Assert.Empty(FieldCodeFixture.MenuBadgeTexts(flyout));
    }

    [AvaloniaFact]
    public void TypingAnItemCodeRunsTheItemAndClosesTheMenu()
    {
        var f = InPasteMenu();
        var flyout = f.PasteFlyout();

        f.TypeCode("T");

        Assert.Equal(["paste.text"], f.Invoked);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(flyout.IsOpen);
        Assert.Empty(f.Badges);
        Assert.Empty(FieldCodeFixture.MenuBadgeTexts(flyout));
        Assert.Null(f.Status.Hint);
    }

    [AvaloniaTheory]
    [InlineData("alt")]
    [InlineData("click")]
    [InlineData("deactivate")]
    public void AnyOtherEndOfTheModeClosesTheMenu(string how)
    {
        var f = InPasteMenu();
        var flyout = f.PasteFlyout();

        switch (how)
        {
            case "alt":
                f.Alt();
                break;
            case "click":
                f.Window.MouseDown(new Avalonia.Point(700, 500), MouseButton.Left);
                break;
            default:
                f.Deactivate();
                break;
        }

        ControlHarness.Settle(f.Window);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.False(flyout.IsOpen);
        Assert.Empty(f.Badges);
    }

    [AvaloniaFact]
    public void TheMenuIsAnOrdinaryMenuAgainAfterTheMode()
    {
        var f = InPasteMenu();
        var flyout = f.PasteFlyout();
        Assert.Equal(FlyoutShowMode.Transient, flyout.ShowMode);

        f.TypeCode("K");

        Assert.Equal(FlyoutShowMode.Standard, flyout.ShowMode);
        Assert.Equal(["paste.keep"], f.Invoked);
    }

    [AvaloniaFact]
    public void TheMenuClosingByItselfEndsTheMode()
    {
        var f = InPasteMenu();

        f.PasteFlyout().Hide();
        ControlHarness.Settle(f.Window);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);
        Assert.Null(f.Status.Hint);
    }

    [AvaloniaFact]
    public void TheModeDoesNotStartWhileTheRibbonIsNotOnScreen()
    {
        var f = FieldCodeFixture.Create();
        ControlHarness.KeyboardFocus(f.Window, f.Box);

        // As in the start view: the tab row and the band are taken out of the frame.
        f.Frame.TabRow = null;
        f.Frame.Band = null;
        ControlHarness.Settle(f.Window);

        f.Alt();
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        f.Press(Key.F10, PhysicalKey.F10);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        f.Type(Key.N, PhysicalKey.N, "n");

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Null(f.Status.Hint);
        Assert.Empty(f.Badges);
        Assert.Equal("n", f.Box.Text);
        Assert.Equal(f.Definition.Tabs[0], f.Ribbon.ActiveTab);

        // The ribbon comes back: the codes work again.
        f.Frame.TabRow = f.Ribbon.TabRow;
        f.Frame.Band = f.Ribbon.Band;
        ControlHarness.Settle(f.Window);
        f.Alt();
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
    }

    [AvaloniaFact]
    public void TheModeEndsAtTheNextKeyWhenTheRibbonLeftTheScreen()
    {
        var f = FieldCodeFixture.Create();
        ControlHarness.KeyboardFocus(f.Window, f.Box);
        f.Alt();
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);

        // The last document tab closes: the start view replaces the ribbon while the mode is on.
        f.Frame.TabRow = null;
        f.Frame.Band = null;
        ControlHarness.Settle(f.Window);
        f.Type(Key.N, PhysicalKey.N, "n");

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);
        Assert.Equal("n", f.Box.Text);
        Assert.Equal(f.Definition.Tabs[0], f.Ribbon.ActiveTab);
    }

    [AvaloniaFact]
    public void WithADialogOpenABareAltAndF10AreStillConsumedSoTheSystemMenuStaysShut()
    {
        var f = FieldCodeFixture.Create();
        f.Host.Show(new Dialog { Title = "Dialog", Content = new Button { Content = "OK" } });
        ControlHarness.Settle(f.Window);
        var log = f.WatchKeys();

        f.Alt();
        Assert.Equal([(FieldCodeFixture.RoutedEventKind.Down, Key.LeftAlt, false), (FieldCodeFixture.RoutedEventKind.Up, Key.LeftAlt, true)], log);

        log.Clear();
        f.Press(Key.F10, PhysicalKey.F10);
        Assert.Equal([(FieldCodeFixture.RoutedEventKind.Down, Key.F10, true), (FieldCodeFixture.RoutedEventKind.Up, Key.F10, true)], log);
        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);

        // Alt with another key stays an ordinary shortcut: nothing of it is consumed.
        log.Clear();
        f.AltDown();
        f.Press(Key.F, PhysicalKey.F, RawInputModifiers.Alt);
        f.AltUp();
        Assert.All(log, entry => Assert.False(entry.Handled, $"{entry.Kind} {entry.Key} must stay unhandled"));
    }

    [AvaloniaFact]
    public void F10IsConsumedOnTheWayUpToo()
    {
        var f = FieldCodeFixture.Create();
        var log = f.WatchKeys();

        f.Press(Key.F10, PhysicalKey.F10);

        Assert.Equal([(FieldCodeFixture.RoutedEventKind.Down, Key.F10, true), (FieldCodeFixture.RoutedEventKind.Up, Key.F10, true)], log);

        // Shift+F10 is no field-code key: neither of its events is consumed.
        log.Clear();
        f.Press(Key.F10, PhysicalKey.F10, RawInputModifiers.Shift);
        Assert.All(log, entry => Assert.False(entry.Handled));
    }

    private static bool FocusIsInside(FieldCodeFixture f, Control container) =>
        f.Window.FocusManager!.GetFocusedElement() is Avalonia.Visual focused && container.IsVisualAncestorOf(focused);

    [AvaloniaFact]
    public void QFocusesTheSearchFieldAndEndsTheMode()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();

        f.TypeCode("Q");

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);
        Assert.Null(f.Status.Hint);
        Assert.True(FocusIsInside(f, f.Search));

        // The letter was a field code, not text: the search box stays empty.
        Assert.All(ControlHarness.Descendants(f.Search).OfType<TextBox>(), box => Assert.True(string.IsNullOrEmpty(box.Text)));
    }

    [AvaloniaTheory]
    [InlineData("6")]
    [InlineData("7")]
    public void SixAndSevenFocusThePanes(string code)
    {
        var f = FieldCodeFixture.Create();
        f.Alt();

        f.TypeCode(code);

        Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        Assert.Empty(f.Badges);
        Assert.True(FocusIsInside(f, code == "6" ? f.Left : f.Right));
        Assert.False(FocusIsInside(f, code == "6" ? f.Right : f.Left));
    }

    [AvaloniaFact]
    public void TargetCodesOnlyWorkAndShowInTheTabLetterStage()
    {
        var f = FieldCodeFixture.Create();
        f.Alt();
        f.TypeCode("H");

        Assert.DoesNotContain("Q", f.BadgeTexts());
        Assert.DoesNotContain("7", f.BadgeTexts());
        f.TypeCode("Q");

        // Q is not a code of the Home tab: nothing happened and the mode is still on.
        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
        Assert.False(FocusIsInside(f, f.Search));
    }

    [AvaloniaFact]
    public void TheTitleBarCodesActAtTheCommandLevel()
    {
        // File (S) and quick access (1, 2, 3) are codes of the first level only. After a tab letter the same characters are read as codes of that tab: each starts or completes a
        // command of the tab, or is refused (nothing runs, the mode stays on), and none reaches the title bar.
        var acted = new List<string>();
        string[] codes = ["S", "1", "2", "3"];
        var f = FieldCodeFixture.Create(targets: [.. codes.Select(code => new FieldCodeTarget(code, () => acted.Add(code)))]);
        var parts = codes.Select(code => new Button { Content = code }).ToList();
        for (var i = 0; i < codes.Length; i++)
        {
            FieldCodeBadge.SetCode(parts[i], codes[i]);
        }

        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
        row.Children.AddRange(parts);
        f.Frame.TitleBar = row;
        ControlHarness.Settle(f.Window);

        foreach (var code in codes)
        {
            f.Alt();
            f.TypeCode(code);
            Assert.Equal(code, acted[^1]);
            Assert.Equal(FieldCodeStage.Off, f.Session.Stage);
        }

        acted.Clear();
        f.Alt();
        f.TypeCode("N");
        Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
        Assert.All(parts, part => Assert.False(FieldCodeBadge.GetHasBadge(part)));

        // No command of Insert starts with a digit: refused.
        foreach (var code in codes[1..])
        {
            f.TypeCode(code);
            Assert.Equal(FieldCodeStage.CommandCodes, f.Session.Stage);
            Assert.Equal("", f.Session.Typed);
        }

        // On Home S starts the codes ST, SU and SB: it waits for the second character, and SU runs the command.
        f.Press(Key.Escape, PhysicalKey.Escape);
        f.TypeCode("H");
        f.TypeCode("S");
        Assert.Equal("S", f.Session.Typed);
        f.TypeCode("U");
        Assert.Equal(["sup"], f.Invoked);
        Assert.Empty(acted);
    }

    [AvaloniaFact]
    public void WithoutTargetsNoBadgeAppearsThatDoesNothing()
    {
        var f = FieldCodeFixture.Create(targets: []);
        f.Alt();

        Assert.DoesNotContain("Q", f.BadgeTexts());
        Assert.DoesNotContain("6", f.BadgeTexts());
        Assert.DoesNotContain("7", f.BadgeTexts());

        f.TypeCode("Q");
        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
        Assert.False(FocusIsInside(f, f.Search));
    }

    [AvaloniaFact]
    public void ATargetWhosePaneIsClosedHasNoBadgeAndNoEffect()
    {
        var f = FieldCodeFixture.Create();
        f.Right.IsOpen = false;
        ControlHarness.Settle(f.Window);
        f.Alt();

        Assert.DoesNotContain("7", f.BadgeTexts());
        f.TypeCode("7");

        Assert.Equal(FieldCodeStage.TabLetters, f.Session.Stage);
    }

    [AvaloniaTheory]
    [InlineData("H")]
    [InlineData("N")]
    public void ATargetCodeThatIsATabLetterIsRejected(string code)
    {
        var f = FieldCodeFixture.Create();
        f.Attachment.Dispose();

        var ex = Assert.Throws<ArgumentException>(() =>
            FieldCodeInput.Attach(f.Window, f.Session, f.Ribbon, f.Status, [new FieldCodeTarget(code, () => { })]));
        Assert.Contains(code, ex.Message);
    }

    [AvaloniaFact]
    public void MalformedAndDuplicateTargetCodesAreRejected()
    {
        var f = FieldCodeFixture.Create();
        f.Attachment.Dispose();

        Assert.Throws<ArgumentException>(() => FieldCodeInput.Attach(f.Window, f.Session, f.Ribbon, f.Status, [new FieldCodeTarget("QQ", () => { })]));
        Assert.Throws<ArgumentException>(() => FieldCodeInput.Attach(f.Window, f.Session, f.Ribbon, f.Status, [new FieldCodeTarget("q", () => { })]));
        Assert.Throws<ArgumentException>(() => FieldCodeInput.Attach(f.Window, f.Session, f.Ribbon, f.Status, [new FieldCodeTarget("Q", () => { }), new FieldCodeTarget("Q", () => { })]));
    }
}
