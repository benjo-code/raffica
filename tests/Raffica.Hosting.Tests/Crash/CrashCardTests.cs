using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Raffica.Hosting.Crash;
using Raffica.Shell.Localization;
using Xunit;

namespace Raffica.Hosting.Tests.Crash;

public sealed class CrashCardTests
{
    private static List<Button> Buttons(Avalonia.Controls.Primitives.TemplatedControl dialog) =>
        [.. Assert.IsType<StackPanel>(((Raffica.Shell.Controls.Dialog)dialog).Footer).Children.OfType<Button>()];

    [AvaloniaTheory]
    [InlineData("en", "Raffica Write")]
    [InlineData("de", "Raffica PDF")]
    public void TheMessageNamesTheAppInBothLanguages(string language, string product)
    {
        var before = ShellStrings.Culture;
        try
        {
            ShellStrings.Culture = CultureInfo.GetCultureInfo(language);
            var dialog = CrashCard.Create(product, () => { }, () => { });
            var text = Assert.IsType<StackPanel>(dialog.Content).Children.OfType<TextBlock>().Single().Text;

            Assert.Contains(product, text, StringComparison.Ordinal);
            Assert.DoesNotContain("{0}", text, StringComparison.Ordinal);
            Assert.Contains("crash.log", text, StringComparison.Ordinal);
            Assert.Equal(ShellStrings.CrashTitle, dialog.Title);
        }
        finally
        {
            ShellStrings.Culture = before;
        }
    }

    [AvaloniaFact]
    public void OkIsTheDefaultOpenFolderRunsItsAction()
    {
        var folder = 0;
        var done = 0;
        var dialog = CrashCard.Create("Raffica Write", () => folder++, () => done++);
        var buttons = Buttons(dialog);

        Assert.Equal("PART_Ok", Assert.Single(buttons, b => b.IsDefault).Name);
        buttons.Single(b => b.Name == "PART_OpenFolder").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        buttons.Single(b => b.Name == "PART_Ok").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal(1, folder);
        Assert.Equal(1, done);
    }
}
