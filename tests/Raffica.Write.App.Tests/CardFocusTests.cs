using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Documents;
using Xunit;

namespace Raffica.WriteApp.Tests;

/// <summary>Where the focus goes when a card closes: a card opened from the ribbon or the command search gives it to the page, so typing and Undo work at once; one opened from a pane gives it back to the pane.</summary>
public sealed class CardFocusTests
{
    private static async Task<(WindowFixture Fixture, WriteWindow Window)> OpenAsync()
    {
        var fixture = new WindowFixture();
        var window = fixture.Show();
        _ = Assert.IsType<Opened>(await window.Flow.OpenAsync(WindowFixture.Poi)).Tab;
        await WindowFixture.WaitAsync(() => window.ActiveView is { IsFocused: true });
        return (fixture, window);
    }

    private static async Task CancelCardAsync(WriteWindow window)
    {
        await WindowFixture.WaitAsync(() => window.Host.IsOpen);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await WindowFixture.WaitAsync(() => !window.Host.IsOpen);
        WindowFixture.Pump();
    }

    [AvaloniaFact]
    public async Task AfterCancelOfACardOpenedFromTheRibbonThePageHasTheFocus()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;
        window.Ribbon.ActiveTab = window.Ribbon.Definition!.Tabs.Single(t => t.Letter == WriteRibbon.ReferencesLetter);
        WindowFixture.Pump();
        window.UpdateLayout();
        var button = window.Ribbon.Band.GetVisualDescendants().OfType<RibbonButton>().Single(b => b.Definition.Id == WriteCommandIds.BookmarkInsert);
        button.Focus(NavigationMethod.Tab);
        Assert.True(button.IsFocused);

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await CancelCardAsync(window);

        Assert.True(window.ActiveView!.IsFocused);
    }

    [AvaloniaFact]
    public async Task AfterCancelOfACardChosenInTheCommandSearchThePageHasTheFocus()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;
        window.TitleSearch.FocusAndSelect();
        WindowFixture.Pump();

        Assert.True(window.RunCommand(WriteCommandIds.BookmarkInsert));
        await CancelCardAsync(window);

        Assert.True(window.ActiveView!.IsFocused);
    }

    [AvaloniaFact]
    public async Task ACardOpenedWhileAPaneHasTheFocusGivesItBackToThePane()
    {
        var (fixture, window) = await OpenAsync();
        using var owned = fixture;
        Assert.True(window.RunCommand(WriteCommandIds.SectionsPane));
        WindowFixture.Pump();
        window.UpdateLayout();
        var inPane = window.FormattingHost!.GetVisualDescendants().OfType<InputElement>().First(c => c.Focusable && c.IsEffectivelyEnabled && c.IsEffectivelyVisible);
        inPane.Focus(NavigationMethod.Tab);
        Assert.True(window.FormattingHost!.IsKeyboardFocusWithin);

        Assert.True(window.RunCommand(WriteCommandIds.Settings));
        await CancelCardAsync(window);

        Assert.True(window.FormattingHost!.IsKeyboardFocusWithin);
    }
}
