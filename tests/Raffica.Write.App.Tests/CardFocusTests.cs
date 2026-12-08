using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;
using Raffica.Write;
using Raffica.Write.Commands;
using Raffica.Write.Dialogs;
using Raffica.Write.Documents;
using Raffica.Write.Editing;
using Raffica.Write.Model;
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
    public void ACardOfTheReferencesTabStartsOnTheControlItAsksFor()
    {
        var target = new CrossRefTarget(CrossRefTargetKind.Heading, new TextPosition(StoryRef.Body, new Paragraph(), 0), "Introduction");
        foreach (var (dialog, expected) in new (Dialog, string)[]
        {
            (BookmarkCard.Create(new BookmarkContext(["Intro"], ["Intro"]), _ => { }), "PART_Name"),
            (CaptionCard.Create(new CaptionContext(["Figure", "Table"], "Figure", true, label => label), _ => { }), "PART_Text"),
            (CrossReferenceCard.Create(new CrossRefContext(_ => [target], CrossRefTargetKind.Heading), _ => { }), "PART_List"),
            (TocCard.Create(new TocContext(["Figure"], true), _ => { }), "PART_Kind"),
        })
        {
            var host = new DialogHost();
            var window = new Avalonia.Controls.Window { Width = 800, Height = 900, Content = host };
            window.Show();
            WindowFixture.Pump();
            host.Show(dialog);
            WindowFixture.Pump();

            var focused = Assert.IsAssignableFrom<Visual>(window.FocusManager!.GetFocusedElement());
            Assert.Contains(focused.GetSelfAndVisualAncestors().OfType<Control>(), c => c.Name == expected);
            window.Close();
        }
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
