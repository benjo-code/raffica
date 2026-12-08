using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Raffica.Core.Updates;
using Raffica.Distribution.About;
using Raffica.Write.Commands;
using Xunit;

namespace Raffica.WriteApp.Tests.Distribution;

public sealed class AboutTests
{
    [AvaloniaFact]
    public void AboutShowsVersionAndNotices()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var reads = 0;
        window.NoticesSource = () =>
        {
            reads++;
            return "The notices.\n====\nSome Component 1.0\nMIT\n\ntext\n====\n";
        };
        Assert.Equal(0, reads);

        window.RunCommand(WriteCommandIds.About);
        WindowFixture.Pump();

        Assert.Equal(1, reads);
        var texts = window.Host.ActiveDialog!.GetVisualDescendants().OfType<TextBlock>().ToList();
        Assert.Equal("Raffica Write", texts.Single(t => t.Name == "PART_Name").Text);
        Assert.Contains(Raffica.Core.AppInfo.Version, texts.Single(t => t.Name == "PART_Version").Text, StringComparison.Ordinal);
        Assert.Equal("The notices.\n", window.Host.ActiveDialog!.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "PART_Notices").Text);
        Assert.Contains("Raffica Write", window.Host.ActiveDialog!.Title, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task TheProjectLinkAsksBeforeItOpensAndComesBackWhenDeclined()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Show();
        var opened = new List<Uri>();
        window.AddressLauncher = opened.Add;
        window.RunCommand(WriteCommandIds.About);
        WindowFixture.Pump();

        window.Host.ActiveDialog!.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_ProjectLink").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        WindowFixture.Pump();
        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog?.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "PART_ProjectLink") == false);
        Assert.Empty(opened);
        Documents.SaveHarness.Click(window, "PART_Cancel");
        await WindowFixture.WaitAsync(() => window.Host.ActiveDialog?.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "PART_ProjectLink") == true);
        Assert.Empty(opened);
    }

    [Fact]
    public void DictionariesAreInTheNotices()
    {
        var notices = ThirdPartyNotices.Read();
        foreach (var name in new[] { "Hunspell dictionary: American English (en_US)", "(en_GB)", "(de_DE_frami)", "WeCantSpell.Hunspell" })
        {
            Assert.Contains(name, notices, StringComparison.Ordinal);
        }
    }
}
