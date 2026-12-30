using Avalonia.Controls;
using Avalonia.Media;
using Raffica.Shell.Controls;
using Raffica.Shell.Localization;

namespace Raffica.Sheets.Dialogs;

/// <summary>Asks whether to make a change that is too large for the history: it and everything before it cannot be undone then.</summary>
internal static class CannotUndoCard
{
    public static Dialog Create(Action @continue, Action cancel)
    {
        ArgumentNullException.ThrowIfNull(@continue);
        ArgumentNullException.ThrowIfNull(cancel);
        var yes = new Button { Name = "PART_Continue", Content = SheetsStrings.CannotUndoContinue, Classes = { "primary" } };
        var no = new Button { Name = "PART_Cancel", Content = ShellStrings.Cancel, Classes = { "boxed" } };
        var dialog = new Dialog
        {
            Title = SheetsStrings.CannotUndoTitle,
            Content = new TextBlock { Text = SheetsStrings.CannotUndoMessage, TextWrapping = TextWrapping.Wrap },
            Footer = CardFooter.Build(yes, null, no),
        };
        yes.Click += (_, _) => @continue();
        no.Click += (_, _) => cancel();
        dialog.CancelRequested += (_, _) => cancel();
        return dialog;
    }
}
