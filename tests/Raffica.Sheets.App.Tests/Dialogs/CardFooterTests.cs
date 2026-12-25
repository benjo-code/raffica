using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Raffica.Distribution.About;
using Raffica.Sheets;
using Raffica.Sheets.Commands;
using Raffica.Shell.Controls;
using Xunit;
using static Raffica.SheetsApp.Tests.WindowFixture;

namespace Raffica.SheetsApp.Tests.Dialogs;

/// <summary>The cards the window shows: what they say, the button Enter presses, and Esc.</summary>
public sealed class CardFooterTests
{
    [AvaloniaFact]
    public void AboutNamesRafficaSheetsAndItsVersion()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        window.NoticesSource = () => "The notices.\n====\nSome Component 1.0\nMIT\n\ntext\n====\n";
        window.RunCommand(SheetsCommandIds.About);

        var card = Card(window);
        Assert.Equal("About Raffica Sheets", card.Title);
        Assert.Equal("Raffica Sheets", Named<TextBlock>(card, "PART_Name").Text);
        Assert.Contains(Raffica.Core.AppInfo.Version, Named<TextBlock>(card, "PART_Version").Text, StringComparison.Ordinal);
        Assert.Equal("The notices.\n", Named<TextBox>(card, "PART_Notices").Text);
    }

    [AvaloniaTheory]
    [InlineData(SheetsCommandIds.About, "PART_Ok")]
    [InlineData(SheetsCommandIds.Settings, "PART_Ok")]
    [InlineData("the project link", "PART_Open")]
    public async Task TheDefaultButtonAndEscAreTheOnesOfTheSuite(string card, string defaultButton)
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await ShowAsync(window, card);

        var buttons = Card(window).GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(defaultButton, Assert.Single(buttons, b => b.IsDefault).Name);
        Press(window, PhysicalKey.Escape);

        // Esc leaves the card: About and Settings close, the question about the link goes back to About.
        await WaitAsync(() => card == "the project link" ? Shows(window, "PART_ProjectLink") : !window.Host.IsOpen);
        Assert.Empty(fixture.Addresses);
    }

    [AvaloniaFact]
    public async Task TheProjectLinkAsksBeforeItOpensAndDecliningComesBackToAbout()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        await ShowAsync(window, "the project link");
        Click(Named<Button>(Card(window), "PART_Cancel"));
        await WaitAsync(() => Shows(window, "PART_ProjectLink"));
        Assert.Empty(fixture.Addresses);

        Click(Named<Button>(Card(window), "PART_ProjectLink"));
        await WaitAsync(() => Shows(window, "PART_Open"));
        var open = Named<Button>(Card(window), "PART_Open");
        await WaitAsync(() => open.IsEffectivelyEnabled);
        Click(open);
        await WaitAsync(() => !window.Host.IsOpen);
        Assert.Equal(new Uri(AboutCard.ProjectAddress), Assert.Single(fixture.Addresses));
    }

    private static bool Shows(SheetsWindow window, string button) =>
        window.Host.ActiveDialog?.GetVisualDescendants().OfType<Button>().Any(b => b.Name == button) == true;

    private static async Task ShowAsync(SheetsWindow window, string card)
    {
        var link = card == "the project link";
        window.RunCommand(link ? SheetsCommandIds.About : card);
        if (link)
        {
            Click(Named<Button>(Card(window), "PART_ProjectLink"));
            await WaitAsync(() => Shows(window, "PART_Open"));
        }
    }
}
