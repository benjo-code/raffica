using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Raffica.Pdf.Commands;
using Raffica.Pdf.Documents;
using Raffica.Pdf.Tests.Annotating;
using Raffica.Pdf.Tests.Viewing;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Xunit;
using static Raffica.Pdf.Tests.Frame.PdfFrameHelpers;

namespace Raffica.Pdf.Tests.Frame;

/// <summary>
/// The title bar of the PDF window (milestone 1.3.2): the spine label, quick access with the very commands of Home, the chips at the places of the shell and the key tips of the new parts,
/// at the same places and with the same codes as in Write.
/// </summary>
public sealed class PdfTitleBarTests
{
    private static List<Button> QuickButtons(PdfWindow window) => window.Bar.QuickAccess.Children.OfType<Button>().ToList();

    private static CommandDefinition HomeCommand(PdfWindow window, string id) =>
        window.Ribbon.Definition!.Tabs.Single(t => t.Letter == PdfRibbon.HomeLetter).Groups.SelectMany(g => g.Commands).Single(c => c.Id == id);

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public Task QuickAccessAndTheFirstChipStandAtTheShellPlaces(string language) => InLanguageAsync(language, async () =>
    {
        using var fixture = WindowFixture.Create();
        var window = fixture.Window;
        _ = await OpenCopiesAsync(fixture, "a.pdf");
        PdfRibbonLayoutTests.Layout(window);

        var bar = window.Bar;
        var inset = TitleBar.EffectiveInset(bar.LeadingInset, window.WindowState, OperatingSystem.IsMacOS());
        Assert.Equal(SuiteWord.Pdf, bar.Spine.Word);
        Assert.Equal(PdfStrings.SpineName, bar.Spine.AppName);
        Assert.Equal(PdfStrings.SpineName, AutomationProperties.GetName(bar.Spine));
        Assert.Equal(language == "de" ? "Raffica PDF: Startseite" : "Raffica PDF: start page", PdfStrings.SpineName);
        Assert.Equal(inset, bar.Spine.TranslatePoint(default, bar)!.Value.X, 0.01);

        Assert.True(bar.ShowQuickAccess);
        var buttons = QuickButtons(window);
        Assert.Equal([PdfCommandIds.Save, PdfCommandIds.Undo, PdfCommandIds.Redo], buttons.Select(b => ((CommandDefinition)b.Tag!).Id).ToArray());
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
        using var copy = new TempCopy("text-rich.pdf");
        using var fixture = WindowFixture.Create(realSave: true, keyTips: true);
        var window = fixture.Window;
        var tab = await window.Flow.OpenAsync(copy.Path) ?? throw new InvalidOperationException("did not open");
        await ViewFixture.WaitAsync(() => window.ActiveView is { FirstSharpPageShown: true });
        await DirtyAsync(window, tab);

        // The four codes stand on their parts while the first stage is on.
        TapAlt(window);
        Assert.True(window.Ribbon.ShowFieldCodes);
        Assert.Equal("1 2 3", string.Join(" ", QuickButtons(window).Select(BadgeOn)));
        Assert.Equal("S", BadgeOn(window.Ribbon.FileTab!));

        // 1 saves.
        Type(window, PhysicalKey.Digit1);
        Assert.False(window.Ribbon.ShowFieldCodes);
        await ViewFixture.WaitAsync(() => !tab.IsDirty);

        // 2 undoes, 3 redoes.
        await DirtyAsync(window, tab);
        TapAlt(window);
        Type(window, PhysicalKey.Digit2);
        await ViewFixture.WaitAsync(() => tab.Annotations.CanRedo);
        TapAlt(window);
        Type(window, PhysicalKey.Digit3);
        await ViewFixture.WaitAsync(() => !tab.Annotations.CanRedo && tab.Annotations.CanUndo);

        // S shows Start.
        TapAlt(window);
        Type(window, PhysicalKey.S);
        Assert.True(window.IsStartShown);
        Assert.Same(window.Start, window.Frame.Document);
    }

    [AvaloniaFact]
    public async Task QuickAccessFollowsTheCommandStates()
    {
        using var copy = new TempCopy("text-rich.pdf");
        using var fixture = WindowFixture.Create(realSave: true);
        var window = fixture.Window;
        var tab = await window.Flow.OpenAsync(copy.Path) ?? throw new InvalidOperationException("did not open");
        ViewFixture.Pump();

        // A clean document: Save is disabled and says why, in its tooltip (the reason of the rules, as the ribbon's Save says it).
        var save = QuickButtons(window)[0];
        var command = (CommandDefinition)save.Tag!;
        Assert.False(save.IsEnabled);
        var reason = command.CurrentDisabledReason;
        Assert.False(string.IsNullOrEmpty(reason));
        Assert.Equal(reason, Assert.IsType<TooltipContent>(ToolTip.GetTip(save)).Description);

        // A mark makes it enabled, and the reason leaves the tooltip.
        await DirtyAsync(window, tab);
        Assert.True(save.IsEnabled);
        Assert.Null(Assert.IsType<TooltipContent>(ToolTip.GetTip(save)).Description);
    }

    // A highlight makes the tab dirty; the commands are asked again.
    private static async Task DirtyAsync(PdfWindow window, PdfTab tab)
    {
        Assert.NotNull(await AnnotatedFile.HighlightAsync(tab.Annotations));
        await tab.Annotations.FlushAsync();
        ViewFixture.Pump();
        await ViewFixture.WaitAsync(() => tab.IsDirty && QuickButtons(window)[0].IsEnabled);
    }

    private static void TapAlt(PdfWindow window)
    {
        window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        ViewFixture.Pump();
    }

    private static void Type(PdfWindow window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        ViewFixture.Pump();
    }
}
