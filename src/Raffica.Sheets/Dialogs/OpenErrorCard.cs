using Avalonia.Controls;
using Avalonia.Media;
using Raffica.Sheets.Documents;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Sheets.Dialogs;

/// <summary>Says about one file that it was not opened, or not read to its end, and why. Nothing of its content and no message of an exception is shown.</summary>
internal static class OpenErrorCard
{
    public static Dialog Create(string fileName, OpenError error, Action done) => Create(SheetsStrings.ErrorTitle, fileName, [OpenErrors.Reason(error)], done);

    /// <summary>For a file that is open and whose later rows cannot be read.</summary>
    public static Dialog CreateForRest(string fileName, OpenError error, Action done) =>
        Create(SheetsStrings.ReadFailedTitle, fileName, [SheetsStrings.ReadFailedReason, OpenErrors.ReasonForRest(error)], done);

    /// <summary>For a recovery copy that cannot be read. The file of the same name can be in order, and this says so.</summary>
    public static Dialog CreateForCopy(string fileName, Action done) => Create(SheetsStrings.RecoveryErrorTitle, fileName, [SheetsStrings.RecoveryErrorReason], done);

    private static Dialog Create(string title, string fileName, IReadOnlyList<string> texts, Action done)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(done);
        var name = new TextBlock { Text = fileName, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var content = new StackPanel { Spacing = 8, Children = { name } };
        content.Children.AddRange(texts.Select(text => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }));
        var ok = new Button { Name = "PART_Ok", Content = ShellStrings.Ok, Classes = { "primary" } };
        var dialog = new Dialog
        {
            Title = title,
            Content = content,
            Footer = CardFooter.Only(ok),
        };
        ok.Click += (_, _) => done();
        dialog.CancelRequested += (_, _) => done();
        return dialog;
    }
}
