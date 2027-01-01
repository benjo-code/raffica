using Avalonia.Controls;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Sheets.Dialogs;

/// <summary>Says about several files at once that they were not opened: the first names, then how many more. Twenty wrong files are one card.</summary>
internal static class OpenFailuresCard
{
    internal const int MaxNames = 5;

    public static Dialog Create(IReadOnlyList<string> fileNames, Action done) => Create(SheetsStrings.FailuresTitle, SheetsStrings.FailuresMessage, fileNames, done);

    /// <summary>For recovery copies that cannot be read. The files of the same names can be in order, and this says so.</summary>
    public static Dialog CreateForCopies(IReadOnlyList<string> fileNames, Action done) =>
        Create(SheetsStrings.RecoveryFailuresTitle, SheetsStrings.RecoveryFailuresMessage, fileNames, done);

    private static Dialog Create(string title, string message, IReadOnlyList<string> fileNames, Action done)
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
            Title = title,
            Content = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, list } },
            Footer = CardFooter.Only(ok),
        };
        ok.Click += (_, _) => done();
        dialog.CancelRequested += (_, _) => done();
        return dialog;
    }
}
