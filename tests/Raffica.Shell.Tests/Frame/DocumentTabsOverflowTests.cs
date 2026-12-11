using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Raffica.Shell.Frame;
using Raffica.Shell.Localization;
using Raffica.Shell.Tests.Controls;
using Xunit;

namespace Raffica.Shell.Tests.Frame;

/// <summary>
/// The file name of a chip (it keeps its extension only when there is room) and many chips (author's call 6): they share the room down to
/// 120 px, then the chips at the far end go into the list, never the current one.
/// </summary>
public sealed class DocumentTabsOverflowTests
{
    // Eight pixels a character: the width of a text is easy to reason about.
    private static double Width(string text) => text.Length * 8;

    [Theory]
    [InlineData("Report.pdf", 400, "Report.pdf")]
    [InlineData("Quarterly-planning-for-the-regional-offices-FINAL-v12.pdf", 300, "Quarterly-planni…ffices-FINAL-v12.pdf")]
    [InlineData("Quarterly-planning-for-the-regional-offices-FINAL-v12.pdf", 150, "Quarter…AL-v12.pdf")]
    [InlineData("Quarterly-planning-for-the-regional-offices-FINAL-v12.pdf", 120, "Quart…L-v12.pdf")]
    [InlineData("Quarterly-planning-for-the-regional-offices-FINAL-v12.pdf", 100, "Quarte…L-v12")]
    [InlineData("Quarterly-planning-for-the-regional-offices-FINAL-v12.pdf", 48, "Qua…12")]
    [InlineData("Untitled document of the day", 120, "Untitle…the day")]
    [InlineData(".hidden-configuration-file", 100, ".hidde…-file")]
    public void TheNameIsShortenedBeforeTheExtensionAndTheExtensionGoesFirstWhenTheRoomIsShort(string text, double room, string expected)
    {
        var fitted = MiddleEllipsis.FitFileName(text, room, Width);
        Assert.Equal(expected, fitted);
        Assert.True(Width(fitted) <= room || fitted == "…", fitted);
    }

    [Fact]
    public void ANameNeverOverflowsItsRoomAndKeepsTheExtensionOnlyWithEightCharactersOfTheName()
    {
        const string text = "Quarterly-planning-for-the-regional-offices-FINAL-v12.pdf";
        for (double room = 0; room <= Width(text) + 8; room += 4)
        {
            var fitted = MiddleEllipsis.FitFileName(text, room, Width);
            Assert.True(Width(fitted) <= room || fitted == "…", $"{fitted} in {room}");
            if (fitted.EndsWith(".pdf", StringComparison.Ordinal) && fitted != text)
            {
                // The part of the name that is kept (without the ellipsis and the extension) is at least eight characters.
                Assert.True(fitted.Length - ".pdf".Length - 1 >= 8, $"{fitted} in {room}");
            }
        }
    }

    [Theory]
    [InlineData("archive.tar.gz", 60, "arc…tar")]
    [InlineData("a b.c d", 40, "a … d")]
    public void OnlyTheLastShortDotWithoutSpacesIsAnExtension(string text, double room, string expected) =>
        Assert.Equal(expected, MiddleEllipsis.FitFileName(text, room, Width));

    private static (Window Window, DocumentTabs Tabs) ShowMany(int count, double width = 640)
    {
        var (window, tabs) = DocumentTabsTests.Show(Enumerable.Range(0, count).Select(i => new DocumentTab($"Document number {i}.pdf")), width: width);
        return (window, tabs);
    }

    private static T Part<T>(DocumentTabs tabs, string name)
        where T : Control => ControlHarness.Part<T>(tabs, name);

    private static List<DocumentTabItem> Shown(DocumentTabs tabs) => DocumentTabsTests.Views(tabs).Where(v => v.IsVisible).ToList();

    [AvaloniaFact]
    public void ChipsShrinkTo120BeforeAnyGoesIntoTheList()
    {
        const int Count = 5;
        var (window, tabs) = DocumentTabsTests.Show(
            Enumerable.Range(0, Count).Select(i => new DocumentTab($"Quarterly planning for the regional office {i}.pdf")),
            width: 1400);
        tabs.Selected = tabs.Items[0];

        // Five chips of 120 with four gaps of 2, the list button and "+" (28 each).
        const double AllAtTheMinimum = (Count * 120) + ((Count - 1) * 2) + 28 + 28;
        var seen = new HashSet<string>();
        for (var width = 1400; width >= 300; width -= 10)
        {
            window.Width = width;
            ControlHarness.Settle(window);
            var shown = Shown(tabs);
            Assert.All(shown, v => Assert.InRange(v.Bounds.Width, 120 - 0.01, 232 + 0.01));
            if (width >= AllAtTheMinimum)
            {
                Assert.Equal(Count, shown.Count);
                seen.Add("all");
            }
            else
            {
                Assert.InRange(shown.Count, 1, Count - 1);
                seen.Add("list");
            }

            var plus = Part<Button>(tabs, "PART_New");
            Assert.True(plus.TranslatePoint(new Point(plus.Bounds.Width, 0), window)!.Value.X <= width + 0.01);
        }

        Assert.Equal(["all", "list"], seen.Order());

        // Just above the sum of the minimums every chip is shown at about 120; just below it the last one goes into the list.
        window.Width = AllAtTheMinimum + 4;
        ControlHarness.Settle(window);
        Assert.Equal(Count, Shown(tabs).Count);
        Assert.All(Shown(tabs), v => Assert.InRange(v.Bounds.Width, 120 - 0.01, 121 + 0.01));
        window.Width = AllAtTheMinimum - 4;
        ControlHarness.Settle(window);
        Assert.Equal(tabs.Items.Take(Count - 1), Shown(tabs).Select(v => v.Model));
    }

    [AvaloniaFact]
    public void TheCurrentChipNeverGoesIntoTheList()
    {
        var (window, tabs) = ShowMany(20);
        tabs.Selected = tabs.Items[^1];
        ControlHarness.Settle(window);

        var shown = Shown(tabs);
        Assert.InRange(shown.Count, 1, 19);
        var last = DocumentTabsTests.ViewOf(tabs, tabs.Items[^1]);
        Assert.Same(last, shown[^1]);
        Assert.True(last.IsEffectivelyVisible);
        Assert.True(last.TranslatePoint(new Point(last.Bounds.Width, 0), window)!.Value.X <= 640.01);

        // The chips before it are the first ones, in order: the current chip took the place of the last one shown.
        Assert.Equal(tabs.Items.Take(shown.Count - 1), shown.Take(shown.Count - 1).Select(v => v.Model));

        // A chip in the list is offscreen for assistive technology; a shown one is not.
        Assert.False(ControlAutomationPeer.CreatePeerForElement(last).IsOffscreen());
        Assert.True(ControlAutomationPeer.CreatePeerForElement(DocumentTabsTests.ViewOf(tabs, tabs.Items[^2])).IsOffscreen());

        // Even as the only chip of a very narrow row.
        window.Width = 200;
        ControlHarness.Settle(window);
        Assert.Same(last, Assert.Single(Shown(tabs)));
    }

    [AvaloniaFact]
    public void TheListNamesEveryDocument()
    {
        var (window, tabs) = ShowMany(20);
        tabs.Items[4].IsDirty = true;
        tabs.Selected = tabs.Items[0];
        ControlHarness.Settle(window);
        var all = Part<Button>(tabs, "PART_AllTabs");
        Assert.True(all.IsEffectivelyVisible);
        Assert.Equal(28, all.Bounds.Width, 0.01);
        Assert.Equal(ShellStrings.TabsAll, AutomationProperties.GetName(all));

        all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ControlHarness.Settle(window);
        var flyout = Assert.IsType<MenuFlyout>(tabs.DocumentList);
        Assert.True(flyout.IsOpen);
        var items = flyout.Items.OfType<MenuItem>().ToList();
        Assert.Equal(20, items.Count);
        Assert.Equal(tabs.Items.Select(t => t.IsDirty ? t.Title + " •" : t.Title), items.Select(i => (string)i.Header!));
        Assert.Equal("Document number 4.pdf, unsaved changes", AutomationProperties.GetName(items[4]));
        Assert.True(items[0].IsChecked);
        Assert.Equal(1, items.Count(i => i.IsChecked));

        // A choice selects the document, and its chip is shown.
        items[17].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ControlHarness.Settle(window);
        flyout.Hide();
        ControlHarness.Settle(window);

        Assert.Same(tabs.Items[17], tabs.Selected);
        Assert.True(DocumentTabsTests.ViewOf(tabs, tabs.Items[17]).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TheListIsBuiltOnFirstUse()
    {
        var (window, tabs) = ShowMany(14);
        tabs.Selected = tabs.Items[3];
        ControlHarness.Settle(window);
        var all = Part<Button>(tabs, "PART_AllTabs");

        Assert.Equal(0, tabs.ListBuildCount);
        Assert.Null(tabs.DocumentList);
        Assert.Null(all.Flyout);

        all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ControlHarness.Settle(window);

        Assert.Equal(1, tabs.ListBuildCount);
        Assert.True(tabs.DocumentList!.IsOpen);
        tabs.DocumentList.Hide();
        ControlHarness.Settle(window);
    }

    // The Native AOT build showed an empty menu when the items were added from the Opening event, so the items are there before the menu is asked to open.
    [AvaloniaFact]
    public void TheListHoldsEveryDocumentBeforeTheMenuOpens()
    {
        var (window, tabs) = ShowMany(14);
        tabs.Selected = tabs.Items[3];
        ControlHarness.Settle(window);
        var all = Part<Button>(tabs, "PART_AllTabs");

        // The first press makes the list; the count is read when the second press opens it again.
        all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ControlHarness.Settle(window);
        var flyout = tabs.DocumentList!;
        flyout.Hide();
        ControlHarness.Settle(window);
        tabs.Items.Add(new DocumentTab("Added later.pdf"));
        ControlHarness.Settle(window);
        var countWhenOpening = -1;
        flyout.Opening += (_, _) => countWhenOpening = flyout.Items.Count;

        all.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ControlHarness.Settle(window);

        Assert.Equal(15, countWhenOpening);
        Assert.Equal(2, tabs.ListBuildCount);
        Assert.All(flyout.Items.OfType<MenuItem>(), item => Assert.IsType<string>(item.Header));
        Assert.True(flyout.IsOpen);
        flyout.Hide();
        ControlHarness.Settle(window);
    }

    [AvaloniaTheory]
    [InlineData("en", "Document number 2.pdf, unsaved changes")]
    [InlineData("de", "Document number 2.pdf, ungespeicherte Änderungen")]
    public void AListEntryWithUnsavedChangesSaysSoInLowerCase(string language, string expected)
    {
        var previous = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo(language);
            var (window, tabs) = ShowMany(6);
            tabs.Items[2].IsDirty = true;
            ControlHarness.Settle(window);

            Part<Button>(tabs, "PART_AllTabs").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ControlHarness.Settle(window);
            var items = tabs.DocumentList!.Items.OfType<MenuItem>().ToList();
            Assert.Equal(expected, AutomationProperties.GetName(items[2]));
            Assert.Equal("Document number 1.pdf", AutomationProperties.GetName(items[1]));
            tabs.DocumentList.Hide();
            ControlHarness.Settle(window);
        }
        finally
        {
            ShellStrings.Culture = previous;
        }
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public void TheListButtonHasANameInBothLanguages(string language)
    {
        var previous = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo(language);
            var (_, tabs) = ShowMany(30);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(Part<Button>(tabs, "PART_AllTabs"))));
            if (language == "de")
            {
                Assert.Equal("Alle Dokumente", AutomationProperties.GetName(Part<Button>(tabs, "PART_AllTabs")));
                Assert.Equal("Nach links verschieben", ShellStrings.ChipMoveLeft);
                Assert.Equal("Nach rechts verschieben", ShellStrings.ChipMoveRight);
                Assert.Equal("Schließen", ShellStrings.ChipClose);
            }
        }
        finally
        {
            ShellStrings.Culture = previous;
        }
    }

    [AvaloniaFact]
    public void AChipAtTheMinimumWidthShortensItsName()
    {
        var (window, tabs) = ShowMany(30);
        ControlHarness.Settle(window);
        var texts = Shown(tabs).Select(v => ControlHarness.Part<MiddleTrimTextBlock>(v, "PART_Title")).ToList();

        Assert.NotEmpty(texts);
        Assert.All(texts, t => Assert.NotEqual(t.Text, t.DisplayText));
        Assert.All(texts, t => Assert.StartsWith("D", t.DisplayText, StringComparison.Ordinal));
    }
}
