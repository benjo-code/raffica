using Avalonia.Controls;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Hosting.Crash;

/// <summary>The answer to an unexpected error: what to do (save under a new name, restart) and where the details are, with a button for the folder of the log.</summary>
internal static class CrashCard
{
    /// <param name="productName">The name of the app as the card says it ("Raffica PDF", "Raffica Write").</param>
    /// <param name="openFolder">Opens the folder of the log.</param>
    /// <param name="done">Called when the card is dismissed.</param>
    public static Dialog Create(string productName, Action openFolder, Action done)
    {
        ArgumentException.ThrowIfNullOrEmpty(productName);
        ArgumentNullException.ThrowIfNull(openFolder);
        ArgumentNullException.ThrowIfNull(done);

        var text = new TextBlock { Name = "PART_Message", Text = ShellStrings.CrashMessage(productName), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var folder = new Button { Name = "PART_OpenFolder", Content = ShellStrings.CrashOpenFolder };
        var ok = new Button { Name = "PART_Ok", Content = ShellStrings.Ok };
        ok.Classes.Add("primary");

        var dialog = new Dialog
        {
            Title = ShellStrings.CrashTitle,
            Content = new StackPanel { Spacing = 8, Children = { text } },
            Footer = CardFooter.Build(ok, [folder], null),
        };
        folder.Click += (_, _) => openFolder();
        ok.Click += (_, _) => done();
        dialog.CancelRequested += (_, _) => done();
        return dialog;
    }
}
