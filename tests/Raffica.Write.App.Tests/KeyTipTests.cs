using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Documents;
using Raffica.Write.Settings;
using Xunit;

namespace Raffica.WriteApp.Tests;

/// <summary>The Alt key tips of the Write window: a bare Alt shows the letters of the ribbon tabs, a letter and the digits of a command run it; the Mac has none.</summary>
public sealed class KeyTipTests
{
    private static async Task<(WindowFixture Fixture, WriteWindow Window)> OpenAsync(bool? keyTips = true)
    {
        var fixture = new WindowFixture { KeyTips = keyTips };
        var window = fixture.Show();
        _ = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Poi)).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        return (fixture, window);
    }

    private static void TapAlt(WriteWindow window)
    {
        window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        WindowFixture.Pump();
    }

    private static void Type(WriteWindow window, params PhysicalKey[] keys)
    {
        foreach (var key in keys)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            WindowFixture.Pump();
        }
    }

    [AvaloniaFact]
    public async Task ABareAltShowsTheKeyTips()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;

        TapAlt(window);

        Assert.True(window.Ribbon.ShowFieldCodes);
        Assert.NotNull(window.Status.Hint);
    }

    [AvaloniaFact]
    public async Task ATabLetterAndACommandCodeRunTheCommand()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;

        TapAlt(window);
        Type(window, PhysicalKey.R);
        Assert.Equal(WriteRibbon.ReferencesLetter, window.Ribbon.ActiveTab!.Letter);

        Type(window, PhysicalKey.Escape, PhysicalKey.V, PhysicalKey.Digit2, PhysicalKey.Digit2);

        Assert.False(window.Ribbon.ShowFieldCodes);
        Assert.Equal(WriteView.Writing, window.ActiveView!.Mode);
    }

    [AvaloniaFact]
    public async Task TheKeysOfTheModeNeverReachTheText()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;
        var tab = window.Workspace.Active!;
        var revision = tab.Docx.Model.Edits.Revision;

        TapAlt(window);
        Type(window, PhysicalKey.R);
        window.KeyTextInput("r");
        Type(window, PhysicalKey.Escape, PhysicalKey.Escape);

        Assert.False(window.Ribbon.ShowFieldCodes);
        Assert.Equal(revision, tab.Docx.Model.Edits.Revision);
    }

    [AvaloniaFact]
    public async Task QMovesToTheCommandSearch()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;

        TapAlt(window);
        Type(window, PhysicalKey.Q);

        Assert.True(window.TitleSearch.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task SixMovesToTheOutlineWhileItIsOpen()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;
        Assert.True(window.RunCommand(Raffica.Write.Commands.WriteCommandIds.Outline));
        WindowFixture.Pump();
        window.ActiveView!.Focus();
        WindowFixture.Pump();

        TapAlt(window);
        Type(window, PhysicalKey.Digit6);

        Assert.True(window.OutlineHost!.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task SevenMovesToTheRightPaneWhileItIsOpen()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;
        Assert.True(window.RunCommand(Raffica.Write.Commands.WriteCommandIds.SectionsPane));
        WindowFixture.Pump();
        window.ActiveView!.Focus();
        WindowFixture.Pump();

        TapAlt(window);
        Type(window, PhysicalKey.Digit7);

        Assert.True(window.FormattingHost!.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task AltWithAnotherKeyIsNoKeyTipMode()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;

        window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        window.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.Alt);
        window.KeyReleaseQwerty(PhysicalKey.Q, RawInputModifiers.Alt);
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        WindowFixture.Pump();

        Assert.False(window.Ribbon.ShowFieldCodes);
        // Alt+Q is the command search except on the Mac, which has Cmd+K there (Option types characters).
        Assert.Equal(!OperatingSystem.IsMacOS(), window.TitleSearch.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task AWindowWithoutKeyTipsLeavesAltAlone()
    {
        var (fixture, window) = await OpenAsync(keyTips: false);
        using var owned = fixture;

        TapAlt(window);

        Assert.False(window.HasKeyTips);
        Assert.False(window.Ribbon.ShowFieldCodes);
    }

    [AvaloniaFact]
    public void TheDefaultIsKeyTipsExceptOnTheMac()
    {
        using var fixture = new WindowFixture();

        Assert.Equal(!OperatingSystem.IsMacOS(), fixture.Show().HasKeyTips);
    }
}
