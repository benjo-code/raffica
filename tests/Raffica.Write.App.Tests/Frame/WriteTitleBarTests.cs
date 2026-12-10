using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Xunit;
using static Raffica.WriteApp.Tests.Frame.WriteFrameHelpers;

namespace Raffica.WriteApp.Tests.Frame;

/// <summary>The title bar of the Write window (milestone 1.3.2): the spine label, quick access with the very commands of Home, the chips at the places of the shell and the key tips of the new parts.</summary>
public sealed class WriteTitleBarTests
{
    private static List<Button> QuickButtons(WriteWindow window) => window.Bar.QuickAccess.Children.OfType<Button>().ToList();

    private static CommandDefinition HomeCommand(WriteWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.Single(t => t.Letter == WriteRibbon.HomeLetter).Groups.SelectMany(g => g.Commands).Single(c => c.Id == id);

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public Task QuickAccessAndTheFirstChipStandAtTheShellPlaces(string language) => InLanguageAsync(language, async () =>
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        _ = await OpenCopiesAsync(fixture, window, "a.docx");
        Layout(window);

        var bar = window.Bar;
        var inset = TitleBar.EffectiveInset(bar.LeadingInset, window.WindowState, OperatingSystem.IsMacOS());
        Assert.Equal(SuiteWord.Write, bar.Spine.Word);
        Assert.Equal(WriteStrings.SpineName, bar.Spine.AppName);
        Assert.Equal(WriteStrings.SpineName, AutomationProperties.GetName(bar.Spine));
        Assert.Equal(language == "de" ? "Raffica Write: Startseite" : "Raffica Write: start page", WriteStrings.SpineName);
        Assert.Equal(inset, bar.Spine.TranslatePoint(default, bar)!.Value.X, 0.01);

        Assert.True(bar.ShowQuickAccess);
        var buttons = QuickButtons(window);
        Assert.Equal([WriteCommandIds.Save, WriteCommandIds.Undo, WriteCommandIds.Redo], buttons.Select(b => ((CommandDefinition)b.Tag!).Id).ToArray());
        double[] places = [TitleBarMetrics.SaveX, TitleBarMetrics.UndoX, TitleBarMetrics.RedoX];
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(places[i] + inset, buttons[i].TranslatePoint(default, bar)!.Value.X, 0.01);
            Assert.Equal(28, buttons[i].Bounds.Width, 0.01);

            // One command in Home and in quick access: the very same definition, so its state and reason are the ribbon's.
            Assert.Same(HomeCommand(window, ((CommandDefinition)buttons[i].Tag!).Id), buttons[i].Tag);
        }

        var chip = ChipOf(window, window.Workspace.Active!);
        Assert.Equal(TitleBarMetrics.FirstChipX + inset, chip.TranslatePoint(default, bar)!.Value.X, 0.01);
    });

    [AvaloniaFact]
    public async Task TheTitleBarKeyTipsActInBothApps()
    {
        using var fixture = new WindowFixture { KeyTips = true };
        var window = fixture.Show();
        var tab = (await OpenCopiesAsync(fixture, window, "a.docx"))[0];
        await WholeAsync(window, tab);

        window.KeyTextInput("x");
        await WindowFixture.WaitAsync(() => tab.IsDirty && QuickButtons(window)[0].IsEnabled);

        // The four codes stand on their parts while the first stage is on.
        TapAlt(window);
        Assert.True(window.Ribbon.ShowFieldCodes);
        Assert.Equal("1 2 3", string.Join(" ", QuickButtons(window).Select(BadgeOn)));
        Assert.Equal("S", BadgeOn(window.Ribbon.FileTab!));

        // 1 saves.
        Type(window, PhysicalKey.Digit1);
        Assert.False(window.Ribbon.ShowFieldCodes);
        await WindowFixture.WaitAsync(() => !tab.IsDirty);

        // 2 undoes, 3 redoes.
        window.ActiveView!.Focus();
        window.KeyTextInput("y");
        await WindowFixture.WaitAsync(() => tab.Editor is { CanUndo: true } && tab.IsDirty);
        TapAlt(window);
        Type(window, PhysicalKey.Digit2);
        await WindowFixture.WaitAsync(() => tab.Editor!.CanRedo);
        TapAlt(window);
        Type(window, PhysicalKey.Digit3);
        await WindowFixture.WaitAsync(() => !tab.Editor!.CanRedo);

        // S shows Start.
        TapAlt(window);
        Type(window, PhysicalKey.S);
        Assert.True(window.IsStartShown);
        Assert.Same(window.Start, window.Frame.Document);
    }

    [AvaloniaFact]
    public async Task QuickAccessFollowsTheCommandStates()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var tab = (await OpenCopiesAsync(fixture, window, "a.docx"))[0];
        await WholeAsync(window, tab);

        // A clean document: Save is disabled and says why, in its tooltip (the reason of the rules, as the ribbon's Save says it).
        var save = QuickButtons(window)[0];
        var command = (CommandDefinition)save.Tag!;
        Assert.False(save.IsEnabled);
        var reason = command.CurrentDisabledReason;
        Assert.False(string.IsNullOrEmpty(reason));
        Assert.Equal(reason, Assert.IsType<TooltipContent>(ToolTip.GetTip(save)).Description);

        // Typing makes it enabled, and the reason leaves the tooltip.
        window.KeyTextInput("x");
        await WindowFixture.WaitAsync(() => tab.IsDirty && save.IsEnabled);
        Assert.Null(Assert.IsType<TooltipContent>(ToolTip.GetTip(save)).Description);
    }

    // The whole file is open (typing needs it) and the page has the focus.
    private static async Task WholeAsync(WriteWindow window, Raffica.Write.Documents.WriteTab tab)
    {
        tab.Runner.Start();
        await WindowFixture.WaitAsync(() => tab.Runner.FullModelReady && window.ActiveView is { IsFocused: true });
    }

    private static void TapAlt(WriteWindow window)
    {
        window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        WindowFixture.Pump();
    }

    private static void Type(WriteWindow window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        WindowFixture.Pump();
    }
}
