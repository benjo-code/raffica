using Avalonia.Controls;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Sheets.Dialogs;

/// <summary>Says about several files at once that they were not opened: the first names, then how many more. Twenty wrong files are one card.</summary>
internal static class OpenFailuresCard
{
    internal const int MaxNames = 5;

    public static Dialog Create(IReadOnlyList<string> fileNames, Action done)
    {
        ArgumentNullException.ThrowIfNull(fileNames);
        ArgumentNullException.ThrowIfNull(done);
        var list = new StackPanel { Spacing = 2 };
        foreach (var name in fileNames.Take(MaxNames))
        {
            list.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        }

        if (fileNames.Count > MaxNames)
        {
            list.Children.Add(new TextBlock { Text = SheetsStrings.Fill(SheetsStrings.FailuresMoreFormat, fileNames.Count - MaxNames) });
        }

        var ok = new Button { Name = "PART_Ok", Content = ShellStrings.Ok, Classes = { "primary" } };
        var dialog = new Dialog
        {
            Title = SheetsStrings.FailuresTitle,
            Content = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = SheetsStrings.FailuresMessage, TextWrapping = TextWrapping.Wrap }, list } },
            Footer = CardFooter.Only(ok),
        };
        ok.Click += (_, _) => done();
        dialog.CancelRequested += (_, _) => done();
        return dialog;
    }
}
