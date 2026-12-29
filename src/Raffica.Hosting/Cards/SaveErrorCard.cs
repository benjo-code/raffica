using Avalonia.Controls;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Cards;

/// <summary>Tells the user that a save failed: the file name, what went wrong and what can be done (<c>reason</c>, the app's own words, never the text of an exception), and that the document is still open and the file on disk was not replaced. One OK button.</summary>
internal static class SaveErrorCard
{
    public static Dialog Create(string fileName, string reason, Action done)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(reason);
        ArgumentNullException.ThrowIfNull(done);

        var name = new TextBlock { Text = fileName, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var message = new TextBlock { Name = "PART_Message", Text = reason, TextWrapping = TextWrapping.Wrap };
        var kept = new TextBlock { Name = "PART_Kept", Text = ShellStrings.SaveErrorKept, TextWrapping = TextWrapping.Wrap };
        var ok = new Button { Name = "PART_Ok", Content = ShellStrings.Ok };
        ok.Classes.Add("primary");

        var dialog = new Dialog
        {
            Title = ShellStrings.SaveErrorTitle,
            Content = new StackPanel { Spacing = 8, Children = { name, message, kept } },
            Footer = CardFooter.Only(ok),
        };
        ok.Click += (_, _) => done();
        dialog.CancelRequested += (_, _) => done();
        return dialog;
    }
}
